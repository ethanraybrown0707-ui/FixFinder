namespace FixFinder.Core.Analysis.Abstract;

/// <summary>The numbers a value could be, from <see cref="Low"/> to <see cref="High"/> inclusive; either end may be infinite.</summary>
public readonly record struct Interval(double Low, double High)
{
    public static Interval Top { get; } = new(double.NegativeInfinity, double.PositiveInfinity);
    public static Interval Empty { get; } = new(double.PositiveInfinity, double.NegativeInfinity);
    public static Interval NonNegative { get; } = new(0, double.PositiveInfinity);

    public static Interval Exactly(double value) => new(value, value);

    /// <summary>
    /// The 0 a type without a sign starts at: an unsigned int is known to be no less than 0, which is not to know that it may be 0,
    /// as the length of a list may. It is 0 to every sum and comparison, and is told apart by its sign, which only a double's 0 has.
    /// Where a range is cut to one whose 0 is known, or two ways through the code meet and one of them knows it, the known 0 is kept.
    /// </summary>
    public const double ZeroOfItsType = -0.0;

    /// <summary>Whether 0 is in the range only because the type of the number starts there.</summary>
    public bool StartsWhereItsTypeDoes => Low == 0 && double.IsNegative(Low) && High != 0;

    /// <remarks>A range that starts at a known 0 is another one than a type's, though the two hold the same numbers.</remarks>
    public bool Equals(Interval other) => Low.Equals(other.Low) && High.Equals(other.High) && StartsWhereItsTypeDoes == other.StartsWhereItsTypeDoes;

    public override int GetHashCode() => HashCode.Combine(Low, High);

    public bool IsEmpty => Low > High;
    public bool IsTop => double.IsNegativeInfinity(Low) && double.IsPositiveInfinity(High);
    public bool IsExact => Low == High;
    public bool HasFiniteEnd => !IsEmpty && (!double.IsInfinity(Low) || !double.IsInfinity(High));

    public bool Contains(double value) => Low <= value && value <= High;

    public Interval Join(Interval other) =>
        IsEmpty ? other : other.IsEmpty ? this : new(IsKnownToReach0 || other.IsKnownToReach0 ? Math.Min(0, Math.Min(Low, other.Low) + 0.0) : Math.Min(Low, other.Low), Math.Max(High, other.High));

    /// <summary>Whether the smallest it can be is 0 for a reason of its own, as a count that starts at 0 is, and not only as its type has no smaller.</summary>
    private bool IsKnownToReach0 => Low == 0 && !StartsWhereItsTypeDoes;

    public Interval Meet(Interval other) => new(Math.Max(Low, other.Low), Math.Min(High, other.High));

    /// <summary>Jumps any end that is still moving to infinity, so a loop's analysis always finishes.</summary>
    public Interval Widen(Interval next) =>
        IsEmpty ? next : next.IsEmpty ? this : new(next.Low < Low ? double.NegativeInfinity : Low, next.High > High ? double.PositiveInfinity : High);

    /// <summary>Takes back an infinite end that a later, sharper pass bounded.</summary>
    public Interval Narrow(Interval next) =>
        new(double.IsNegativeInfinity(Low) ? next.Low : Low, double.IsPositiveInfinity(High) ? next.High : High);

    public Interval Negate() => IsEmpty ? this : new(0 - High, 0 - Low);

    public Interval Add(Interval other) => IsEmpty || other.IsEmpty ? Empty : new(Low + other.Low, High + other.High);

    public Interval Subtract(Interval other) => Add(other.Negate());

    public Interval Multiply(Interval other)
    {
        if (IsEmpty || other.IsEmpty) return Empty;

        var products = new[] { Product(Low, other.Low), Product(Low, other.High), Product(High, other.Low), Product(High, other.High) };
        return new(products.Min(), products.Max());
    }

    private static double Product(double a, double b) => a == 0 ? a : b == 0 ? b : a * b;

    /// <summary>True division; anything goes when the divisor could be zero.</summary>
    public Interval Divide(Interval divisor)
    {
        if (IsEmpty || divisor.IsEmpty) return Empty;
        if (divisor.Contains(0)) return Top;

        var typesOwn = StartsWhereItsTypeDoes;
        var quotients = new[] { Low / divisor.Low, Low / divisor.High, High / divisor.Low, High / divisor.High }
            .Select(q => double.IsNaN(q) || q == 0 && !typesOwn ? 0 : q).ToArray();
        return new(quotients.Min(), quotients.Max());
    }

    public Interval Floor() => IsEmpty ? this : new(Math.Floor(Low), Math.Floor(High));

    public Interval Truncate() => IsEmpty ? this : new(Low is > -1 and < 0 ? 0 : Math.Truncate(Low), Math.Truncate(High));

    /// <summary>The remainder, where the sign follows the divisor (Python) or the dividend (the C family).</summary>
    public Interval Modulo(Interval divisor, bool signFollowsDivisor)
    {
        if (IsEmpty || divisor.IsEmpty) return Empty;
        if (!divisor.HasFiniteEnd || divisor.Contains(0)) return Top;

        var largest = Math.Max(Math.Abs(divisor.Low), Math.Abs(divisor.High));
        if (signFollowsDivisor)
            return divisor.Low > 0 ? new(0, largest - 1) : divisor.High < 0 ? new(-(largest - 1), 0) : new(-(largest - 1), largest - 1);

        return Low >= 0 ? new(0, Math.Min(largest - 1, High)) : High <= 0 ? new(-(largest - 1), 0) : new(-(largest - 1), largest - 1);
    }

    public override string ToString() => IsEmpty ? "empty" : IsExact ? Show(Low) : $"[{Show(Low)}, {Show(High)}]";

    private static string Show(double value) => double.IsPositiveInfinity(value) ? "inf" : double.IsNegativeInfinity(value) ? "-inf" : value == 0 ? "0" : value.ToString("0.###");
}
