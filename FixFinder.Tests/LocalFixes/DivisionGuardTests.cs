using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;

namespace FixFinder.Tests.LocalFixes;

/// <summary>
/// The guard the division rules of C, C++, C#, Java, Python and Scala share puts the whole division inside it, as the
/// language works the line out: multiplying and dividing go left to right, so what is multiplied before the division - and a
/// sign, a pointer or a cast written on the dividend - is part of the dividend, while what is added or taken away is not.
/// A divisor the guard could take only part of is left alone.
/// </summary>
public class DivisionGuardTests
{
    [Theory]
    [InlineData("    return total / count;", "    return (count == 0 ? 0 : total / count);")]
    [InlineData("    int percent = total * 100 / count;", "    int percent = (count == 0 ? 0 : total * 100 / count);")]
    [InlineData("    int left = 3 * total % count;", "    int left = (count == 0 ? 0 : 3 * total % count);")]
    [InlineData("    int mean = sum(values, size) * 2 / size;", "    int mean = (size == 0 ? 0 : sum(values, size) * 2 / size);")]
    [InlineData("    int mean = rows[i].total * 2 / count;", "    int mean = (count == 0 ? 0 : rows[i].total * 2 / count);")]
    [InlineData("    return *sum / count;", "    return (count == 0 ? 0 : *sum / count);")]
    [InlineData("    int turned = a * -b / count;", "    int turned = (count == 0 ? 0 : a * -b / count);")]
    [InlineData("    double mean = (double) total / count;", "    double mean = (count == 0 ? 0 : (double) total / count);")]
    [InlineData("    return (double) total / count;", "    return (count == 0 ? 0 : (double) total / count);")]
    [InlineData("    int mean = shop->total * 2 / count;", "    int mean = (count == 0 ? 0 : shop->total * 2 / count);")]
    [InlineData("    int left = total - used / count;", "    int left = total - (count == 0 ? 0 : used / count);")]
    [InlineData("    if (ready && total / count > 1) {", "    if (ready && (count == 0 ? 0 : total / count) > 1) {")]
    [InlineData("    int mean = (total + extra) / count;", "    int mean = (count == 0 ? 0 : (total + extra) / count);")]
    [InlineData("    return(total) / count;", "    return(count == 0 ? 0 : (total) / count);")]
    [InlineData("    int mean = total / static_cast<int>(marks.size());", null)]
    [InlineData("    int mean = total / measure(rows(x));", null)]
    [InlineData("    int mean = total / rows[0].count;", null)]
    [InlineData("    int mean = total / rows[0][1];", null)]
    public void TheWholeDivisionIsGuardedInCLikeLanguages(string line, string? expected) =>
        Assert.Equal(expected, Guards.GuardDivision(line, Syntax.CLike, python: false));

    [Theory]
    [InlineData("    return total / len(marks)", "    return (total / len(marks) if len(marks) else 0)")]
    [InlineData("    percent = total * 100 // count", "    percent = (total * 100 // count if count else 0)")]
    [InlineData("    return 2 ** bits // count", "    return (2 ** bits // count if count else 0)")]
    [InlineData("    left = total - used % count", "    left = total - (used % count if count else 0)")]
    public void TheWholeDivisionIsGuardedInPython(string line, string? expected) =>
        Assert.Equal(expected, Guards.GuardDivision(line, Syntax.Python, python: true));

    [Theory]
    [InlineData("  val mean = total * 2 / n", "  val mean = (if (n == 0) 0 else total * 2 / n)")]
    [InlineData("  val mean = if (ready) total / n else 0", "  val mean = if (ready) (if (n == 0) 0 else total / n) else 0")]
    public void TheWholeDivisionIsGuardedInScala(string line, string? expected) =>
        Assert.Equal(expected, Guards.GuardDivision(line, Syntax.Scala, python: false));
}
