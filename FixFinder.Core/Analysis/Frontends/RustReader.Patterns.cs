using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

internal sealed partial class RustReader
{
    /// <summary>
    /// What a pattern is matched with: a value that can be read more than once, its type, and - for a tuple written out, as in
    /// <c>match (row, column)</c> - each of its places by itself.
    /// </summary>
    private sealed record Subject(Expr Value, RustType? Type, IReadOnlyList<Subject>? Places = null);

    private Subject SubjectOf(RustExpr expression, RustType? expected)
    {
        if (expression is RustTuple { Items.Count: > 0 } tuple)
        {
            var places = InOrder([.. tuple.Items.Select(item => (Func<Worked>)(() => Value(item, null)))]);
            var subjects = places.Select((place, i) => Readable(place, tuple.Items[i].Span)).ToList();
            return new Subject(new CollectionLiteral(tuple.Span, CollectionKind.Tuple, subjects.Select(subject => subject.Value).ToList()), null, subjects);
        }

        // What is matched through a reference that can change it may be changed by the names the pattern gives its parts.
        var changing = expression is RustUnary { Sign: RustSign.BorrowToChange } or RustMethodCall { Method: "as_mut" or "iter_mut" or "get_mut" };
        if (changing) HoldRootOf(expression);

        var worked = Value(expression, expected);
        var subject = Readable(worked with { Type = expected ?? worked.Type }, expression.Span);
        return changing ? subject with { Value = Opaque.Of(expression.Span, "what can be changed", subject.Value) } : subject;
    }

    /// <summary>A value as it can be read more than once: a variable or a field of one as it is, and anything else held in a variable of the reader's own.</summary>
    private Subject Readable(Worked worked, SourceSpan span) =>
        new(worked.Value is Name or Literal or Member { Target: Name } ? worked.Value : Held(worked.Value, span, worked.Type), worked.Type);

    /// <summary>A value kept under a name the reader makes, shown to a person as the program wrote the value.</summary>
    private Expr Held(Expr value, SourceSpan span, RustType? type = null)
    {
        if (value is Name or Literal) return value;

        var name = MadeNames.For("value", _made++);
        _out.Add(new Declare(span, name, IrOf(type), value));
        return Written(span) is { Length: > 0 } written ? IrText.Keeping(new Name(span, name), written) : new Name(span, name);
    }

    /// <summary>The values of several expressions in the order they are written: one whose work comes before another's is worked out before it.</summary>
    private Worked[] InOrder(IReadOnlyList<Func<Worked>> expressions)
    {
        var values = new Worked[expressions.Count];
        for (var i = 0; i < expressions.Count; i++)
        {
            var before = _out.Count;
            values[i] = expressions[i]();
            if (_out.Count == before) continue;

            // What the later one does first - declares, tests, changes - is done after the earlier ones are worked out.
            var later = _out[before..];
            _out.RemoveRange(before, later.Count);
            for (var j = 0; j < i; j++)
                if (values[j].Value is not (Name or Literal)) values[j] = values[j] with { Value = Held(values[j].Value, values[j].Value.Span, values[j].Type) };
            _out.AddRange(later);
        }

        return values;
    }

    private static Expr? Both(Expr? one, Expr? other) => one is null ? other : other is null ? one : new Binary(one.Span, BinaryOperator.And, one, other);

    private static Expr IsNothing(Expr value, SourceSpan span, bool nothing) =>
        new Binary(span, nothing ? BinaryOperator.Equal : BinaryOperator.NotEqual, value, new Literal(span, LiteralKind.Null, null));

    /// <summary>What must hold for a value to fit a pattern, or null where every value does.</summary>
    private Expr? Test(RustPattern pattern, Subject subject)
    {
        var span = pattern.Span;

        switch (pattern)
        {
            case RustBinding { Within: { } within }:
                return Test(within, subject);

            case RustBinding { Name: "None", Within: null } or RustPathPattern { Path: ["None"] or [.., "Option", "None"] }:
                return IsNothing(subject.Value, span, true);

            case RustBinding named:
                if (!declared.IsComparedWith(named.Name)) return null;
                return ConstantOf(named.Name) is not null
                    ? new Binary(span, BinaryOperator.Equal, subject.Value, new Name(span, named.Name))
                    : Opaque.Of(span, "which variant it is", subject.Value);

            case RustReferencePattern reference:
                return Test(reference.Inner, subject);

            case RustValuePattern { Value: var value }:
                return new Binary(span, BinaryOperator.Equal, subject.Value, Value(value, subject.Type).Value);

            case RustRangePattern range:
                var above = range.Low is { } low ? new Binary(span, BinaryOperator.GreaterOrEqual, subject.Value, Value(low, subject.Type).Value) : null;
                var below = range.High is { } high
                    ? new Binary(span, range.HoldsItsEnd ? BinaryOperator.LessOrEqual : BinaryOperator.Less, subject.Value, Value(high, subject.Type).Value)
                    : null;
                return Both(above, below);

            case RustTuplePattern tuple:
                return tuple.Items.Select((item, i) => Test(item, Place(subject, i, tuple.Items.Count, tuple.RestAt, span))).Aggregate((Expr?)null, Both);

            case RustSlicePattern slice when RustDeclared.IsList(subject.Type):
                var length = new Member(span, subject.Value, "Length");
                var asked = new Literal(span, LiteralKind.Integer, (long)slice.Items.Count);
                Expr? enough = slice.RestAt < 0 ? new Binary(span, BinaryOperator.Equal, length, asked)
                    : slice.Items.Count == 0 ? null
                    : new Binary(span, BinaryOperator.GreaterOrEqual, length, asked);
                return slice.Items.Select((item, i) => Test(item, Item(subject, i, slice, span))).Aggregate(enough, Both);

            case RustVariantPattern { Path: ["Some"] or [.., "Option", "Some"], Items: [var held] }:
                return Both(IsNothing(subject.Value, span, false), Test(held, Inside(subject, span)));

            case RustVariantPattern whole when StructOf(whole.Path) is { } known:
                return whole.Items.Select((item, i) => Test(item, FieldOf(subject, known, i.ToString(), span))).Aggregate((Expr?)null, Both);

            case RustFieldsPattern whole when StructOf(whole.Path) is { } known:
                return whole.Fields.Select(field => Test(field.Pattern, FieldOf(subject, known, field.Name, span))).Aggregate((Expr?)null, Both);

            case RustEitherPattern either:
                var options = either.Options.Select(option => Test(option, subject)).ToList();
                return options.Any(option => option is null) ? null : options.OfType<Expr>().Aggregate((one, other) => new Binary(span, BinaryOperator.Or, one, other));

            case RustPathPattern { Path: [.., var constant] } path when path.Path.Count == 1 && ConstantOf(constant) is not null || path.Path is [var owner, _] && RustDeclared.IsWhole(Named(owner)):
                return new Binary(span, BinaryOperator.Equal, subject.Value, Value(new RustPath(span, path.Path), subject.Type).Value);

            case RustAnything:
                return null;

            default:
                return Told(Opaque.Of(span, "whether it fits", subject.Value), span, $"matches!({IrText.AsWritten(subject.Value)}, {Written(span)})");
        }
    }

    /// <summary>
    /// The struct a path names - and not a variant of an enum with the struct's name, as in <c>Message::Work(work)</c>, whether or
    /// not it is known which enum that is: two files can each declare a Message.
    /// </summary>
    private RustStruct? StructOf(IReadOnlyList<string> path)
    {
        if (path.Count == 0 || path is [var alone] && declared.IsAVariantInReach(alone)) return null;
        if (path.Count > 1 ? !declared.IsModule(path[^2]) : IsFromElsewhere(path[0])) return null;
        return declared.Struct(path[^1] == "Self" ? _context.Self ?? "" : path[^1]);
    }

    /// <summary>What an Option known to be Some holds. Where the type it holds is not known it may be an Option too, and nothing is said of it.</summary>
    private Subject Inside(Subject option, SourceSpan span) =>
        HeldBy(option.Type) is { } held ? new Subject(option.Value, held) : new Subject(Opaque.Of(span, RustForms.Something, option.Value), null);

    private Subject Place(Subject tuple, int at, int count, int restAt, SourceSpan span)
    {
        // (first, .., last): the places after the .. are counted from the end.
        if (tuple.Places is { } places) return restAt >= 0 && at >= restAt ? places[places.Count - (count - at)] : at < places.Count ? places[at] : new Subject(Opaque.Of(span, "a place"), null);
        if (restAt >= 0 && at >= restAt || tuple.Type is not { Name: "tuple" } known || at >= known.Arguments.Count) return new Subject(Opaque.Of(span, "a place", tuple.Value), null);
        return new Subject(new ElementAccess(span, tuple.Value, new Literal(span, LiteralKind.Integer, (long)at)), Plain(known.Arguments[at]));
    }

    private Subject Item(Subject list, int at, RustSlicePattern slice, SourceSpan span) =>
        slice.RestAt >= 0 && at >= slice.RestAt
            ? new Subject(Opaque.Of(span, "an item from the end", list.Value), ItemOf(list.Type))
            : new Subject(new ElementAccess(span, list.Value, new Literal(span, LiteralKind.Integer, (long)at)), ItemOf(list.Type));

    private Subject FieldOf(Subject whole, RustStruct known, string field, SourceSpan span) =>
        new(new Member(span, whole.Value, field), known.TypeParameters.Count > 0 ? null : Plain(known.Fields.FirstOrDefault(each => each.Name == field)?.Type));

    /// <summary>Gives the names a pattern has what they stand for, once the value is known to fit it.</summary>
    private void Bind(RustPattern pattern, Subject subject)
    {
        var span = pattern.Span;

        switch (pattern)
        {
            case RustBinding named when named.Within is not null || !declared.IsComparedWith(named.Name):
                _out.Add(new Declare(span, Declare(named.Name, subject.Type, named.Mutable), IrOf(subject.Type), OwnItems(new Worked(NamedAs(named.Name, subject.Value), subject.Type))) { Constant = !named.Mutable });
                if (named.Within is { } within) Bind(within, subject);
                break;

            case RustReferencePattern reference:
                Bind(reference.Inner, subject);
                break;

            case RustTuplePattern tuple:
                for (var i = 0; i < tuple.Items.Count; i++) Bind(tuple.Items[i], Place(subject, i, tuple.Items.Count, tuple.RestAt, tuple.Items[i].Span));
                break;

            case RustSlicePattern slice:
                for (var i = 0; i < slice.Items.Count; i++) Bind(slice.Items[i], Item(subject, i, slice, slice.Items[i].Span));
                if (slice.RestName is { } rest) _out.Add(new Declare(span, Declare(rest, subject.Type is { Name: "array" } ? null : subject.Type, false), IrType.Unknown, Opaque.Of(span, "the rest", subject.Value)));
                break;

            case RustVariantPattern { Path: ["Some"] or [.., "Option", "Some"], Items: [var held] }:
                Bind(held, Inside(subject, span));
                break;

            case RustVariantPattern whole when StructOf(whole.Path) is { } known:
                for (var i = 0; i < whole.Items.Count; i++) Bind(whole.Items[i], FieldOf(subject, known, i.ToString(), whole.Items[i].Span));
                break;

            case RustFieldsPattern whole when StructOf(whole.Path) is { } known:
                foreach (var (name, field) in whole.Fields) Bind(field, FieldOf(subject, known, name, field.Span));
                break;

            default:
                foreach (var binding in RustWalk.Bindings(pattern).DistinctBy(binding => binding.Name).Where(binding => !declared.IsComparedWith(binding.Name)))
                {
                    var type = HeldByVariant(pattern, subject, binding);
                    _out.Add(new Declare(binding.Span, Declare(binding.Name, type, binding.Mutable), IrOf(type), Opaque.Of(binding.Span, "part of what is matched", subject.Value)));
                }

                break;
        }
    }

    /// <summary>A part of an item the reader named itself is shown by the name the pattern gives it: <c>value</c>, of <c>for (value, _) in pairs</c>.</summary>
    private static Expr NamedAs(string name, Expr part) =>
        part is ElementAccess { Target: Name { Identifier: var made } } && MadeNames.IsMade(made) ? IrText.Keeping(part, name) : part;

    /// <summary>The type a variant's own declaration gives the value a name in its pattern stands for.</summary>
    private RustType? HeldByVariant(RustPattern pattern, Subject subject, RustBinding binding)
    {
        var (path, at, name) = pattern switch
        {
            RustVariantPattern { RestAt: -1 } variant => (variant.Path, variant.Items.ToList().IndexOf(binding), null),
            RustFieldsPattern fields => (fields.Path, -1, fields.Fields.FirstOrDefault(field => ReferenceEquals(field.Pattern, binding)).Name),
            _ => ((IReadOnlyList<string>)[], -1, (string?)null),
        };

        if (path is [.., "Ok"] && subject.Type is { Name: "Result", Arguments: [var held, ..] } && at == 0) return Plain(held);
        if (path.Count == 0) return null;

        var owner = path.Count > 1 ? path[^2] == "Self" ? _context.Self : path[^2] : subject.Type?.Name;
        var variantDeclared = EnumOf(owner)?.Variants.FirstOrDefault(each => each.Name == path[^1]);
        if (variantDeclared is null) return null;
        return Plain(name is null ? variantDeclared.Fields.ElementAtOrDefault(at)?.Type : variantDeclared.Fields.FirstOrDefault(field => field.Name == name)?.Type);
    }

    /// <summary>
    /// A match as the tests its arms make, in order. Rust lets no match leave a value out, so a value that fits none of the
    /// arms before it fits the last one.
    /// </summary>
    private void Match(RustMatch match, Destination to)
    {
        if (match.Arms.Count == 0)
        {
            Into(match.Subject, Dropped);
            return;
        }

        var subject = SubjectOf(match.Subject, null);
        var written = Written(match.Subject.Span);

        if (match.Arms.Any(arm => arm.Guard is not null))
        {
            GuardedMatch(match, subject, written, to);
            return;
        }

        Arms(0);

        void Arms(int at)
        {
            var arm = match.Arms[at];
            var test = at == match.Arms.Count - 1 ? null : Test(arm.Pattern, subject);
            var body = Collected(() => InScope(() =>
            {
                Bind(arm.Pattern, subject);
                Into(arm.Body, to);
            }));

            // An arm that takes everything ends the match: what is written after it never runs.
            if (test is null) _out.AddRange(body);
            else _out.Add(new If(arm.Span, Told(test, arm.Pattern.Span, $"matches!({written}, {Written(arm.Pattern.Span)})"), body, Collected(() => Arms(at + 1))) { TestsACase = true });
        }
    }

    /// <summary>With an if on an arm, a value that fits the pattern can still go on to the next arm, so each arm leaves the match by itself.</summary>
    private void GuardedMatch(RustMatch match, Subject subject, string written, Destination to)
    {
        var label = $"match at line {match.Span.Line}#{_made++}";
        var body = Collected(() =>
        {
            for (var at = 0; at < match.Arms.Count; at++)
            {
                var arm = match.Arms[at];
                var isLast = at == match.Arms.Count - 1 && arm.Guard is null;
                var test = isLast ? null : Test(arm.Pattern, subject);
                var inside = Collected(() => InScope(() =>
                {
                    Bind(arm.Pattern, subject);
                    if (arm.Guard is not { } guard)
                    {
                        Into(arm.Body, to);
                        if (!isLast) _out.Add(new Break(arm.Span, label));
                        return;
                    }

                    When(Conditions(guard), () =>
                    {
                        Into(arm.Body, to);
                        _out.Add(new Break(arm.Span, label));
                    });
                }));

                if (test is null) _out.AddRange(inside);
                else _out.Add(new If(arm.Span, Told(test, arm.Pattern.Span, $"matches!({written}, {Written(arm.Pattern.Span)})"), inside, []) { TestsACase = true });
            }
        });

        _out.Add(new Labeled(match.Span, label, body));
    }
}
