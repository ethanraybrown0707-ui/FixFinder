using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Abstract;

[Flags]
public enum ValueKind
{
    Nothing = 0,
    Integer = 1 << 0,
    Real = 1 << 1,
    Boolean = 1 << 2,
    Text = 1 << 3,
    Null = 1 << 4,
    List = 1 << 5,
    Tuple = 1 << 6,
    Dictionary = 1 << 7,
    Set = 1 << 8,
    Range = 1 << 9,
    Object = 1 << 10,
    Function = 1 << 11,
    Module = 1 << 12,
    File = 1 << 13,

    Numeric = Integer | Real | Boolean,
    Sized = Text | List | Tuple | Dictionary | Set | Range,
    AnythingButNull = Integer | Real | Boolean | Text | List | Tuple | Dictionary | Set | Range | Object | Function | Module | File,
}

/// <summary>
/// What a variable could hold at one point: the kinds of value, the numbers (for numeric kinds, or a range's items),
/// and the length (for text, collections and ranges).
/// </summary>
public sealed record AbstractValue(ValueKind Kinds, Interval Number, Interval Length)
{
    /// <summary>A value nothing is known about - assumed not to be null, so null only ever comes from somewhere visible.</summary>
    public static AbstractValue Unknown { get; } = new(ValueKind.AnythingButNull, Interval.Top, Interval.NonNegative) { NullnessKnown = false };

    /// <summary>
    /// False when null was left out only by assumption, so the program's own check for null must still be allowed to succeed.
    /// </summary>
    public bool NullnessKnown { get; init; } = true;

    /// <summary>
    /// Whether the program had shown there to be something in this collection before code that is not followed was given it: it may hold
    /// nothing now, and nothing says that it does. Of a number, that it is such a collection's size.
    /// </summary>
    public bool SizeForgotten { get; init; }

    /// <summary>
    /// Whether the number is only what arithmetic makes of the value: Bash works out <c>(( n > 5 ))</c> of any text, taking an empty one
    /// for 0, 010 for 8 and a name for what the variable of that name holds, so what the text itself is stays open.
    /// </summary>
    public bool OnlyAsArithmeticReadsIt { get; init; }

    public static AbstractValue Null { get; } = new(ValueKind.Null, Interval.Empty, Interval.Empty);

    /// <summary>
    /// Which nothing the value's null is, when the program says: JavaScript's null or undefined, which === tells apart. It
    /// says nothing of a null left out only by assumption - see <see cref="NullnessKnown"/>.
    /// </summary>
    public NothingKind NothingIs { get; init; }

    /// <summary>Nothing, of the kind given: null, or JavaScript's undefined.</summary>
    public static AbstractValue NullOf(NothingKind kind) => kind == NothingKind.NullOrUndefined ? Null : Null with { NothingIs = kind };

    public static AbstractValue Integer(Interval range) => new(ValueKind.Integer, range, Interval.Empty);

    public static AbstractValue Real(Interval range) => new(ValueKind.Real, range, Interval.Empty);

    public static AbstractValue Boolean { get; } = new(ValueKind.Boolean, new Interval(0, 1), Interval.Empty);

    public static AbstractValue Text(Interval length) => new(ValueKind.Text, Interval.Empty, length);

    public static AbstractValue Sized(ValueKind kind, Interval length) => new(kind, Interval.Empty, length);

    public static AbstractValue Of(ValueKind kind) => new(kind,
        (kind & ValueKind.Numeric) != 0 ? Interval.Top : Interval.Empty,
        (kind & ValueKind.Sized) != 0 ? Interval.NonNegative : Interval.Empty);

    public bool IsImpossible => Kinds == ValueKind.Nothing;

    public bool IsUnknown => Kinds == ValueKind.AnythingButNull;

    public bool IsOnly(ValueKind kinds) => Kinds != ValueKind.Nothing && (Kinds & ~kinds) == 0;

    public bool MayBe(ValueKind kinds) => (Kinds & kinds) != 0;

    public bool IsNumber => IsOnly(ValueKind.Numeric);

    public bool IsNull => Kinds == ValueKind.Null;

    public bool MayBeNull => MayBe(ValueKind.Null);

    /// <summary>Whether a size was lost where two ways meet: one way that had never shown there to be anything says that there may be nothing.</summary>
    private bool ForgottenInBoth(AbstractValue other) => (SizeForgotten || other.SizeForgotten) && WasShownToHoldSomething && other.WasShownToHoldSomething;

    private bool WasShownToHoldSomething => SizeForgotten || (IsNumber ? Number.Low : Length.Low) >= 1;

    public AbstractValue Join(AbstractValue other) =>
        new(Kinds | other.Kinds, Number.Join(other.Number), Length.Join(other.Length))
        {
            NullnessKnown = NullnessKnown && other.NullnessKnown,
            SizeForgotten = ForgottenInBoth(other),
            NothingIs = NothingJoined(other),
            OnlyAsArithmeticReadsIt = OnlyAsArithmeticReadsIt || other.OnlyAsArithmeticReadsIt,
        };

    public AbstractValue Widen(AbstractValue next) =>
        new(Kinds | next.Kinds, Number.Widen(next.Number), Length.Widen(next.Length))
        {
            NullnessKnown = NullnessKnown && next.NullnessKnown,
            SizeForgotten = ForgottenInBoth(next),
            NothingIs = NothingJoined(next),
            OnlyAsArithmeticReadsIt = OnlyAsArithmeticReadsIt || next.OnlyAsArithmeticReadsIt,
        };

    public AbstractValue Narrow(AbstractValue next) =>
        new(Kinds & next.Kinds, Number.Narrow(next.Number), Length.Narrow(next.Length))
        {
            NullnessKnown = NullnessKnown && next.NullnessKnown,
            SizeForgotten = ForgottenInBoth(next),
            NothingIs = (Kinds & next.Kinds & ValueKind.Null) == 0 ? NothingKind.NullOrUndefined
                : NothingIs != NothingKind.NullOrUndefined ? NothingIs : next.NothingIs,
            OnlyAsArithmeticReadsIt = OnlyAsArithmeticReadsIt || next.OnlyAsArithmeticReadsIt,
        };

    /// <summary>The nothing a value is that can be what either of two can be: the one either is, or not known which.</summary>
    private NothingKind NothingJoined(AbstractValue other) =>
        !MayBeNull ? other.NothingIs : !other.MayBeNull ? NothingIs : Nothings.Either(NothingIs, other.NothingIs);

    /// <summary>Which nothing the value certainly is, if it is nothing: not known when null may be there unseen.</summary>
    public NothingKind KnownNothing => MayBeNull && NullnessKnown ? NothingIs : NothingKind.NullOrUndefined;

    public AbstractValue WithoutNull() => this with { Kinds = Kinds & ~ValueKind.Null, NothingIs = NothingKind.NullOrUndefined };

    public AbstractValue OnlyNull() => MayBeNull || !NullnessKnown ? NullOf(KnownNothing) : this with { Kinds = ValueKind.Nothing };

    public AbstractValue Kept(ValueKind kinds) =>
        this with { Kinds = Kinds & kinds, NothingIs = (kinds & ValueKind.Null) != 0 ? NothingIs : NothingKind.NullOrUndefined };

    public AbstractValue WithNumber(Interval range)
    {
        var kept = Number.Meet(range);
        return kept.IsEmpty && IsNumber ? this with { Kinds = ValueKind.Nothing, Number = kept } : this with { Number = kept };
    }

    public AbstractValue WithLength(Interval range)
    {
        var kept = Length.Meet(range);
        return kept.IsEmpty && IsOnly(ValueKind.Sized) ? this with { Kinds = ValueKind.Nothing, Length = kept } : this with { Length = kept };
    }

    public override string ToString()
    {
        if (IsUnknown) return "?";
        var parts = new List<string> { Kinds.ToString() };
        if ((Kinds & ValueKind.Numeric) != 0 && !Number.IsTop) parts.Add(Number.ToString());
        if ((Kinds & ValueKind.Sized) != 0 && Length != Interval.NonNegative) parts.Add("len " + Length);
        return string.Join(" ", parts);
    }
}
