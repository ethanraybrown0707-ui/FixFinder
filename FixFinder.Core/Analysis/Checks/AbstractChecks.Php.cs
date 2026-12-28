using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>The checks only PHP needs: what it does with null, and what its own functions and types refuse.</summary>
public static partial class AbstractChecks
{
    private sealed partial class FunctionChecks
    {
        private bool IsPhp => evaluator.Language == SourceLanguage.Php;

        /// <summary>A value put in a property or an item. $items['name'] = 5 where $items is null makes an array of it; $user->name = 'Ann' where $user is null is an error.</summary>
        /// <param name="how">What PHP calls the change, in the error it makes; null where there is more than one word for it.</param>
        private void CheckPhpWrite(Expr target, AbstractState state, string? how)
        {
            switch (target)
            {
                case Member { Target: var holder } member:
                    CheckNotNull(holder, member, state, $"setting `->{IrText.AsWritten(member.MemberName)}`", PhpNull.Setting(member.MemberName, how));
                    if (holder is not Name) Inspect(holder, state);
                    break;
                case ElementAccess { Target: var array, Key: var key }:
                    Inspect(key, state);
                    if (array is Member or ElementAccess) CheckPhpWrite(array, state, PhpNull.Modify);
                    break;
                case CollectionLiteral { Items: var parts }:
                    foreach (var part in parts) CheckPhpWrite(part, state, PhpNull.Assign);
                    break;
            }
        }

        private void CheckNotNull(Expr target, Expr use, AbstractState state, string doing, PhpNull does)
        {
            var value = evaluator.Evaluate(target, state);
            if (!value.IsNull && !value.MayBeNull) return;
            if (!value.IsNull && target is Name { Identifier: var used } && !FactsAbout(used).CanBeNothing(used, _at.Block, _at.Instruction)) return;

            var (isOrCanBe, outcome) = value.IsNull ? ("is", does.Does(doing)) : ("can be", does.MayDo(doing));
            Report("analysis-null-used", use.Span, $"`{Quote(target)}` {isOrCanBe} null here, so {outcome}", does.Stops ? Severity.Error : Severity.Warning,
                value.IsNull ? Confidence.Certain : Confidence.Possible, raises: does.Raises);
        }

        /// <summary>A method called on null, a property read of it, an item taken from it and null counted: what each comes to, in the words PHP itself says it with.</summary>
        private void CheckPhpNull(Expr target, Expr use, AbstractState state, bool isCalled)
        {
            switch (use)
            {
                case Member { MemberName: var method } when isCalled:
                    CheckNotNull(target, use, state, $"calling `{IrText.AsWritten(method)}()`", PhpNull.Calling(method));
                    break;
                case Member { MemberName: PhpForms.Size }:
                    CheckNotNull(target, use, state, "counting it", PhpNull.Counting);
                    break;
                case Member { MemberName: not PhpForms.TextSize and var property }:
                    CheckNotNull(target, use, state, $"reading `->{IrText.AsWritten(property)}`", PhpNull.Reading(property));
                    break;
                case ElementAccess:
                    CheckNotNull(target, use, state, "taking an item from it", PhpNull.TakingAnItem);
                    break;
            }
        }

        /// <summary>max($marks) with nothing in $marks, which PHP refuses with a ValueError.</summary>
        private void CheckPhpGivenNothing(Call call, AbstractState state)
        {
            if (call is not { Callee: Name { Identifier: "\\max" or "\\min" or "\\array_rand" }, Arguments: [{ Value: var array }, ..] } || call.Arguments.Count > 1 && call.Callee is not Name { Identifier: "\\array_rand" }) return;

            var held = evaluator.Evaluate(array, state);
            if (!held.IsOnly(ValueKind.Tuple | ValueKind.Range)) return;

            var refused = Failures.GivenNothing(Quote(call));
            if (held.Length is { IsExact: true, Low: 0 })
                Report("analysis-empty-collection", call.Span, $"`{Quote(array)}` is empty here, so `{Quote(call)}` fails with {refused}", Severity.Error, Confidence.Certain, raises: ["ValueError"]);
            else if (held.Length is { Low: 0, High: >= 1 } && Followable(array) && array is Name { Identifier: var name } && IsOwnCollection(name))
                Report("analysis-empty-collection", call.Span, $"`{Quote(array)}` can still be empty here, so `{Quote(call)}` can fail with {refused}", Severity.Error, Confidence.Possible, raises: ["ValueError"]);
        }

        /// <summary>A call that leaves out what a function needs, which PHP refuses. One given more than it takes runs, and what is over is ignored.</summary>
        private bool LeavesOutWhatIsNeeded(Call call, CallTarget target)
        {
            if (call.Arguments.Any(argument => argument.Value is Opaque { What: IrWalk.Unpacked })) return false;

            var inOrder = call.Arguments.Count(argument => argument.Name is null);
            var missing = target.Parameters.Where(parameter => parameter.Kind == ParameterKind.Normal).Skip(inOrder)
                .Where(parameter => parameter.Default is null && call.Arguments.All(argument => argument.Name != parameter.Name)).Select(parameter => $"`{IrText.AsWritten(parameter.Name)}`").ToList();
            if (missing.Count == 0) return false;

            Report("analysis-wrong-arguments", call.Span, $"`{Quote(call)}` leaves out {string.Join(" and ", missing)}, which `{CalledName(target)}` needs, so the call fails with an ArgumentCountError",
                Severity.Error, Confidence.Certain, raises: ["ArgumentCountError"]);
            return true;
        }

        /// <summary>A value certainly of a kind that the type of the parameter it is given for refuses: PHP stops the call with a TypeError.</summary>
        private void CheckPhpTypes(Call call, CallTarget target, Dictionary<string, AbstractValue> bound)
        {
            var ordered = target.Parameters.Where(parameter => parameter.Kind == ParameterKind.Normal).ToList();
            foreach (var parameter in ordered)
            {
                var given = ordered.IndexOf(parameter) < call.Arguments.Count(argument => argument.Name is null) || call.Arguments.Any(argument => argument.Name == parameter.Name);
                if (!given || !bound.TryGetValue(parameter.Name, out var value) || PhpRefuses(parameter.Type, value) is not { } what) continue;

                Report("analysis-type-mismatch", call.Span,
                    $"`{Quote(call)}` gives {what} for `{parameter.Name}`, which `{CalledName(target)}` says is {PhpKind(parameter.Type)}, so the call fails with a TypeError",
                    Severity.Error, Confidence.Certain, raises: ["TypeError"]);
                return;
            }
        }

        private void CheckPhpReturn(Expr returned, AbstractState state)
        {
            var type = graph.Function.ReturnType;
            if (graph.Function.IsGenerator || PhpRefuses(type, evaluator.Evaluate(returned, state)) is not { } what) return;

            Report("analysis-type-mismatch", returned.Span,
                $"`{IrText.AsWritten(graph.Function.Name)}` says it gives back {PhpKind(type)}, but gives back {what} here, so it fails with a TypeError", Severity.Error, Confidence.Certain, raises: ["TypeError"]);
        }

        /// <summary>
        /// What a value is where it is certainly not what a type takes. PHP makes a number, a text and true or false fit one another
        /// where it can, so only null, an array and an object are ever certain not to.
        /// </summary>
        private static string? PhpRefuses(IrType type, AbstractValue value)
        {
            if (value.IsImpossible || value.IsUnknown || !value.NullnessKnown) return null;
            if (value.IsNull) return type.SaidToBeThere ? "null" : null;
            if (type.IsUnknown || value.MayBeNull && type.Nullable) return null;

            var written = type.Name is "long" or "double" or "bool" or "str";
            return value switch
            {
                _ when value.IsOnly(ValueKind.Tuple | ValueKind.Range | ValueKind.Null) && type.Name != PhpReader.ArrayType => "an array",
                _ when value.IsOnly(ValueKind.Integer | ValueKind.Real | ValueKind.Null) && !written => "a number",
                _ when value.IsOnly(ValueKind.Text | ValueKind.Null) && !written => "a text",
                _ when value.IsOnly(ValueKind.Boolean | ValueKind.Null) && !written => "true or false",
                _ when value.IsOnly(ValueKind.Object | ValueKind.Null) && type.Name is "long" or "double" or PhpReader.ArrayType => "an object",
                _ => null,
            };
        }

        private static string PhpKind(IrType type) => type.Name switch
        {
            "?" => "never null",
            "long" => "an `int`",
            "double" => "a `float`",
            "str" => "a `string`",
            "bool" => "a `bool`",
            PhpReader.ArrayType => "an `array`",
            var name => $"a `{name}`",
        };
    }
}

/// <summary>What PHP does with null, in the words it says it with: some uses of it stop the program, and others warn and give null.</summary>
/// <param name="Words">What PHP says.</param>
/// <param name="Error">The error it is, which stops the program where nothing catches it, or null for a warning.</param>
internal sealed record PhpNull(string Words, string? Error)
{
    /// <summary>What PHP calls <c>$user->name = 5</c> and <c>$user->items[] = 5</c> in the errors it makes of them where $user is null.</summary>
    public const string Assign = "assign", Modify = "modify";

    public bool Stops => Error is not null;

    public IReadOnlyList<string>? Raises => Error is { } error ? [error] : null;

    public static PhpNull Calling(string method) => new($"the Error \"Call to a member function {IrText.AsWritten(method)}() on null\"", "Error");

    public static PhpNull Setting(string property, string? how) => new(how is null ? "an Error" : $"the Error \"Attempt to {how} property \"{IrText.AsWritten(property)}\" on null\"", "Error");

    public static PhpNull Counting { get; } = new("the TypeError \"count(): Argument #1 ($value) must be of type Countable|array, null given\"", "TypeError");

    public static PhpNull Reading(string property) => new($"the warning \"Attempt to read property \"{IrText.AsWritten(property)}\" on null\"", null);

    public static PhpNull TakingAnItem { get; } = new("the warning \"Trying to access array offset on null\"", null);

    public static PhpNull Walking { get; } = new("the warning \"foreach() argument must be of type array|object, null given\"", null);

    /// <summary>What using null comes to at a place: <c>`$user->name` gives null, with the warning ...</c>.</summary>
    public string Does(string use) => Stops ? $"{use} fails with {Words}" : this == Walking ? $"the loop goes round no times, with {Words}" : $"{use} gives null, with {Words}";

    public string MayDo(string use) => Stops ? $"{use} can fail with {Words}" : this == Walking ? $"the loop can go round no times, with {Words}" : $"{use} can give null, with {Words}";

    /// <summary>The use of null at a place in a function: the outermost expression written there.</summary>
    /// <param name="culprit">The value that is null, which a loop goes through itself.</param>
    public static PhpNull At(IrFunction function, SourceSpan span, Expr? culprit)
    {
        foreach (var assign in IrWalk.Statements(function.Body).OfType<Assign>())
        {
            var (target, inside) = (assign.Target, false);
            while (target is ElementAccess item) (target, inside) = (item.Target, true);
            if (target is Member set && set.Span == span) return Setting(set.MemberName, inside ? Modify : assign.Compound is null ? Assign : null);
        }

        if (culprit?.Span == span || IrWalk.Statements(function.Body).Any(statement => statement is ForEach && statement.Span == span)) return Walking;

        var use = IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).FirstOrDefault(part => part.Span == span && part is Call { Callee: Member } or Member or ElementAccess);
        return use switch
        {
            Call { Callee: Member called } => Calling(called.MemberName),
            Member { MemberName: PhpForms.Size } => Counting,
            Member read => Reading(read.MemberName),
            _ => TakingAnItem,
        };
    }
}
