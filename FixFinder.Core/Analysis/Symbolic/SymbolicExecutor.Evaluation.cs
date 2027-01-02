using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Core.Analysis.Symbolic;

public sealed partial class SymbolicExecutor
{
    private static readonly HashSet<string> Builtins = new(StringComparer.Ordinal)
    {
        "len", "print", "range", "int", "float", "str", "bool", "abs", "min", "max", "round", "sum", "input", "list", "tuple", "set",
        "dict", "sorted", "reversed", "enumerate", "zip", "map", "filter", "open", "isinstance", "type", "repr", "ord", "chr", "any",
        "all", "iter", "next", "id", "hash", "format", "divmod", "pow", "frozenset", "callable", "hasattr",
    };

    private static readonly HashSet<string> Growing = new(StringComparer.Ordinal)
    {
        "append", "appendleft", "add", "addFirst", "addLast", "push", "offer", "Add", "Push", "Enqueue", "AddFirst", "AddLast",
    };

    private static readonly HashSet<string> Taking = new(StringComparer.Ordinal)
    {
        "pop", "popleft", "Pop", "Dequeue", "Peek", "First", "Last", "element", "getFirst", "getLast", "removeFirst", "removeLast",
    };

    private static readonly HashSet<string> TakingWithoutRemoving = new(StringComparer.Ordinal) { "Peek", "First", "Last", "element", "getFirst", "getLast" };

    private SymbolicValue Evaluate(Expr expression, Path path)
    {
        Record(expression.Span);
        if ((IsPowerShell ? PowerShellValue(expression, path) : IsPhp ? PhpValue(expression, path) : IsRust ? RustValue(expression, path) : IsBash ? BashValue(expression, path) : IsKotlin ? KotlinValue(expression, path) : IsSwift ? SwiftValue(expression, path) : null) is { } byItsOwnRules) return byItsOwnRules;

        return expression switch
        {
            Literal { Kind: LiteralKind.Real } real when KeepsProofs => Inexactly(real, path),
            Literal literal => Constant(literal),
            Name { SaidToBeThere: true } there when Read(there.Identifier, path) is SymNull => SymUnknown.Value,
            Name or Member or Call when IsALimitOfTheLanguage(expression, path) && NamedLimits.ValueOf(expression, _language) is { } limit => Constant(limit),
            Name or Member or Call when IsALimitOfTheLanguage(expression, path) && NamedLimits.IsNotSaid(expression, _language) => Approximate(whole: false),
            Name name => Read(name.Identifier, path),
            Member field when FieldName(field) is { } named => Read(named, path),
            Member member => MemberValue(member, path),
            Unary unary => UnaryValue(unary, path),
            Binary binary => BinaryValue(binary, path),
            Conditional choice => Choose(choice, choice.Test, path) ? Evaluate(choice.WhenTrue, path) : Evaluate(choice.WhenFalse, path),
            Call call => CallValue(call, path),
            ElementAccess element => ElementValue(element, path),
            Slice slice => SliceValue(slice, path),
            NewObject created => NewValue(created, path),
            Cast cast => CastValue(cast, path),
            CollectionLiteral collection => CollectionValue(collection, path),
            AssignValue assigned => AssignValueOf(assigned, path),
            NextItem next => ItemValue(next, path),
            MoreItems => new SymTruth(Condition.Either),
            Opaque opaque => OpaqueValue(opaque, path),
            _ => SymUnknown.Value,
        };
    }

    /// <summary>Whether a name can only be the language's own: not a variable's, and not of a type the program writes.</summary>
    private bool IsALimitOfTheLanguage(Expr expression, Path path) => expression switch
    {
        Name { Identifier: var name } => !path.Store.ContainsKey(name) && !IsOwn(name),
        Member { Target: Name { Identifier: var type } } => !path.Store.ContainsKey(type) && !IsOwn(type) && !OwnTypes.Contains(type),
        Call { Arguments.Count: 0 } => _language == SourceLanguage.Cpp,
        _ => false,
    };

    private SymbolicValue Constant(Literal literal) => literal.Kind switch
    {
        LiteralKind.Integer => literal.Value switch
        {
            long whole => new SymNumber(whole, true),
            int whole => new SymNumber((long)whole, true),
            BigInteger big => new SymNumber(LinearTerm.Of(new Rational(big, 1)), true),
            double real when double.IsFinite(real) => new SymNumber(LinearTerm.Of(Rational.FromDouble(real)), true),
            _ => SymUnknown.Value,
        },
        LiteralKind.Real when Fractional.Written(literal) is { } written => new SymNumber(LinearTerm.Of(written), false),
        LiteralKind.Boolean => new SymTruth(literal.Value is true ? Condition.True : Condition.False),
        LiteralKind.Text => new SymText(((string?)literal.Value ?? "").Length, (string?)literal.Value ?? ""),
        LiteralKind.Character when !IsPython && literal.Value is string { Length: 1 } character => new SymNumber((long)character[0], true),
        LiteralKind.Character => new SymText(1),
        LiteralKind.Null => SymNull.Of(literal.Nothing),
        _ => SymUnknown.Value,
    };

    private static bool IsNullLiteral(Expr expression) => expression is Literal { Kind: LiteralKind.Null };

    /// <summary>In Java and C#, this.count and count are the same field unless a local variable hides it.</summary>
    private string? FieldName(Expr expression) =>
        !IsPython && expression is Member { Target: Name { Identifier: "this" }, MemberName: var field } && !_locals.Contains(field) ? field : null;

    private string? VariableOf(Expr expression) => expression is Name name ? name.Identifier : FieldName(expression);

    private bool IsParameter(string name) => _graph.Function.Parameters.Any(p => p.Name == name);

    /// <summary>The name when it is a parameter that still holds what was passed in, so a symbol for it stands for an input.</summary>
    private string? InputName(string? name, Path path) => name is not null && IsParameter(name) && !path.Reassigned.Contains(name) ? name : null;

    private bool IsSaidToBeThere(string parameter) => _graph.Function.Parameters.Any(each => each.Name == parameter && each.Type.SaidToBeThere);

    private bool IsOwn(string name) => _locals.Contains(name) || MadeNames.IsMade(name) || name == "this";

    private SymbolicValue Read(string name, Path path) =>
        path.Store.TryGetValue(name, out var value) ? value
        : IsPython && !IsOwn(name) && Builtins.Contains(name) ? new SymOther("builtin")
        : SymUnknown.Value;

    private void Set(Path path, string name, SymbolicValue value)
    {
        if (_volatile.Contains(name)) return;

        path.Store = path.Store.SetItem(name, value);
        path.Truths = path.Truths.Remove(name);
        path.HadByOthers = path.HadByOthers.Remove(name);
        ForgetTypes(path, [name]);
    }

    private static void ForgetTypes(Path path, IReadOnlyCollection<string> changed)
    {
        ForgetAnswers(path, answer => answer.Variables.Overlaps(changed));
        if (!path.OfTypes.IsEmpty) path.OfTypes = path.OfTypes.RemoveRange(path.OfTypes.Keys.Where(tested => changed.Contains(tested.Variable)));
    }

    /// <summary>
    /// A change to the collection a variable holds - made through it, or learned about it - which is as true of every
    /// other variable holding the same collection. Giving a variable a new value is <see cref="Assign"/>.
    /// </summary>
    /// <param name="isLearned">Whether it only came to be known, so that what was asked of the collection before still holds.</param>
    private void Changed(Path path, string name, SymbolicValue value, bool isLearned = false)
    {
        // It is the same object still, and so of the same types.
        var ofTypes = path.OfTypes;
        var answers = path.Answers;
        var holding = path.Aliases.GetValueOrDefault(name) ?? [];
        Set(path, name, value);
        foreach (var alias in holding) Set(path, alias, value);
        path.OfTypes = ofTypes;
        path.Answers = answers;
        if (!isLearned) ForgetAnswers(path, answer => answer.OfContents && (answer.Variables.Contains(name) || answer.Variables.Overlaps(holding)));
    }

    /// <summary>After b = a: b leaves whatever collection it shared before and shares a's, with every name already sharing it.</summary>
    private static void Alias(Path path, string name, string of)
    {
        Unalias(path, name);

        var group = (path.Aliases.GetValueOrDefault(of) ?? []).Add(of);
        foreach (var member in group)
            path.Aliases = path.Aliases.SetItem(member, (path.Aliases.GetValueOrDefault(member) ?? ImmutableHashSet.Create<string>(StringComparer.Ordinal)).Add(name));

        path.Aliases = path.Aliases.SetItem(name, group.WithComparer(StringComparer.Ordinal));
    }

    /// <summary>A variable given a new value shares nothing with anyone any more.</summary>
    private static void Unalias(Path path, string name)
    {
        if (!path.Aliases.TryGetValue(name, out var others)) return;

        path.Aliases = path.Aliases.Remove(name);
        foreach (var other in others)
        {
            if (!path.Aliases.TryGetValue(other, out var theirs)) continue;
            var remaining = theirs.Remove(name);
            path.Aliases = remaining.IsEmpty ? path.Aliases.Remove(other) : path.Aliases.SetItem(other, remaining);
        }
    }

    private static void Drop(Path path, IEnumerable<string> names)
    {
        var dropped = names.ToList();
        foreach (var name in dropped) Unalias(path, name);
        path.Store = path.Store.RemoveRange(dropped);
        path.Truths = path.Truths.RemoveRange(dropped);
        ForgetTypes(path, dropped);
        path.Reassigned = path.Reassigned.Union(dropped);
    }

    /// <summary>
    /// Other code has run: whatever this function does not own may have changed, and so may any variable whose address
    /// may have been kept somewhere.
    /// </summary>
    private void ForgetOutside(Path path)
    {
        ForgetAnswers(path, answer => answer.OfOutside);
        Drop(path, path.Store.Keys.Concat(path.Truths.Keys).Concat(path.OfTypes.Keys.Select(tested => tested.Variable)).Where(name => !IsOwn(name) || Addresses.Kept.Contains(name)).Distinct(StringComparer.Ordinal).ToList());
    }

    /// <summary>A call or a write through a pointer has changed these variables, or may have.</summary>
    private void Forget(Path path, IEnumerable<string> changed)
    {
        var known = changed.Where(name => path.Store.ContainsKey(name) || path.Truths.ContainsKey(name) || path.OfTypes.Keys.Any(tested => tested.Variable == name)).Distinct(StringComparer.Ordinal).ToList();
        if (known.Count > 0) Drop(path, known);
        ForgetAnswers(path, answer => answer.Variables.Overlaps(changed));
    }

    private SymNumber Approximate(bool whole) => new(_symbols.New("an approximation", SymbolOrigin.Approximation, whole), whole);

    /// <summary>
    /// An operation the solver cannot follow, such as the product of two unknowns: still an approximation, but the same
    /// operation on the same values is always the same symbol, so two paths - or two versions - that compute it agree.
    /// </summary>
    private SymNumber Applied(string operation, bool whole, params LinearTerm[] operands)
    {
        var key = $"{operation}|{whole}|{string.Join("|", operands.Select(o => o.ToString()))}";
        if (!_applied.TryGetValue(key, out var term))
        {
            term = _symbols.New("an approximation", SymbolOrigin.Approximation, whole, applies: new Application(operation, operands));
            _applied[key] = term;
        }

        return new SymNumber(term, whole);
    }

    private LinearTerm ApproximateLength(Path path)
    {
        var length = _symbols.New("an approximation", SymbolOrigin.Approximation);
        path.Constraints = path.Constraints.Add(Constraint.AtLeast(length, 0));
        return length;
    }

    /// <summary>What a witness calls a value: the variable, or the code it comes from, as the program writes them.</summary>
    private string Subject(Expr expression) => expression switch
    {
        Name name => Named(name.Identifier),
        Call call when IsNamedAsWritten => $"what `{Quote(call)}` returns",
        _ when IsNamedAsWritten => $"`{Quote(expression)}`",
        Call call => $"what `{IrText.AsWritten(call)}` returns",
        _ => $"`{IrText.AsWritten(expression)}`",
    };

    /// <summary>Whether the program writes what the IR calls page.kind its own way: page->kind, Kind::Small, d.kind of a receiver d.</summary>
    private bool IsNamedAsWritten => _language is SourceLanguage.PowerShell or SourceLanguage.C or SourceLanguage.Cpp or SourceLanguage.Go or SourceLanguage.Swift;

    /// <summary>A variable as a witness says it - by the name the program gives it, not the IR's own - in backquotes.</summary>
    private string Named(string variable) => variable switch
    {
        Proofs.ContractText.ResultName => "the value it gives back",

        // The graph's own copy of what a loop goes through is what the program wrote there.
        _ when MadeNames.IsMade(variable) && HeldByTheGraph.TryGetValue(variable, out var written) => $"`{(IsNamedAsWritten ? Quote(written) : IrText.AsWritten(written))}`",
        _ => $"`{IrText.AsWritten(variable)}`",
    };

    private Dictionary<string, Expr> HeldByTheGraph => _heldByTheGraph ??= _graph.Blocks.SelectMany(block => block.Instructions).OfType<AssignInstruction>()
        .Select(assign => (Name: (assign.Target as Name)?.Identifier ?? "", assign.Value))
        .Where(held => MadeNames.IsMade(held.Name))
        .GroupBy(held => held.Name, StringComparer.Ordinal)
        .Where(held => held.Count() == 1)
        .ToDictionary(held => held.Key, held => held.First().Value, StringComparer.Ordinal);

    private Dictionary<string, Expr>? _heldByTheGraph;

    /// <summary>A value of a declared type, with a fresh symbol for what is not known and the type's own limits.</summary>
    private SymbolicValue FromType(IrType type, string describes, SymbolOrigin origin, Path path, string? variable = null)
    {
        if (IsPhp) return PhpFromType(type, describes, origin, path, variable);
        if ((IsKotlin || IsSwift) && type.Nullable) return SymUnknown.Value;
        if (OwnTypes.Contains(type.Name)) return (IsKotlin || IsSwift) && type.SaidToBeThere ? new SymOther(type.Name) : SymUnknown.Value;
        if (IsPowerShell && type.Name is "Queue" or "Stack" or "LinkedList") return new SymSequence(CollectionKind.Set, Length(describes, SymbolOrigin.Length, path, variable));

        var lengthOrigin = origin == SymbolOrigin.Input ? SymbolOrigin.TextLength : SymbolOrigin.Length;

        switch (type.Name)
        {
            case "int" or "long" or "short" or "byte" or "sbyte" or "uint" or "ulong" or "ushort" or "char" or "nint" or "Integer" or "Long"
                or "Short" or "Byte" or "Character" or "Int32" or "Int64":
                var whole = _symbols.New(describes, origin, variable: variable);
                if (!IsPython && Limits(type.Name) is { } limits)
                    path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(whole, LinearTerm.Of(limits.Low)), Constraint.AtMost(whole, LinearTerm.Of(limits.High))]);
                return new SymNumber(whole, true);

            case "float" or "double" or "decimal" or "Double" or "Float" or "Decimal":
                if (KeepsProofs) path.Inexact ??= $"`{variable ?? describes}` is a {type.Name}";
                return new SymNumber(_symbols.New(describes, origin, isWhole: false, variable: variable), false);

            case "bool" or "boolean" or "Boolean":
                var bit = _symbols.New(describes, origin is SymbolOrigin.Parameter or SymbolOrigin.Outside or SymbolOrigin.Input ? SymbolOrigin.Flag : SymbolOrigin.Derived,
                    variable: variable);
                path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(bit, 0), Constraint.AtMost(bit, 1)]);
                return new SymTruth(Condition.Of(Constraint.AtLeast(bit, 1)));

            case "str" or "string" or "String":
                var characters = _symbols.New(describes, SymbolOrigin.TextLength, variable: variable);
                path.Constraints = path.Constraints.Add(Constraint.AtLeast(characters, 0));
                return new SymText(characters);

            case "list" or "List" or "ArrayList" or "LinkedList" or "array" or "tuple" or "IList" or "ICollection" or "Collection" or "Deque"
                or "ArrayDeque" or "Stack" or "Queue" or "Vector" or "IReadOnlyList" or "IReadOnlyCollection" or PowerShellForms.WalkedType:
            case "MutableList" or "Array" or "IntArray" or "LongArray" or "ShortArray" or "ByteArray" or "DoubleArray" or "FloatArray" or "BooleanArray" or "CharArray" when IsKotlin:
            case "Array" or "ContiguousArray" or "ArraySlice" when IsSwift:
                return new SymSequence(type.Name == "tuple" ? CollectionKind.Tuple : CollectionKind.List, Length(describes, lengthOrigin, path, variable));

            case "set" or "Set" or "HashSet" or "TreeSet" or "ISet" or "SortedSet":
            case "MutableSet" or "LinkedHashSet" when IsKotlin:
                return new SymSequence(CollectionKind.Set, Length(describes, lengthOrigin, path, variable));

            case "dict" or "Dictionary" or "Map" or "HashMap" or "TreeMap" or "IDictionary" or "SortedDictionary":
            case "MutableMap" or "LinkedHashMap" when IsKotlin:
                return new SymSequence(CollectionKind.Dictionary, Length(describes, lengthOrigin, path, variable));

            case "None":
                return SymNull.Value;

            default:
                return (IsKotlin || IsSwift) && type.SaidToBeThere ? new SymOther(type.Name) : SymUnknown.Value;
        }
    }

    private LinearTerm Length(string describes, SymbolOrigin origin, Path path, string? variable = null)
    {
        var length = _symbols.New(describes, origin, variable: variable);
        path.Constraints = path.Constraints.Add(Constraint.AtLeast(length, 0));
        return length;
    }

    private (Rational Low, Rational High)? Limits(string type) => type switch
    {
        "int" or "Integer" or "Int32" => (int.MinValue, int.MaxValue),
        "long" or "Long" or "Int64" or "nint" => (long.MinValue, long.MaxValue),
        "short" or "Short" => (short.MinValue, short.MaxValue),
        "byte" or "Byte" when _language == SourceLanguage.Java => (sbyte.MinValue, sbyte.MaxValue),
        "byte" or "Byte" => (0, 255),
        "sbyte" => (sbyte.MinValue, sbyte.MaxValue),
        "char" or "Character" or "ushort" => (0, 65535),
        "uint" => (0, uint.MaxValue),
        "ulong" => (Rational.Zero, new Rational(ulong.MaxValue, 1)),
        _ => null,
    };

    /// <summary>Something not known that is used as a number: from now on it is one, with its own symbol.</summary>
    private SymNumber AsNumber(Expr source, SymbolicValue value, Path path, bool whole)
    {
        if (value is SymNumber number) return number;

        var name = VariableOf(source);
        var written = AsTheProgramHasIt(source);
        if (NumberKept(written, path) is { } same)
        {
            if (name is not null) Changed(path, name, same, isLearned: true);
            return same;
        }

        var givenBack = source is Call asked ? GivesBackNumber?.Invoke(asked) : null;
        whole &= givenBack is not { MayBeAFraction: true };

        var truth = name is null ? null : path.Truths.GetValueOrDefault(name);
        var origin = InputName(name, path) is not null ? SymbolOrigin.Parameter : SymbolOrigin.Outside;
        if (KeepsProofs && origin == SymbolOrigin.Parameter) _report.TakenAsNumbers.Add(name!);
        var made = new SymNumber(_symbols.New(name is null ? Subject(source) : Named(name), origin, whole, name), whole);

        // Tested for truth before it was known to be a number: where it was true it is not 0, and where it was not it is.
        if (truth is not null && path.Constraints.Contains(Constraint.AtLeast(truth, 1))) path.Constraints = path.Constraints.Add(Constraint.Different(made.Term, 0));
        else if (truth is not null && path.Constraints.Contains(Constraint.AtLeast(truth, 1).Negated())) path.Constraints = path.Constraints.Add(Constraint.Same(made.Term, 0));
        if (givenBack is var (oneOf, _))
        {
            if (IsExactAsANumber(oneOf.Low)) path.Constraints = path.Constraints.Add(Constraint.AtLeast(made.Term, LinearTerm.Of((long)oneOf.Low)));
            if (IsExactAsANumber(oneOf.High)) path.Constraints = path.Constraints.Add(Constraint.AtMost(made.Term, LinearTerm.Of((long)oneOf.High)));
        }

        if (IsHowManyThereAre(written)) path.Constraints = path.Constraints.Add(Constraint.AtLeast(made.Term, 0));
        if (name is not null) Changed(path, name, made, isLearned: true);
        KeepNumber(written, made, path);
        return made;
    }

    private static bool IsExactAsANumber(double limit) => Math.Abs(limit) < 1L << 53 && Math.Floor(limit) == limit;

    /// <summary>Whether an expression asks how many something holds, or how long it is, which is never below 0: len(rows), rows.size(), rows.length.</summary>
    private bool IsHowManyThereAre(Expr expression) => expression switch
    {
        Call { Callee: Name { Identifier: "cap" } } => _language == SourceLanguage.Go,

        // Go's len(rows) is read as the length of rows; a field the program calls Length may hold anything.
        Member { MemberName: "Length" } when _language == SourceLanguage.Go => Quote(expression).StartsWith("len(", StringComparison.Ordinal),
        Call { Callee: Name { Identifier: "strlen" } } => _language is SourceLanguage.C or SourceLanguage.Cpp,
        Call { Callee: Member { MemberName: "size" or "length" }, Arguments.Count: 0 } => _language is SourceLanguage.Java or SourceLanguage.Cpp,
        Call { Callee: Member { MemberName: "Count" or "LongCount" } } => _language == SourceLanguage.CSharp,
        Call { Callee: Member { MemberName: "len" }, Arguments.Count: 0 } => _language == SourceLanguage.Rust,
        Member { MemberName: "length" } => _language is SourceLanguage.Java or SourceLanguage.JavaScript,
        Member { MemberName: "size" } => _language == SourceLanguage.JavaScript,
        Member { MemberName: var named } when named.Equals("Count", StringComparison.OrdinalIgnoreCase) || named.Equals("Length", StringComparison.OrdinalIgnoreCase) =>
            _language is SourceLanguage.CSharp or SourceLanguage.PowerShell,
        _ => false,
    };

    /// <summary>Something not known that is gone through or measured: from now on it is a collection with its own length.</summary>
    private SymSequence AsSequence(Expr source, Path path)
    {
        var name = VariableOf(source);
        var made = new SymSequence(CollectionKind.List, name is not null && path.HadByOthers.Contains(name)
            ? ApproximateLength(path)
            : LengthAskedFor(name, path) ?? Length(name is null ? Subject(source) : Named(name), SymbolOrigin.Length, path, InputName(name, path)));

        // Tested for truth before it was measured: a collection is true exactly when it is not empty, so the flag that
        // stood for its truth and the length it has now must agree - at least one item when true, none when false.
        if (name is not null && path.Truths.TryGetValue(name, out var flag))
            path.Constraints = path.Constraints.AddRange([
                Constraint.AtLeast(made.Length, flag),

                // In PowerShell a list of one item that is false is false too.
                Constraint.AtMost(made.Length, flag * LongestCollection + LinearTerm.Of(IsPowerShell ? 1 : 0)),
            ]);

        if (name is not null) Changed(path, name, made, isLearned: true);
        return made;
    }

    /// <summary>More items than any collection in any of the languages can hold: Python's own limit, sys.maxsize.</summary>
    private static readonly Rational LongestCollection = new(long.MaxValue, 1);

    /// <summary>Which way the test at <paramref name="at"/> goes on this path: as chosen before, or as the path decides it.</summary>
    /// <remarks>
    /// Once the choice is made the instruction runs again from its start, so a test that assigns as it is worked out -
    /// (found = text.match(pattern)) ? found[0] : "" - is worked out again for what it assigns. What it reads that is typed
    /// is the same symbol as when the choice was made (<see cref="TypedSymbol"/>), so the choice still holds of it.
    /// </remarks>
    private bool Choose(Expr at, Expr test, Path path)
    {
        if (!path.Choices.TryGetValue(at, out var chosen)) return Settle(at, Truth(test, path), test);

        // Run again, the test is worked out again just as it was the first time: for what it assigns, and for what it
        // measures or tests for the first time, which is given the very symbol the choice was made about.
        _ = Truth(test, path);
        return chosen;
    }

    private bool Choose(Expr at, Condition condition, Path path) =>
        path.Choices.TryGetValue(at, out var chosen) ? chosen : Settle(at, condition);

    private static bool Settle(Expr at, Condition condition, Expr? test = null) =>
        condition is Known known ? known.Value : throw new ChoiceNeeded(at, condition, test);

    private Condition Truth(Expr expression, Path path) =>
        WorkedOut(expression, path) is var truth && truth is Undecided && AnswerTo(expression, path) is { } kept ? kept : truth;

    private Condition WorkedOut(Expr expression, Path path) => expression switch
    {
        Unary { Operator: UnaryOperator.Not } negation => Truth(negation.Operand, path).Not(),
        Binary { Operator: BinaryOperator.And } both => Choose(both, both.Left, path) ? Truth(both.Right, path) : Condition.False,
        Binary { Operator: BinaryOperator.Or } either => Choose(either, either.Left, path) ? Condition.True : Truth(either.Right, path),
        Binary comparison when IsComparison(comparison.Operator) => Compare(comparison, path),
        Opaque { What: "instanceof" or "is pattern", Parts: [var instance, ..] } typeTest => OfAnInstance(typeTest, instance, path),
        Call asked => Answer(asked, path),
        _ when VariableOf(expression) is { } name && !_volatile.Contains(name) && Evaluate(expression, path) is SymUnknown => Flag(name, path),
        Opaque asked when IsRust && !KeepsProofs && Evaluate(expression, path) is SymUnknown => Asked(asked, path),
        _ => TruthOf(Evaluate(expression, path), path),
    };

    /// <summary>
    /// Whether a variable holding something not known is true: one symbol, kept until the variable is assigned again,
    /// so two tests of the same flag always agree.
    /// </summary>
    private Condition Flag(string name, Path path)
    {
        if (!path.Truths.TryGetValue(name, out var bit))
        {
            bit = DeclaredPointers.Contains(name)
                ? _symbols.NewPointerTest(Named(name), InputName(name, path))
                : _symbols.New(Named(name), SymbolOrigin.Flag, variable: InputName(name, path));
            path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(bit, 0), Constraint.AtMost(bit, 1)]);
            Tie(new KeptAnswer(bit, true, Asks.Truth, name, null, [], [], false, false, false), path);
            path.Truths = path.Truths.SetItem(name, bit);
        }

        return Condition.Of(Constraint.AtLeast(bit, 1));
    }

    /// <summary>An instance of anything is not nothing.</summary>
    private Condition OfAnInstance(Opaque test, Expr instance, Path path)
    {
        var answer = TruthOf(Evaluate(test, path), path);
        if (IsNothingHere(instance, path)) return Condition.False;
        if (answer is Known || test.AsksFor is not { } type) return answer;
        return VariableOf(instance) is { } name && Read(name, path) is SymOther { What: var made } && made == type ? Condition.True : AnsweredBefore(test, instance, type, path) ?? answer;
    }

    /// <summary>
    /// Whether a variable's value is of a type: one symbol for each type asked for, kept until the variable is given another
    /// value, so that a path goes the same way at the same test each time. Null where the value is not kept from one test to the next.
    /// </summary>
    private Condition? AnsweredBefore(Expr test, Expr asked, string type, Path path)
    {
        if (KeepsProofs || VariableOf(asked) is not { } name || _volatile.Contains(name)) return null;

        if (!path.OfTypes.TryGetValue((name, type), out var bit))
        {
            bit = _symbols.New($"`{Quote(test)}`", SymbolOrigin.Flag);
            path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(bit, 0), Constraint.AtMost(bit, 1)]);
            Tie(new KeptAnswer(bit, true, Asks.Type, name, null, [], [], false, false, false), path);
            path.OfTypes = path.OfTypes.SetItem((name, type), bit);
        }

        return Condition.Of(Constraint.AtLeast(bit, 1));
    }

    /// <summary>
    /// Whether what a call gives back is true. A list a program looks a value up in - names.includes(user?.name) - holds
    /// values that are there, so nothing is not in it. And a function whose answer is not known, asked about a value that
    /// is nothing on this path - isReady(user) - may answer the other way for just that, so the path may be one the
    /// program never takes.
    /// </summary>
    private Condition Answer(Call asked, Path path)
    {
        var answer = TruthOf(Evaluate(asked, path), path);
        if (answer is Known || !asked.Arguments.Any(argument => IsNothingHere(argument.Value, path))) return answer;

        if (_language == SourceLanguage.JavaScript && asked is { Callee: Member { MemberName: "includes", Target: var list }, Arguments.Count: 1 } && !Failures.HoldsNothing(list))
            return Condition.False;

        path.OutsideDecided = true;
        return answer;
    }

    /// <summary>Whether an expression just worked out was nothing: a variable that holds nothing, or a?.b where the path has a as nothing.</summary>
    private bool IsNothingHere(Expr expression, Path path) => expression switch
    {
        Name { SaidToBeThere: false } name => Read(name.Identifier, path) is SymNull,
        Member when VariableOf(expression) is { } field => Read(field, path) is SymNull,
        Conditional { Test: Binary { Left: var start }, WhenFalse: Literal { Kind: LiteralKind.Null } } => IsNothingHere(start is AssignValue { Target: var held } ? held : start, path),
        _ => false,
    };

    /// <summary>What typeof of nothing is, against the kind a test asks for: "object" for null and "undefined" for undefined. Null where which nothing it is decides, and is not known.</summary>
    private static bool? NothingIsOfKind(SymNull nothing, string kind) => (kind, nothing.Is) switch
    {
        ("undefined" or "object", NothingKind.NullOrUndefined) => null,
        ("undefined", var which) => which == NothingKind.Undefined,
        ("object", var which) => which == NothingKind.Null,
        _ => false,
    };

    private static bool IsComparison(BinaryOperator op) =>
        op is BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater
            or BinaryOperator.GreaterOrEqual or BinaryOperator.Is or BinaryOperator.IsNot;

    private Condition TruthOf(SymbolicValue value, Path path) => IsPowerShell ? PowerShellTruth(value, path) : IsPhp ? PhpTruth(value, path) : TruthOf(value);

    private static Condition TruthOf(SymbolicValue value) => value switch
    {
        SymTruth truth => truth.Condition,
        SymNumber number => Condition.Of(Constraint.Different(number.Term, 0)),
        SymText text => Condition.Of(Constraint.AtLeast(text.Length, 1)),
        SymSequence sequence => Condition.Of(Constraint.AtLeast(sequence.Length, 1)),
        SymRange { Step.Sign: > 0 } range => Condition.Of(Constraint.Below(range.Start, range.Stop)),
        SymRange range => Condition.Of(Constraint.Above(range.Start, range.Stop)),
        SymNull => Condition.False,
        SymOther => Condition.True,
        _ => Condition.Either,
    };

    private Condition Compare(Binary comparison, Path path)
    {
        if (IsPowerShell) return PowerShellCompare(comparison, path);
        if (IsPhp) return PhpCompare(comparison, path);
        if (IsBash) return BashCompare(comparison, path);

        var op = comparison.Operator;

        if (op is BinaryOperator.Equal or BinaryOperator.NotEqual && Abstract.Evaluator.TypeOfTest(comparison) is var (asked, kind) && Evaluate(asked, path) is SymNull nothingAsked &&
            NothingIsOfKind(nothingAsked, kind) is { } isOfIt)
            return isOfIt == (op == BinaryOperator.Equal) ? Condition.True : Condition.False;

        if (IsNullLiteral(comparison.Right) || IsNullLiteral(comparison.Left))
        {
            var tested = IsNullLiteral(comparison.Right) ? comparison.Left : comparison.Right;
            var other = Evaluate(tested, path);
            var nothing = (Literal)(IsNullLiteral(comparison.Right) ? comparison.Right : comparison.Left);
            var equal = op is BinaryOperator.Equal or BinaryOperator.Is;
            var name = VariableOf(tested);
            if ((IsKotlin || IsSwift) && name is not null && _declared.TryGetValue(name, out var declared) && declared.SaidToBeThere) return equal ? Condition.False : Condition.True;

            if (other is SymUnknown && !(name is not null && _volatile.Contains(name)))
            {
                var parameter = InputName(name, path);

                // Kotlin's and Swift's compilers let no null into a parameter whose type leaves no room for it.
                if ((IsKotlin || IsSwift) && parameter is not null && IsSaidToBeThere(parameter)) return equal ? Condition.False : Condition.True;

                if (Choose(comparison, IsNothing(tested, nothing, comparison.Strict, path) ?? Condition.Either, path))
                {
                    other = comparison.Strict ? SymNull.Of(nothing.Nothing) : SymNull.Value;
                    if (name is not null) Changed(path, name, other, isLearned: true);

                    // A test of a parameter whose own type leaves no room for nothing - user: User, then user?.name - does not say it can be.
                    if (parameter is null || IsSaidToBeThere(parameter)) path.OutsideDecided = true;
                    else path.NullParameters = path.NullParameters.Add(parameter);
                    path.Facts = path.Facts.Add($"{Subject(tested)} is {NullWord}");
                }
                else if (parameter is not null && !path.NotNullParameters.Contains(parameter))
                {
                    path.NotNullParameters = path.NotNullParameters.Add(parameter);
                }
            }

            // A Go list with nothing in it may be nil or not: []int{} is not, and one never given a value is.
            if (_language == SourceLanguage.Go && other is SymSequence { Items: null or { Count: 0 } }) return Condition.Either;

            return SameNothing(comparison, other, SymNull.Of(nothing.Nothing)) == equal ? Condition.True : Condition.False;
        }

        var left = Evaluate(comparison.Left, path);
        var right = Evaluate(comparison.Right, path);

        if ((left is SymNull || right is SymNull) && op is BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Is or BinaryOperator.IsNot)
            return SameNothing(comparison, left, right) == (op is BinaryOperator.Equal or BinaryOperator.Is) ? Condition.True : Condition.False;

        if (left is SymUnknown && comparison.Left is Name { Identifier: var leftName } && _numeric.Contains(leftName)) left = AsNumber(comparison.Left, left, path, !IsPython);
        if (right is SymUnknown && comparison.Right is Name { Identifier: var rightName } && _numeric.Contains(rightName)) right = AsNumber(comparison.Right, right, path, !IsPython);

        if (left is SymNumber known && right is SymUnknown) right = AsNumber(comparison.Right, right, path, !IsPython && known.Whole);
        if (right is SymNumber other2 && left is SymUnknown) left = AsNumber(comparison.Left, left, path, !IsPython && other2.Whole);

        // A proof takes two values of no known type put in order with < or > to be numbers - an assumption it says, as
        // TakenAsNumbers records it - rather than leave the test as one it cannot follow.
        if (KeepsProofs && left is SymUnknown && right is SymUnknown && comparison.Left is Name && comparison.Right is Name &&
            op is BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual)
        {
            left = AsNumber(comparison.Left, left, path, !IsPython);
            right = AsNumber(comparison.Right, right, path, !IsPython);
        }

        // C compares a number that has a sign with one that has none as if it had none either.
        if (!KeepsProofs && Unsigned.BitsComparedIn(comparison) is { } bits && left is SymNumber && right is SymNumber)
        {
            if (Unsigned.HasASign(comparison.Left)) left = WithoutASign(left, bits, path);
            if (Unsigned.HasASign(comparison.Right)) right = WithoutASign(right, bits, path);
        }

        (left, right) = Beside(comparison, left, right);
        if (left is SymNumber a && right is SymNumber b)
        {
            return op switch
            {
                BinaryOperator.Less => Condition.Of(Constraint.Below(a.Term, b.Term)),
                BinaryOperator.LessOrEqual => Condition.Of(Constraint.AtMost(a.Term, b.Term)),
                BinaryOperator.Greater => Condition.Of(Constraint.Above(a.Term, b.Term)),
                BinaryOperator.GreaterOrEqual => Condition.Of(Constraint.AtLeast(a.Term, b.Term)),
                BinaryOperator.Equal => Condition.Of(Constraint.Same(a.Term, b.Term)),
                BinaryOperator.NotEqual => Condition.Of(Constraint.Different(a.Term, b.Term)),
                _ => Condition.Either,
            };
        }

        if (left is SymText { Known: { } first } && right is SymText { Known: { } second } && _language != SourceLanguage.Java &&
            op is BinaryOperator.Equal or BinaryOperator.NotEqual)
            return (first == second) == (op == BinaryOperator.Equal) ? Condition.True : Condition.False;

        return Condition.Either;
    }

    /// <summary>
    /// Whether two values, one of them nothing, are equal: both nothing - and for JavaScript's === and !==, not one null and
    /// the other undefined. A nothing the program does not say is null or undefined is taken to be the one it is compared with.
    /// </summary>
    private static bool SameNothing(Binary comparison, SymbolicValue one, SymbolicValue other) =>
        one is SymNull first && other is SymNull second && !(comparison.Strict && Nothings.AreDifferent(first.Is, second.Is));

    private SymbolicValue UnaryValue(Unary unary, Path path)
    {
        if (unary.Operator == UnaryOperator.Not) return new SymTruth(Truth(unary.Operand, path).Not());

        var operand = Evaluate(unary.Operand, path);
        if (operand is SymUnknown && VariableOf(unary.Operand) is not null) operand = AsNumber(unary.Operand, operand, path, !IsPython);

        if (KeepsProofs && unary.Operator == UnaryOperator.Negate && operand is SymNumber negated) return Watched(unary, negated with { Term = -negated.Term }, path);

        return (unary.Operator, operand) switch
        {
            (UnaryOperator.Negate, SymNumber number) => WithoutASign(number with { Term = -number.Term }, KeepsProofs ? null : Unsigned.BitsOf(unary), path),
            (UnaryOperator.Plus, SymNumber number) => number,
            (UnaryOperator.BitNot, SymNumber number) => number with { Term = -number.Term - LinearTerm.Of(1) },
            _ => SymUnknown.Value,
        };
    }

    private WholeNumberAnswers WholeByType => _wholeByType ??= new WholeNumberAnswers(_language, _declared, _graph.Function);

    private WholeNumberAnswers? _wholeByType;

    private SymbolicValue BinaryValue(Binary binary, Path path)
    {
        switch (binary.Operator)
        {
            case BinaryOperator.And:
                return Choose(binary, binary.Left, path)
                    ? IsPython ? Evaluate(binary.Right, path) : new SymTruth(Truth(binary.Right, path))
                    : IsPython ? Evaluate(binary.Left, path) : new SymTruth(Condition.False);

            case BinaryOperator.Or:
                return Choose(binary, binary.Left, path)
                    ? IsPython ? Evaluate(binary.Left, path) : new SymTruth(Condition.True)
                    : IsPython ? Evaluate(binary.Right, path) : new SymTruth(Truth(binary.Right, path));

            case var op when IsComparison(op):
                return new SymTruth(Compare(binary, path));

            case BinaryOperator.In or BinaryOperator.NotIn:
                var sought = Evaluate(binary.Left, path);
                Evaluate(binary.Right, path);
                if (IsPython && sought is SymNull && !Failures.HoldsNothing(binary.Right)) return new SymTruth(binary.Operator == BinaryOperator.In ? Condition.False : Condition.True);
                return new SymTruth(Condition.Either);
        }

        var left = Evaluate(binary.Left, path);
        var right = Evaluate(binary.Right, path);
        var numeric = binary.Operator is not BinaryOperator.Add;

        if ((left is SymUnknown || right is SymUnknown) && WholeByType.BothSides(binary))
        {
            if (left is SymUnknown && VariableOf(binary.Left) is null) left = Approximate(true);
            if (right is SymUnknown && VariableOf(binary.Right) is null) right = Approximate(true);
        }

        if (right is SymNumber r && left is SymUnknown) left = AsNumber(binary.Left, left, path, !IsPython && r.Whole);
        if (left is SymNumber l && right is SymUnknown) right = AsNumber(binary.Right, right, path, !IsPython && l.Whole);
        if (numeric && left is SymUnknown && right is SymUnknown && VariableOf(binary.Left) is not null && VariableOf(binary.Right) is not null)
        {
            left = AsNumber(binary.Left, left, path, !IsPython);
            right = AsNumber(binary.Right, right, path, !IsPython);
        }

        // Where a sum has no sign both its numbers lose theirs before it is worked out: -1 / 2u is 2,147,483,647 in C.
        if (!KeepsProofs && binary.Operator is BinaryOperator.Divide or BinaryOperator.Modulo && Unsigned.BitsOf(binary) is { } bits)
        {
            if (Unsigned.HasASign(binary.Left)) left = WithoutASign(left, bits, path);
            if (Unsigned.HasASign(binary.Right)) right = WithoutASign(right, bits, path);
        }

        (left, right) = Beside(binary, left, right);
        if (left is SymNumber a && right is SymNumber b)
            return KeepsProofs ? Watched(binary, Arithmetic(binary, a, b, path), path) : InItsType(binary, WithoutASign(Arithmetic(binary, a, b, path), Unsigned.BitsOf(binary), path));

        if (binary.Operator is BinaryOperator.Divide or BinaryOperator.FloorDivide or BinaryOperator.Modulo)
            OutcomeAt("analysis-division-by-zero", binary.Span, binary.Right).Unsure = true;

        // prices + [5] is a list of at least one, whatever prices is: Python adds nothing else to a list.
        if (IsPython && binary.Operator == BinaryOperator.Add && (left, right) is (SymUnknown, SymSequence { Kind: CollectionKind.List }) or (SymSequence { Kind: CollectionKind.List }, SymUnknown))
        {
            var longer = ApproximateLength(path);
            path.Constraints = path.Constraints.Add(Constraint.AtLeast(longer, ((left as SymSequence) ?? (SymSequence)right).Length));
            return new SymSequence(CollectionKind.List, longer);
        }

        if (binary.Operator == BinaryOperator.Add)
        {
            if (left is SymText first && right is SymText second)
                return new SymText(first.Length + second.Length, first.Known is { } x && second.Known is { } y ? x + y : null);
            if (!IsPython && (left is SymText || right is SymText)) return new SymText(ApproximateLength(path));
            if (left is SymSequence { Kind: CollectionKind.List or CollectionKind.Tuple } one && right is SymSequence two && one.Kind == two.Kind)
                return new SymSequence(one.Kind, one.Length + two.Length, one.Items is { } p && two.Items is { } q ? [.. p, .. q] : null);
        }

        return SymUnknown.Value;
    }

    private UnsignedNumbers? _unsigned;

    private UnsignedNumbers Unsigned => _unsigned ??= new UnsignedNumbers(_language, _declared);

    private Fractions? _fractional;

    private Fractions Fractional => _fractional ??= new Fractions(_language, _declared);

    /// <summary>Two numbers as they are once each is made what the other is, where they are of different types.</summary>
    private (SymbolicValue Left, SymbolicValue Right) Beside(Binary both, SymbolicValue left, SymbolicValue right)
    {
        return (Made(both.Left, both.Right, left), Made(both.Right, both.Left, right));

        SymbolicValue Made(Expr side, Expr other, SymbolicValue value) =>
            !KeepsProofs && value is SymNumber { Term.IsConstant: true } known ? known with { Term = LinearTerm.Of(Fractional.Beside(side, other, known.Term.Constant)) } : value;
    }

    /// <summary>A fraction known exactly as the type it is worked out in has it: 0.1 + 0.2 in doubles is a little over 0.3.</summary>
    private SymbolicValue InItsType(Binary sum, SymbolicValue answer) =>
        answer is SymNumber { Whole: false, Term.IsConstant: true } fraction ? fraction with { Term = LinearTerm.Of(Fractional.WorkedOut(sum, fraction.Term.Constant)) } : answer;

    /// <summary>
    /// A number as a type without a sign has it: one below 0 has the number one past the type's largest added. One that may be
    /// either is taken to be the one it was meant to be, not below 0: which it is, is not a way through the code.
    /// </summary>
    private SymbolicValue WithoutASign(SymbolicValue value, int? bits, Path path)
    {
        if (bits is not { } size || value is not SymNumber { Whole: true } number) return value;

        var past = UnsignedNumbers.PastTheLargest(size);
        if (number.Term.IsConstant && number.Term.Constant is { IsInteger: true, Numerator: var known })
            return known.Sign >= 0 && known < past ? number : number with { Term = LinearTerm.Of(new Rational(((known % past) + past) % past, 1)) };

        // Of one that is only an approximation nothing is known to begin with, and a limit on it would say no more.
        if (number.Term.Symbols.Any(symbol => _symbols[symbol].Origin == SymbolOrigin.Approximation)) return number;
        if (Solve(path.Constraints.Add(Constraint.Below(number.Term, 0))).IsUnsatisfiable) return number;

        var before = path.Constraints;
        if (Constrain(path, [Constraint.AtLeast(number.Term, 0)])) return number;

        path.Constraints = before;
        var wentRound = number with { Term = number.Term + LinearTerm.Of(new Rational(past, 1)) };
        return Constrain(path, [Constraint.AtLeast(wentRound.Term, 0)]) ? wentRound : Approximate(true);
    }

    /// <summary>
    /// A whole number made one of a type, by a cast or by the variable it is kept in: (byte) 300 is 44, and unsigned n = -1
    /// is 4,294,967,295. One not known is taken to be one that a smaller type has room for, as sums are taken to stay in an int.
    /// </summary>
    private SymbolicValue MadeToFit(Expr at, Expr? made, SymbolicValue value, string type, Path path)
    {
        if (!Failures.NumbersWrapRound(_language) && !IsRust || value is not SymNumber { Whole: true } number || Limits(type) is not var (lowest, highest)) return value;

        if (number.Term.IsConstant && number.Term.Constant is { IsInteger: true } known)
        {
            // Go's int has 64 bits.
            if (known >= lowest && known <= highest || type == "int" && _language == SourceLanguage.Go) return number;
            var size = (highest - lowest + 1).Numerator;
            var past = (known - lowest).Numerator % size;
            return number with { Term = LinearTerm.Of(lowest + new Rational(past.Sign < 0 ? past + size : past, 1)) };
        }

        var bits = UnsignedNumbers.Bits(type is "byte" && _language == SourceLanguage.Java ? null : type);
        var isSmall = type is "byte" or "Byte" or "sbyte" or "short" or "Short" or "ushort" or "char" or "Character";
        if (bits is null && !isSmall || made is not null && bits is not null && Unsigned.BitsOf(made) <= bits) return number;

        if (KeepsProofs)
        {
            if (!Solve(path.Constraints.Add(Constraint.Below(number.Term, LinearTerm.Of(lowest)))).IsUnsatisfiable || isSmall && !Solve(path.Constraints.Add(Constraint.Above(number.Term, LinearTerm.Of(highest)))).IsUnsatisfiable)
                path.Inexact ??= $"`{Quote(made ?? at)}` is made one of the numbers {type} has room for, {lowest} to {highest}, which changes one past them";
            return number;
        }

        if (WithoutASign(number, bits, path) is not SymNumber fitting) return number;
        return !isSmall || Constrain(path, [Constraint.AtLeast(fitting.Term, LinearTerm.Of(lowest)), Constraint.AtMost(fitting.Term, LinearTerm.Of(highest))]) ? fitting : Approximate(true);
    }

    private SymbolicValue Arithmetic(Binary binary, SymNumber a, SymNumber b, Path path)
    {
        var whole = a.Whole && b.Whole;

        switch (binary.Operator)
        {
            case BinaryOperator.Add:
                return new SymNumber(a.Term + b.Term, whole);
            case BinaryOperator.Subtract:
                return new SymNumber(a.Term - b.Term, whole);
            case BinaryOperator.Multiply when a.Term.IsConstant:
                return new SymNumber(b.Term * a.Term.Constant, whole);
            case BinaryOperator.Multiply when b.Term.IsConstant:
                return new SymNumber(a.Term * b.Term.Constant, whole);
            case BinaryOperator.Divide or BinaryOperator.FloorDivide or BinaryOperator.Modulo:
                CheckDivision(binary, a, b, path);
                return Quotient(binary.Operator, a, b, path);
            default:
                return Applied(binary.Operator.ToString(), whole, a.Term, b.Term);
        }
    }

    private void CheckDivision(Binary binary, SymNumber dividend, SymNumber divisor, Path path)
    {
        // JavaScript divides by zero into Infinity, or NaN, and goes on: nothing fails there, as the abstract checks hold too.
        if (_language == SourceLanguage.JavaScript) return;

        if (!IsPython && !(dividend.Whole && divisor.Whole))
        {
            OutcomeAt("analysis-division-by-zero", binary.Span, binary.Right).Unsure = true;
            return;
        }

        Check("analysis-division-by-zero", binary.Span, path, binary.Right, [[Constraint.Same(divisor.Term, 0)]], [Constraint.Different(divisor.Term, 0)]);
        if (!Constrain(path, [Constraint.Different(divisor.Term, 0)])) throw new PathEnded();
    }

    /// <summary>
    /// Dividing by a constant stays exact: the quotient q of x // k is a whole number with k·q ≤ x &lt; k·q + k. Java and C#
    /// round towards zero, which is the same only while x is not negative. Two whole numbers both known are divided there
    /// and then, as the language divides them, so (0 + 5) / 2 is 2 and a list can be read at it.
    /// </summary>
    private SymbolicValue Quotient(BinaryOperator op, SymNumber dividend, SymNumber divisor, Path path)
    {
        var whole = dividend.Whole && divisor.Whole;
        var trueDivision = op == BinaryOperator.Divide && (Failures.DivisionGivesReal(_language) || !whole);

        var name = $"{op}{(trueDivision ? "" : IsPython ? " floor" : " truncate")}";
        if (KeepsProofs && (trueDivision || _language == SourceLanguage.JavaScript) && op == BinaryOperator.Divide) path.Inexact ??= InexactDivision;
        if (!divisor.Term.IsConstant || divisor.Term.Constant.IsZero) return Applied(name, !trueDivision && whole, dividend.Term, divisor.Term);

        var k = divisor.Term.Constant;
        if (KeepsProofs && (trueDivision || _language == SourceLanguage.JavaScript) && op == BinaryOperator.Divide) path.Inexact ??= InexactDivision;
        if (trueDivision) return new SymNumber(dividend.Term * (Rational.One / k), false);
        if (whole && dividend.Term.IsConstant && dividend.Term.Constant.IsInteger && k.IsInteger)
            return new SymNumber(LinearTerm.Of(WholeQuotient(op, dividend.Term.Constant.Numerator, k.Numerator)), true);
        if (!whole || k.Sign < 0 || !IsPython && !Solve(path.Constraints.Add(Constraint.Below(dividend.Term, 0))).IsUnsatisfiable)
            return Applied(name, whole, dividend.Term, divisor.Term);

        var quotient = _symbols.New("a quotient", SymbolOrigin.Derived);
        path.Constraints = path.Constraints.AddRange([
            Constraint.AtMost(quotient * k, dividend.Term),
            Constraint.Below(dividend.Term, quotient * k + LinearTerm.Of(k)),
        ]);

        return op == BinaryOperator.Modulo ? new SymNumber(dividend.Term - quotient * k, true) : new SymNumber(quotient, true);
    }

    /// <summary>
    /// The quotient, or the remainder for %, of two known whole numbers as the language works them out: Python's // and %
    /// round down, so -7 // 2 is -4 and -7 % 2 is 1; the others round towards zero, so -7 / 2 is -3 and -7 % 2 is -1.
    /// </summary>
    private Rational WholeQuotient(BinaryOperator op, BigInteger dividend, BigInteger divisor)
    {
        var quotient = BigInteger.DivRem(dividend, divisor, out var remainder);
        if (IsPython && !remainder.IsZero && remainder.Sign < 0 != divisor.Sign < 0)
        {
            quotient -= 1;
            remainder += divisor;
        }

        return new Rational(op == BinaryOperator.Modulo ? remainder : quotient, 1);
    }

    private SymbolicValue CallValue(Call call, Path path)
    {
        if (MayReturnNull?.Invoke(call) == true)
        {
            if (call.Callee is Member called) Receiver(called, path);
            var passed = call.Arguments.Select(a => Evaluate(a.Value, path)).ToList();
            AfterUnknownCall(call, passed, path);
            return Lookup(call, SymUnknown.Value, null, path);
        }

        if (IsPowerShell) return PowerShellCall(call, path);
        if (IsPhp) return PhpCall(call, path);

        if (IsPython && call.Callee is Name { Identifier: var function } && !path.Store.ContainsKey(function) && !IsOwn(function) && Builtins.Contains(function))
            return Builtin(function, call, path);

        if (_language == SourceLanguage.Go && Abstract.Evaluator.MakesAGoError(call) && !path.Store.ContainsKey(((Name)((Member)call.Callee).Target).Identifier))
        {
            foreach (var argument in call.Arguments) Evaluate(argument.Value, path);
            return new SymOther("error");
        }

        if (call.Chooses is { } which && StaticCall("Math", which, call, path) is { } chosen) return chosen;

        // Asking for memory in C can come back with nothing; both ways are followed.
        if (_language is SourceLanguage.C or SourceLanguage.Cpp && call.Callee is Name { Identifier: var asked } &&
            asked is "malloc" or "calloc" or "realloc" or "strdup" or "strndup")
        {
            foreach (var argument in call.Arguments) Evaluate(argument.Value, path);
            return Lookup(call, new SymOther("memory"), null, path);
        }

        // Java 25's IO: println and print show what they are given, as System.out's do; readln shows its prompt, if it is
        // given one, and returns the line typed.
        if (_language == SourceLanguage.Java && call.Callee is Member { Target: Name { Identifier: "IO" }, MemberName: var ioMethod } &&
            ioMethod is "println" or "print" or "readln" && !path.Store.ContainsKey("IO") && !IsOwn("IO"))
        {
            var shown = call.Arguments.Select(a => Evaluate(a.Value, path)).ToList();
            if (ioMethod != "readln" || shown.Count > 0) path.Printed = path.Printed.Add(new SymSequence(CollectionKind.Tuple, shown.Count, shown));
            return ioMethod == "readln" ? Typed(call.Span.Line, path) : SymUnknown.Value;
        }

        if (!IsPython && call.Callee is Member { Target: Name { Identifier: var type }, MemberName: var helper } && !path.Store.ContainsKey(type) && !IsOwn(type) &&
            StaticCall(type, helper, call, path) is { } helped)
            return helped;

        if (IsPython && call.Callee is Member { Target: Name { Identifier: "re" }, MemberName: "match" or "search" or "fullmatch" } && !path.Store.ContainsKey("re"))
        {
            foreach (var argument in call.Arguments) Evaluate(argument.Value, path);
            return PatternTexts.AlwaysFindSomething(call) ? new SymOther("match") : Lookup(call, new SymOther("match"), null, path);
        }

        if (!IsPython && call.Callee is Member { Target: Member { Target: Name { Identifier: "System" }, MemberName: "out" }, MemberName: "println" or "print" })
        {
            var shown = call.Arguments.Select(a => Evaluate(a.Value, path)).ToList();
            path.Printed = path.Printed.Add(new SymSequence(CollectionKind.Tuple, shown.Count, shown));
            return SymUnknown.Value;
        }

        if (call.Callee is Member member)
        {
            var receiver = Receiver(member, path, checking: !Failures.NothingCanRunMethods(_language));
            var arguments = call.Arguments.Select(a => Evaluate(a.Value, path)).ToList();

            if ((IsKotlin ? KotlinMethod(member, receiver, arguments, call, path) : IsSwift ? SwiftMethod(member, receiver, arguments, call, path) : MethodValue(member, receiver, arguments, call, path)) is { } known) return known;

            AfterUnknownCall(call, arguments, path);
            if (call.ReadsIn == ReadIn.Nothing) return PickedAtRandom(member.MemberName, arguments, call, path) ?? SymUnknown.Value;
            return (call.ReadsIn == ReadIn.NotSaid ? InputValue(member.MemberName, call, path) : null) ?? SymUnknown.Value;
        }

        Evaluate(call.Callee, path);
        var values = call.Arguments.Select(a => Evaluate(a.Value, path)).ToList();
        AfterUnknownCall(call, values, path);
        return SymUnknown.Value;
    }

    /// <summary>
    /// A search or lookup that may find nothing - re.match, a dictionary's get - followed both ways: what it found, or
    /// the default given for nothing, which without one is null.
    /// </summary>
    private SymbolicValue Lookup(Call call, SymbolicValue found, SymbolicValue? missing, Path path)
    {
        // Nothing turns on what a call standing alone gives back, so it is no reason for what happens after it.
        if (ReferenceEquals(call, _answerNotKept)) return found;

        var foundNothing = $"{Subject(call)} is {NullWord}";
        if (!Choose(call, Condition.Either, path))
        {
            path.Facts = path.Facts.Remove(foundNothing);
            return found;
        }

        path.OutsideDecided = true;
        if (missing is not null) return missing;

        path.Facts = path.Facts.Add(foundNothing);
        return SymNull.Value;
    }

    /// <summary>The call the statement being followed makes for what it does, with nothing given what it gives back.</summary>
    private Expr? _answerNotKept;

    /// <param name="checking">False where the language lets a method run on nothing, so only reading a field is a mistake.</param>
    private SymbolicValue Receiver(Member member, Path path, bool checking = true)
    {
        Record(member.Span);
        var target = Evaluate(member.Target, path);
        if (checking) Dereferenced(member.Span, path, member.Target, target);
        return target;
    }

    /// <summary>A value used as an object: a path where it is null fails here, and every other path shows it reached this safely.</summary>
    private void Dereferenced(SourceSpan span, Path path, Expr target, SymbolicValue value)
    {
        // Kotlin's compiler lets a plain dot stand only where the value is there, or before a function that takes null too, and Swift's only where it is.
        if (!IsKotlin && !IsSwift) GoneThrough(span, path, target, value);
    }

    private void GoneThrough(SourceSpan span, Path path, Expr target, SymbolicValue value)
    {
        if (value is SymNull nothing)
        {
            var failing = OutcomeAt("analysis-null-used", span, target);
            failing.Nothing = failing.Nothing is { } before ? Nothings.Either(before, nothing.Is) : nothing.Is;
            GoesOnWithout([]);
            Certain("analysis-null-used", span, path, target);
        }
        else if (value is SymUnknown && !IsPowerShell)
        {
            IsSomething(target, path);
        }

        OutcomeAt("analysis-null-used", span, target);
    }

    /// <summary>A field of it was read, so it is something, and so is what it is given to: chosen, after chosen = one;.</summary>
    private void IsSomething(Expr used, Path path)
    {
        if (VariableOf(used) is { } name && AskedOfByAnotherName.Contains(name) && !_volatile.Contains(name) &&
            IsNothing(used, new Literal(used.Span, LiteralKind.Null, null), strictly: false, path) is Atom { Constraint: var isNothing })
            path.Constraints = path.Constraints.Add(isNothing.Negated());
    }

    /// <summary>
    /// A call into code that is not followed can change anything outside the function, and any collection handed to it -
    /// except one the call is known to leave alone, which keeps the length it had.
    /// </summary>
    private void AfterUnknownCall(Call call, IReadOnlyList<SymbolicValue> arguments, Path path)
    {
        ForgetOutside(path);
        Forget(path, Addresses.ChangedByCall(call));
        ForgetWhatItMayChange(call, path);

        for (var position = 0; position < call.Arguments.Count && position < arguments.Count; position++)
            if (call.Arguments[position].Value is Name { Identifier: var passed } && arguments[position] is SymSequence sequence &&
                LeavesArgumentAlone?.Invoke(call, position) != true)
                Changed(path, passed, new SymSequence(sequence.Kind, LengthAfterOtherCode(sequence, path)));

        if (call.Callee is Member { Target: Name { Identifier: var owner } } && path.Store.GetValueOrDefault(owner) is SymSequence changed)
            Changed(path, owner, new SymSequence(changed.Kind, LengthAfterOtherCode(changed, path)));

        if (call.CalleeName is { } name && (OnlyAnswering.Contains(name) || OnlyShowing.Contains(name))) return;

        if (call.Callee is Member { Target: Name { Identifier: var unknown }, MemberName: var does } && !CollectionCalls.OnlyReads(_language, does)) HadByOthers(unknown, path);
        for (var position = 0; position < call.Arguments.Count; position++)
            if (call.Arguments[position].Value is Name { Identifier: var given } && LeavesArgumentAlone?.Invoke(call, position) != true) HadByOthers(given, path);
    }

    /// <summary>Other code has had what a variable of no known type holds, and may have put something in it or taken something out.</summary>
    private void HadByOthers(string variable, Path path)
    {
        if (_volatile.Contains(variable) || path.Store.GetValueOrDefault(variable) is not (null or SymUnknown)) return;

        var sharing = (path.Aliases.GetValueOrDefault(variable) ?? []).Add(variable);
        path.HadByOthers = path.HadByOthers.Union(sharing);

        // A Python list is true only while there is something in it. An object, or a list of JavaScript's, is true whatever it holds.
        if (IsPython) path.Truths = path.Truths.RemoveRange(sharing);
    }

    /// <summary>How many items a collection has once other code has had it: any number, but an array of PowerShell's or PHP's as many as before.</summary>
    private LinearTerm LengthAfterOtherCode(SymSequence given, Path path) =>
        (IsPowerShell || IsPhp) && given.Kind == CollectionKind.Tuple ? given.Length : ApproximateLength(path);

    private SymbolicValue Builtin(string function, Call call, Path path)
    {
        var sources = call.Arguments.Where(a => a.Name is null).Select(a => a.Value).ToList();
        var values = sources.Select(source => Evaluate(source, path)).ToList();
        var first = values.Count > 0 ? values[0] : null;

        switch (function)
        {
            case "len" when first is not null:
                if (first is SymUnknown && VariableOf(sources[0]) is not null) first = AsSequence(sources[0], path);
                return first switch
                {
                    SymSequence sequence => new SymNumber(sequence.Length, true),
                    SymText text => new SymNumber(text.Length, true),
                    _ => new SymNumber(ApproximateLength(path), true),
                };

            case "int" or "float" when first is not null:
                var whole = function == "int";
                return first switch
                {
                    SymNumber { Whole: true } number => number with { Whole = whole },
                    SymNumber number when !whole => number,
                    SymText { TypedAt: { } typed } text => Parsed(text, typed, whole, path),
                    SymText { Known: { } text } when whole && long.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) =>
                        new SymNumber(parsed, true),
                    _ => Approximate(whole),
                };

            case "str" or "repr" or "format" or "ascii" or "hex" or "bin" or "oct":
                return new SymText(ApproximateLength(path));

            case "chr":
                return new SymText(1);

            case "input":
                return Typed(call.Span.Line, path);

            case "print":
                path.Printed = path.Printed.Add(new SymSequence(CollectionKind.Tuple, values.Count, values));
                return SymNull.Value;

            case "range" when values.Count is >= 1 and <= 3:
                var bounds = sources.Select((source, i) => AsNumber(source, values[i], path, true)).ToList();
                var (start, stop) = bounds.Count == 1 ? (LinearTerm.Of(0), bounds[0].Term) : (bounds[0].Term, bounds[1].Term);
                var step = bounds.Count == 3 ? bounds[2].Term : LinearTerm.Of(1);
                return step.IsConstant && !step.Constant.IsZero ? new SymRange(start, stop, step.Constant) : new SymOther("range");

            case "abs" when first is SymNumber magnitude:
                return Choose(call, Condition.Of(Constraint.AtLeast(magnitude.Term, 0)), path) ? magnitude : magnitude with { Term = -magnitude.Term };

            case "min" or "max" when values is [SymNumber a, SymNumber b]:
                var firstIsSmaller = Choose(call, Condition.Of(Constraint.AtMost(a.Term, b.Term)), path);
                return (function == "min") == firstIsSmaller ? a : b;

            case "bool":
                return new SymTruth(first is null ? Condition.False : TruthOf(first));

            case "list" or "tuple" or "sorted" or "reversed" or "enumerate":
                var kind = function == "tuple" ? CollectionKind.Tuple : CollectionKind.List;
                if (first is null) return new SymSequence(kind, 0, []);
                if (first is SymUnknown && VariableOf(sources[0]) is not null) first = AsSequence(sources[0], path);
                return first switch
                {
                    SymSequence sequence => new SymSequence(kind, sequence.Length, function is "list" or "tuple" ? sequence.Items : null),
                    SymText text => new SymSequence(kind, text.Length),
                    _ => new SymSequence(kind, ApproximateLength(path)),
                };

            case "set" or "frozenset" or "dict":
                var collection = function == "dict" ? CollectionKind.Dictionary : CollectionKind.Set;
                return first is null ? new SymSequence(collection, 0, []) : new SymSequence(collection, ApproximateLength(path));

            case "isinstance" or "callable" or "hasattr" when first is SymNull && Failures.RulesOutNothing(function, call.Arguments):
                return new SymTruth(Condition.False);

            case "isinstance" or "callable" or "hasattr" or "any" or "all":
                return new SymTruth(Condition.Either);

            case "sum" or "round" or "pow" or "divmod" or "hash" or "id" or "ord":
                return Approximate(function is "round" or "hash" or "id" or "ord");

            case "open":
                return new SymOther("file");

            default:
                return SymUnknown.Value;
        }
    }

    private SymbolicValue? StaticCall(string type, string method, Call call, Path path)
    {
        var values = call.Arguments.Select(a => Evaluate(a.Value, path)).ToList();

        switch (type, method)
        {
            case ("Math" or "std", "max" or "Max" or "min" or "Min") when values is [SymNumber a, SymNumber b]:
                var firstIsSmaller = Choose(call, Condition.Of(Constraint.AtMost(a.Term, b.Term)), path);
                return (method is "min" or "Min") == firstIsSmaller ? a : b;

            case ("Math", "abs" or "Abs") when values is [SymNumber magnitude]:
                return Choose(call, Condition.Of(Constraint.AtLeast(magnitude.Term, 0)), path) ? magnitude : magnitude with { Term = -magnitude.Term };

            case ("Integer" or "Long" or "Short" or "int" or "long" or "short" or "Int32" or "Int64" or "Convert", "parseInt" or "parseLong" or "parseShort" or "valueOf" or "Parse" or "ToInt32" or "ToInt64"):
                return values is [SymText { TypedAt: { } typed } typedText, ..] ? Parsed(typedText, typed, true, path) : Approximate(true);

            case ("Double" or "Float" or "double" or "float" or "decimal" or "Convert", "parseDouble" or "parseFloat" or "valueOf" or "Parse" or "ToDouble"):
                return values is [SymText { TypedAt: { } typedReal } real, ..] ? Parsed(real, typedReal, false, path) : Approximate(false);

            case ("fmt", "Println" or "Print" or "Printf"):
                path.Printed = path.Printed.Add(new SymSequence(CollectionKind.Tuple, values.Count, values));
                return SymUnknown.Value;

            case ("Console", "WriteLine" or "Write"):
                path.Printed = path.Printed.Add(new SymSequence(CollectionKind.Tuple, values.Count, values));
                return SymUnknown.Value;

            case ("Console", "ReadLine"):
                return Typed(call.Span.Line, path);

            case ("string" or "String", "IsNullOrEmpty" or "IsNullOrWhiteSpace") when values.Count == 1:
                return new SymTruth(values[0] switch
                {
                    SymNull => Condition.True,
                    SymText text when method == "IsNullOrEmpty" => Condition.Of(Constraint.Same(text.Length, 0)),
                    _ => Condition.Either,
                });

            case ("string" or "String", "Join" or "Format" or "Concat" or "join" or "format" or "valueOf"):
                return new SymText(ApproximateLength(path));

            default:
                return null;
        }
    }

    /// <summary>What each read of what is typed was read as, the symbol kept for it with the line and which read of it it is.</summary>
    private enum TypedAs { Text, Number, TextAsANumber }

    private readonly Dictionary<(TypedAs As, int Line, int Occurrence, bool Whole), LinearTerm> _typedSymbols = [];

    /// <summary>
    /// The symbol for one read of what is typed: the same for the same read - what it is read as, its line, and which read
    /// of the line on the path it is - so an instruction run again after a choice, which reads again what it read before,
    /// reads the value the choice was made on. A path counts the reads of each line, so no two reads on one path share a
    /// symbol, and each path holds a symbol it shares with another to its own conditions alone.
    /// </summary>
    private LinearTerm TypedSymbol(TypedAs typedAs, string describes, SymbolOrigin origin, bool whole, int line, int occurrence)
    {
        var read = (typedAs, line, occurrence, whole);
        if (!_typedSymbols.TryGetValue(read, out var symbol))
        {
            symbol = _symbols.New(describes, origin, whole, typedAt: line, occurrence: occurrence);
            _typedSymbols[read] = symbol;
        }

        return symbol;
    }

    private SymText Typed(int line, Path path)
    {
        var characters = TypedSymbol(TypedAs.Text, $"the text typed at line {line}", SymbolOrigin.TextLength, true, line, Read(SymbolOrigin.TextLength, line, path));
        path.Constraints = path.Constraints.Add(Constraint.AtLeast(characters, 0));
        return new SymText(characters, null, line);
    }

    /// <summary>Which read of a line this is on the path, counting from 0.</summary>
    private static int Read(SymbolOrigin origin, int line, Path path)
    {
        var occurrence = path.Reads.GetValueOrDefault((origin, line));
        path.Reads = path.Reads.SetItem((origin, line), occurrence + 1);
        return occurrence;
    }

    /// <summary>A typed text read as a number: one symbol per text, whichever way and however often it is read.</summary>
    private SymNumber Parsed(SymText text, int line, bool whole, Path path)
    {
        var read = (text.TrimmedFrom ?? text.Length).Symbols.ToList() is [var only] ? only : -1;
        if (read >= 0 && path.Parsed.TryGetValue((read, whole), out var known)) return new SymNumber(known, whole);

        var number = read >= 0
            ? TypedSymbol(TypedAs.TextAsANumber, $"the number typed at line {line}", SymbolOrigin.Input, whole, line, _symbols[read].Occurrence)
            : _symbols.New($"the number typed at line {line}", SymbolOrigin.Input, whole, typedAt: line);
        if (read >= 0) path.Parsed = path.Parsed.SetItem((read, whole), number);
        return new SymNumber(number, whole);
    }

    /// <summary>A typed text without the spaces around it: no longer than it was, and the same number.</summary>
    private SymText Trimmed(SymText typed, Path path)
    {
        var left = _symbols.New("an approximation", SymbolOrigin.Approximation);
        Constraint[] atMostWhatWasTyped = [Constraint.AtLeast(left, 0), Constraint.AtMost(left, typed.Length)];
        _ofTrimmedTexts.UnionWith(atMostWhatWasTyped);
        path.Constraints = path.Constraints.AddRange(atMostWhatWasTyped);
        return new SymText(left, null, typed.TypedAt) { TrimmedFrom = typed.TrimmedFrom ?? typed.Length };
    }

    /// <summary>
    /// What is known of each trimmed text's length. However long the typed one is, spaces can make either of these so: they decide nothing
    /// about a path, and only a test of the length itself does.
    /// </summary>
    private readonly HashSet<Constraint> _ofTrimmedTexts = new(ReferenceEqualityComparer.Instance);

    /// <summary>random.nextInt(6) is one of 0 to 5, and random.nextInt(1, 7) one of 1 to 6: which one is not known until it runs.</summary>
    private SymbolicValue? PickedAtRandom(string method, IReadOnlyList<SymbolicValue> given, Call call, Path path)
    {
        if (method is not ("nextInt" or "nextLong") || given.Any(value => value is not SymNumber { Whole: true }) || given.Count is not (1 or 2)) return null;

        var (least, past) = given is [SymNumber only] ? (LinearTerm.Of(0), only.Term) : (((SymNumber)given[0]).Term, ((SymNumber)given[1]).Term);
        var picked = _symbols.NewAtRandom($"what `{Quote(call)}` returns");
        if (!Constrain(path, [Constraint.AtLeast(picked, least), Constraint.Below(picked, past)])) throw new PathEnded();
        return new SymNumber(picked, true);
    }

    /// <summary>What a Scanner or reader method returns: what someone types.</summary>
    private SymbolicValue? InputValue(string method, Call call, Path path) => method switch
    {
        "nextInt" or "nextLong" or "nextShort" or "nextByte" =>
            new SymNumber(TypedSymbol(TypedAs.Number, $"the number typed at line {call.Span.Line}", SymbolOrigin.Input, true, call.Span.Line,
                Read(SymbolOrigin.Input, call.Span.Line, path)), true),
        "nextDouble" or "nextFloat" =>
            new SymNumber(TypedSymbol(TypedAs.Number, $"the number typed at line {call.Span.Line}", SymbolOrigin.Input, false, call.Span.Line,
                Read(SymbolOrigin.Input, call.Span.Line, path)), false),
        "nextLine" or "next" or "readLine" => Typed(call.Span.Line, path),
        _ => null,
    };

    private SymbolicValue? MethodValue(Member member, SymbolicValue receiver, IReadOnlyList<SymbolicValue> arguments, Call call, Path path)
    {
        var method = member.MemberName;
        var owner = VariableOf(member.Target);

        void Update(SymbolicValue changed)
        {
            if (owner is not null) Changed(path, owner, changed);
        }

        switch (receiver)
        {
            case SymSequence sequence:
                var length = sequence.Length;

                if (Growing.Contains(method))
                {
                    if (sequence.Kind is CollectionKind.Set or CollectionKind.Dictionary)
                    {
                        var grown = ApproximateLength(path);
                        path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(grown, length), Constraint.AtMost(grown, length + LinearTerm.Of(1))]);
                        Update(sequence with { Length = grown, Items = null });
                    }
                    else
                    {
                        var items = sequence.Items is { } known && method is "append" or "Add" or "add" or "push" or "Push" or "offer" or "Enqueue" or "addLast" or "AddLast" && arguments.Count == 1
                            ? (IReadOnlyList<SymbolicValue>)[.. known, arguments[0]]
                            : null;
                        Update(sequence with { Length = length + LinearTerm.Of(1), Items = items });
                    }

                    return IsPython ? SymNull.Value : new SymTruth(Condition.Either);
                }

                if (Taking.Contains(method) && arguments.Count == 0)
                {
                    Check("analysis-empty-collection", call.Span, path, member.Target, [[Constraint.Same(length, 0)]], [Constraint.AtLeast(length, 1)], member.Target);
                    if (!Constrain(path, [Constraint.AtLeast(length, 1)])) throw new PathEnded();

                    if (!TakingWithoutRemoving.Contains(method)) Update(sequence with { Length = length - LinearTerm.Of(1), Items = null });
                    return SymUnknown.Value;
                }

                switch (method)
                {
                    case "clear" or "Clear":
                        Update(sequence with { Length = 0, Items = [] });
                        return IsPython ? SymNull.Value : SymUnknown.Value;
                    case "size" or "Count" or "length" or "__len__" when arguments.Count == 0:
                        return new SymNumber(length, true);
                    case "isEmpty" or "IsEmpty" when arguments.Count == 0:
                        return new SymTruth(Condition.Of(Constraint.Same(length, 0)));
                    case "Any" when arguments.Count == 0:
                        return new SymTruth(Condition.Of(Constraint.AtLeast(length, 1)));
                    case "get" when !IsPython && sequence.Kind is CollectionKind.List or CollectionKind.Array && arguments is [SymNumber { Whole: true } index]:
                        CheckIndex(call.Span, length, index.Term, path, call.Arguments[0].Value, member.Target);
                        return ItemsOf(sequence) is { } listed && Position(index.Term, listed.Count) is { } at ? listed[at] : SymUnknown.Value;
                    case "copy" or "Copy" or "ToList" or "ToArray" or "clone":
                        return sequence;
                    case "keys" or "values" or "items":
                        return new SymSequence(CollectionKind.List, length);
                    case "extend" or "AddRange" or "addAll" or "update" when arguments is [SymSequence added]:
                        Update(sequence.Kind is CollectionKind.List or CollectionKind.Tuple or CollectionKind.Array
                            ? sequence with { Length = length + added.Length, Items = null }
                            : sequence with { Length = ApproximateLength(path), Items = null });
                        return IsPython ? SymNull.Value : SymUnknown.Value;
                    case "sort" or "reverse" or "Sort" or "Reverse":
                        Update(sequence with { Items = null });
                        return IsPython ? SymNull.Value : SymUnknown.Value;
                    case "index" or "count" or "indexOf" or "IndexOf" or "lastIndexOf" or "find":
                        return Approximate(true);
                    case "get" when sequence.Kind == CollectionKind.Dictionary && arguments.Count is 1 or 2:
                        return Lookup(call, SymUnknown.Value, arguments.Count == 2 ? arguments[1] : null, path);
                    case "contains" or "Contains" or "ContainsKey" or "containsKey" or "get" or "GetValueOrDefault" or "getOrDefault" or "TryGetValue":
                        return method is "get" or "GetValueOrDefault" or "getOrDefault" ? SymUnknown.Value : new SymTruth(Condition.Either);
                }

                return null;

            case SymText text when _language == SourceLanguage.Cpp:
                // C++ changes a string where it is, so what is not known only to read it leaves it another one.
                if (!CppText.OnlyReads.Contains(method)) Update(new SymText(method == "clear" ? 0 : ApproximateLength(path)));
                return method switch
                {
                    "size" or "length" => new SymNumber(text.Length, true),
                    "empty" => new SymTruth(Condition.Of(Constraint.Same(text.Length, 0))),
                    "starts_with" or "ends_with" or "contains" => new SymTruth(Condition.Either),
                    "substr" => new SymText(ApproximateLength(path)),
                    _ => SymUnknown.Value,
                };

            case SymText text:
                switch (method)
                {
                    case "length" or "Length" or "Count" when arguments.Count == 0:
                        return new SymNumber(text.Length, true);
                    case "upper" or "lower" or "capitalize" or "title" or "swapcase" or "casefold" or "toUpperCase" or "toLowerCase" or "ToUpper" or "ToLower"
                        or "ToUpperInvariant" or "ToLowerInvariant":
                        return new SymText(text.Length);
                    case "isEmpty" or "IsEmpty" when arguments.Count == 0:
                        return new SymTruth(Condition.Of(Constraint.Same(text.Length, 0)));
                    case "trim" or "strip" or "Trim" when arguments.Count == 0 && text.TypedAt is not null:
                        return Trimmed(text, path);
                    case "charAt" when arguments is [SymNumber { Whole: true } index]:
                        CheckIndex(call.Span, text.Length, index.Term, path, call.Arguments[0].Value, member.Target);
                        return new SymNumber(ApproximateLength(path), true);
                    case "toCharArray" or "ToCharArray":
                        return new SymSequence(CollectionKind.List, text.Length);
                    case "split" or "Split" or "splitlines" or "rsplit":
                        return new SymSequence(CollectionKind.List, ApproximateLength(path));
                    case "find" or "rfind" or "index" or "rindex" or "count" or "indexOf" or "lastIndexOf" or "IndexOf" or "LastIndexOf" or "compareTo" or "CompareTo":
                        return Approximate(true);
                    case "encode" or "getBytes":
                        return new SymOther("bytes");
                }

                return method.StartsWith("is", StringComparison.Ordinal) || method.StartsWith("Is", StringComparison.Ordinal) ||
                       method is "equals" or "Equals" or "equalsIgnoreCase" or "startswith" or "endswith" or "startsWith" or "endsWith" or "StartsWith"
                           or "EndsWith" or "contains" or "Contains" or "matches"
                    ? new SymTruth(Condition.Either)
                    : new SymText(ApproximateLength(path));

            default:
                return null;
        }
    }

    private SymbolicValue MemberValue(Member member, Path path)
    {
        var target = Evaluate(member.Target, path);

        if (!(member.MemberName.StartsWith("__", StringComparison.Ordinal) && member.MemberName.EndsWith("__", StringComparison.Ordinal)))
            Dereferenced(member.Span, path, member.Target, target);

        return (member.MemberName, target) switch
        {
            ("length" or "Length" or "Count", SymSequence sequence) => new SymNumber(sequence.Length, true),
            ("Length", SymText text) when !IsPython => new SymNumber(text.Length, true),
            ("Keys" or "Values", SymSequence sequence) => new SymSequence(CollectionKind.List, sequence.Length),
            _ => SymUnknown.Value,
        };
    }

    private SymbolicValue ElementValue(ElementAccess element, Path path)
    {
        var target = Evaluate(element.Target, path);
        Dereferenced(element.Span, path, element.Target, target);

        var key = Evaluate(element.Key, path);

        switch (target)
        {
            case SymSequence { Kind: CollectionKind.List or CollectionKind.Tuple or CollectionKind.Array } sequence:
                if (key is SymUnknown && VariableOf(element.Key) is not null) key = AsNumber(element.Key, key, path, true);
                if (key is not SymNumber { Whole: true } index) return SymUnknown.Value;

                CheckIndex(element.Span, sequence.Length, index.Term, path, element.Key, element.Target);

                return ItemsOf(sequence) is { } items && Position(index.Term, items.Count, IsPython) is { } at ? items[at] : SymUnknown.Value;

            case SymText text:
                if (key is SymNumber { Whole: true } position)
                    CheckIndex(element.Span, CppText.EndsInAZero(_language) ? text.Length + LinearTerm.Of(1) : text.Length, position.Term, path, element.Key, element.Target);
                return IsPython ? new SymText(1) : new SymNumber(ApproximateLength(path), true);

            default:
                return SymUnknown.Value;
        }
    }

    /// <summary>What a list's places hold, when that is known: a reference that names one of them may have been given another value.</summary>
    private IReadOnlyList<SymbolicValue>? ItemsOf(SymSequence sequence) => _references.Places.Count > 0 ? null : sequence.Items;

    /// <summary>A constant index that lands inside a list of known items; Python counts negative ones from the end.</summary>
    private static int? Position(LinearTerm index, int count, bool fromEnd = false)
    {
        if (!index.IsConstant || !index.Constant.IsInteger || BigInteger.Abs(index.Constant.Numerator) > count) return null;

        var at = (int)index.Constant.Numerator;
        if (at < 0 && fromEnd) at += count;
        return at >= 0 && at < count ? at : null;
    }

    private void CheckIndex(SourceSpan span, LinearTerm length, LinearTerm index, Path path, Expr culprit, Expr collection)
    {
        if (!Failures.ReadingPastTheEndFails(_language)) return;

        var lowest = IsPython ? -length : LinearTerm.Of(0);

        Check("analysis-index-out-of-range", span, path, culprit,
            [[Constraint.AtLeast(index, length)], [Constraint.Below(index, lowest)]],
            [Constraint.AtLeast(index, lowest), Constraint.Below(index, length)], collection);

        if (!Constrain(path, [Constraint.AtLeast(index, lowest), Constraint.Below(index, length)])) throw new PathEnded();
    }

    private SymbolicValue SliceValue(Slice slice, Path path)
    {
        var target = Evaluate(slice.Target, path);
        foreach (var bound in new[] { slice.Lower, slice.Upper, slice.Step }.OfType<Expr>()) Evaluate(bound, path);

        var length = ApproximateLength(path);
        return target switch
        {
            SymSequence sequence => Within(new SymSequence(sequence.Kind, length), length, sequence.Length, path),
            SymText text => Within(new SymText(length), length, text.Length, path),
            _ => SymUnknown.Value,
        };
    }

    private static SymbolicValue Within(SymbolicValue value, LinearTerm length, LinearTerm most, Path path)
    {
        path.Constraints = path.Constraints.Add(Constraint.AtMost(length, most));
        return value;
    }

    private SymbolicValue NewValue(NewObject created, Path path)
    {
        var arguments = created.Arguments.Select(a => Evaluate(a.Value, path)).ToList();
        var name = created.Type.Name;

        if (name == "array")
            return arguments is [SymNumber { Whole: true } size] ? new SymSequence(CollectionKind.Array, size.Term) : new SymSequence(CollectionKind.Array, ApproximateLength(path));

        var kind = OwnTypes.Contains(name) ? null : name switch
        {
            "ArrayList" or "LinkedList" or "List" or "Vector" or "Stack" or "ArrayDeque" or "Queue" or "Collection" or "ObservableCollection" => CollectionKind.List,
            "HashMap" or "TreeMap" or "LinkedHashMap" or "Dictionary" or "SortedDictionary" or "Hashtable" or "ConcurrentDictionary" => CollectionKind.Dictionary,
            "HashSet" or "TreeSet" or "SortedSet" or "LinkedHashSet" => CollectionKind.Set,
            _ => (CollectionKind?)null,
        };

        if (kind is { } collection)
        {
            var copied = arguments.FirstOrDefault(a => a is not SymNumber);
            return copied switch
            {
                null => new SymSequence(collection, 0, []),
                SymSequence source when collection == CollectionKind.List && source.Kind != CollectionKind.Dictionary => new SymSequence(collection, source.Length),
                _ => new SymSequence(collection, ApproximateLength(path)),
            };
        }

        return name is "String" or "string" ? new SymText(ApproximateLength(path)) : new SymOther(name);
    }

    private SymbolicValue CastValue(Cast cast, Path path)
    {
        var value = Evaluate(cast.Value, path);

        return (cast.Type.Name, value) switch
        {
            (_, SymNumber { Whole: true }) when Limits(cast.Type.Name) is not null => MadeToFit(cast, cast.Value, value, cast.Type.Name, path),
            ("int" or "long" or "short" or "byte" or "char", SymNumber) => Approximate(true),
            ("double" or "float" or "decimal", SymNumber { Term.IsConstant: true } number) when !KeepsProofs =>
                number with { Whole = false, Term = LinearTerm.Of(Fractional.KeptIn(cast.Type, number.Term.Constant)) },
            ("double" or "float" or "decimal", SymNumber number) => number with { Whole = false },

            // Rust's usize and u8 take a fraction without what is after the point, and a true as 1.
            ("sbyte" or "ushort" or "uint" or "ulong", not SymNumber { Whole: true }) when IsRust => Approximate(true),
            ("int" or "long" or "short" or "byte", SymTruth) when IsRust => Approximate(true),
            _ => value,
        };
    }

    private SymbolicValue CollectionValue(CollectionLiteral collection, Path path)
    {
        var items = collection.Items.Select(item => Evaluate(item, path)).ToList();
        foreach (var key in collection.Keys ?? []) Evaluate(key, path);

        var kind = collection.Kind == CollectionKind.Array ? CollectionKind.List : collection.Kind;
        if (kind is CollectionKind.Set or CollectionKind.Dictionary && items.Count > 1)
        {
            var distinct = ApproximateLength(path);
            path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(distinct, 1), Constraint.AtMost(distinct, items.Count)]);
            return new SymSequence(kind, distinct);
        }

        return new SymSequence(kind, items.Count, items);
    }

    private SymbolicValue AssignValueOf(AssignValue assigned, Path path)
    {
        var before = assigned.ValueBeforeAssigning ? Evaluate(assigned.Target, path) : null;
        var value = Evaluate(assigned.Value, path);
        Assign(assigned.Target, value, path, assigned.Value);
        return before ?? value;
    }

    private SymbolicValue ItemValue(NextItem next, Path path)
    {
        var name = next.Items is Name { Identifier: var held } ? held : null;
        var items = Evaluate(next.Items, path);
        var index = name is null ? 0 : path.Taken.GetValueOrDefault(name) - 1;

        return items switch
        {
            SymSequence walked when ItemsOf(walked) is { } known && index >= 0 && index < known.Count => known[index],
            SymText => IsPython ? new SymText(1) : new SymNumber(ApproximateLength(path), true),
            SymRange range => new SymNumber(range.Start + LinearTerm.Of(range.Step * Math.Max(index, 0)), true),
            _ => SymUnknown.Value,
        };
    }

    private SymbolicValue OpaqueValue(Opaque opaque, Path path)
    {
        switch (opaque.What)
        {
            case "typed whole number" or "typed number":
                var whole = opaque.What == "typed whole number";
                return new SymNumber(TypedSymbol(TypedAs.Number, $"the number typed at line {opaque.Span.Line}", SymbolOrigin.Input, whole, opaque.Span.Line,
                    Read(SymbolOrigin.Input, opaque.Span.Line, path)), whole);

            case "typed text":
                return Typed(opaque.Span.Line, path);

            case "is pattern" when opaque.Parts is [var subject]:
                return new SymTruth(Evaluate(subject, path) is SymNull ? Condition.False : Condition.Either);

            case "not null" when opaque.Parts is [var inner]:
                return Evaluate(inner, path);

            case "nullable value" or GoForms.InAnInterface:
                foreach (var part in opaque.Parts) Evaluate(part, path);
                return new SymOther(opaque.What);

            case IrText.ObjectsNames when opaque.Parts is [var walked] && Evaluate(walked, path) is SymNull:
                return new SymSequence(CollectionKind.List, 0, []);

            // Where something is, is somewhere: &all[i] is never NULL, and Go's &node is never nil.
            case "address of":
                foreach (var part in opaque.Parts) Evaluate(part, path);
                return new SymOther(opaque.What);

            case "await" or "yield":
                foreach (var part in opaque.Parts) Evaluate(part, path);
                ForgetOutside(path);
                return SymUnknown.Value;

            case "formatted text":
                foreach (var part in opaque.Parts) Evaluate(part, path);
                return new SymText(ApproximateLength(path));

            case "void":
                foreach (var part in opaque.Parts) Evaluate(part, path);
                return SymNull.Of(NothingKind.Undefined);

            case "lambda" or "lambda expression" or "function" or "class" or "generator" or "anonymous class" or "AssertionError":
                return new SymOther(opaque.What);

            case var what when what.StartsWith("module ", StringComparison.Ordinal) || what.StartsWith("caught ", StringComparison.Ordinal):
                return new SymOther(what);

            default:
                foreach (var part in opaque.Parts) Evaluate(part, path);
                return SymUnknown.Value;
        }
    }

    private void Assign(Expr target, SymbolicValue value, Path path, Expr? source)
    {
        if (IsPowerShell && PowerShellAssign(target, path) || IsPhp && PhpAssign(target, value, path) || IsBash && BashAssign(target, value, path)) return;

        switch (target)
        {
            case Name name:
                if (KeepsAnswers && value is SymTruth { Condition: Undecided }) value = OneAnswer(name.Identifier, source, path);
                if (!IsPython && !IsPhp && !IsBash && value is SymUnknown && _declared.TryGetValue(name.Identifier, out var type))
                    value = FromType(type, source is null or NextItem ? Named(name.Identifier) : Subject(source), SymbolOrigin.Outside, path);

                // A whole number kept in a double is a fraction from then on, and dividing by a fraction that is 0 does not fail.
                if (!IsPython && !IsPhp && value is SymNumber { Whole: true } whole && _declared.TryGetValue(name.Identifier, out var holding) && holding.IsFloatingPoint)
                    value = whole with { Whole = false };

                if (!KeepsProofs && value is SymNumber { Whole: false, Term.IsConstant: true } fraction)
                    value = fraction with { Term = LinearTerm.Of(Fractional.KeptIn(_declared.GetValueOrDefault(name.Identifier), fraction.Term.Constant)) };

                if (_declared.TryGetValue(name.Identifier, out var keeping)) value = MadeToFit(name, source, value, keeping.Name, path);

                // items += more extends a Python list in place, where items = items + more makes a new one - and once
                // lowered the two look alike. For a list other names share, neither is guessed: their lengths are forgotten.
                if (IsPython && source is Binary { Left: Name { Identifier: var extended } } && extended == name.Identifier &&
                    path.Aliases.ContainsKey(name.Identifier) && path.Store.GetValueOrDefault(name.Identifier) is SymSequence { Kind: CollectionKind.List } before)
                {
                    Changed(path, name.Identifier, before with { Length = ApproximateLength(path), Items = null });
                }

                Unalias(path, name.Identifier);
                Set(path, name.Identifier, value);
                ForgetFactsOf(name.Identifier, path);
                if (source is not null)
                {
                    AnswersComeWith(source, name.Identifier, path);
                    IsNowTheSameAs(source, name.Identifier, path);
                }

                path.Reassigned = path.Reassigned.Add(name.Identifier);

                if (_references.Places.Count > 0)
                {
                    Forget(path, Addresses.ChangedByWriteTo(name).ToList());
                    if (_references.Places.TryGetValue(name.Identifier, out var place)) ForgetWrittenOver(place, path);
                }

                // b = a: both names now hold the one collection, so a change made through either is a change to both.
                // C++ copies its vectors and maps, and each changes by itself.
                if (source is Name { Identifier: var of } && of != name.Identifier && value is SymSequence or SymUnknown && !_volatile.Contains(of) &&
                    !(_language == SourceLanguage.Cpp && value is SymSequence))
                    Alias(path, name.Identifier, of);
                break;

            case Member field when FieldName(field) is { } named:
                Unalias(path, named);
                Set(path, named, value);
                break;

            case CollectionLiteral unpacked:
                var items = value is SymSequence { Items: { } known } && known.Count == unpacked.Items.Count &&
                    !unpacked.Items.Any(item => item is Opaque { What: IrWalk.Unpacked }) ? known : null;
                for (var i = 0; i < unpacked.Items.Count; i++) Assign(unpacked.Items[i], items?[i] ?? SymUnknown.Value, path, null);
                break;

            case Opaque { What: IrWalk.Unpacked, Parts: [var rest] }:
                Assign(rest, new SymSequence(CollectionKind.List, ApproximateLength(path)), path, null);
                break;

            case Slice { Target: var cut } part when IsPython && VariableOf(cut) is { } name && Evaluate(cut, path) is SymSequence or SymUnknown:
                Changed(path, name, part is { Lower: null, Upper: null, Step: null } && value is SymSequence putIn
                    ? new SymSequence(CollectionKind.List, putIn.Length, putIn.Items)
                    : new SymSequence(CollectionKind.List, ApproximateLength(path)));
                break;

            case Member { Target: var cut, MemberName: "length" } when _language == SourceLanguage.JavaScript && VariableOf(cut) is { } name && Evaluate(cut, path) is SymSequence held:
                Changed(path, name, held with { Length = value is SymNumber { Whole: true } left ? left.Term : ApproximateLength(path), Items = null });
                break;

            case Member member:
                Receiver(member, path);
                Forget(path, Addresses.ChangedByWriteTo(member));
                ForgetWrittenOver(member, path);
                break;

            case ElementAccess element:
                Forget(path, Addresses.ChangedByWriteTo(element));
                ForgetWrittenOver(element, path);
                var container = Evaluate(element.Target, path);
                Dereferenced(element.Span, path, element.Target, container);
                var key = Evaluate(element.Key, path);

                if (container is SymSequence { Kind: CollectionKind.Dictionary } dictionary && VariableOf(element.Target) is { } owner)
                {
                    var grown = ApproximateLength(path);
                    path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(grown, dictionary.Length), Constraint.AtMost(grown, dictionary.Length + LinearTerm.Of(1))]);
                    Changed(path, owner, dictionary with { Length = grown });
                }
                else if (container is SymSequence { Kind: CollectionKind.List or CollectionKind.Array } list && key is SymNumber { Whole: true } index)
                {
                    CheckIndex(element.Span, list.Length, index.Term, path, element.Key, element.Target);
                    if (VariableOf(element.Target) is { } listed && list.Items is not null) Changed(path, listed, list with { Items = null });
                }

                break;

            default:
                ForgetWrittenOver(target, path);
                break;
        }
    }
}
