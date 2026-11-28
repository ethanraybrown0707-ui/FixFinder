using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Recognition;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// A Python sort its trials found right, called again with lists of 8 to 128 items in reverse order and in order, every
/// comparison counted: the counts are said beside what its trials showed, with the formula of the length they fit. The
/// counts are those Python itself gave for the same sorts counted at each comparison by hand: 28, 120, 496, 2,016 and
/// 8,128 - n(n-1)/2 - for a bubble, an insertion sort on lists in reverse order and a selection sort; (n-1)^2 for a bubble
/// whose inner loop is never shortened; n-1 for an insertion sort on lists already in order.
/// </summary>
public class ComparisonCountTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private const string Sorts = """
        def bubble(items):
            for i in range(len(items) - 1):
                for j in range(len(items) - 1 - i):
                    if items[j] > items[j + 1]:
                        items[j], items[j + 1] = items[j + 1], items[j]


        def bubble_every_pass_whole(items):
            for i in range(len(items) - 1):
                for j in range(len(items) - 1):
                    if items[j] > items[j + 1]:
                        items[j], items[j + 1] = items[j + 1], items[j]


        def insertion(items):
            for i in range(1, len(items)):
                key = items[i]
                j = i - 1
                while j >= 0 and items[j] > key:
                    items[j + 1] = items[j]
                    j -= 1
                items[j + 1] = key


        def selection(items):
            for i in range(len(items)):
                smallest = i
                for j in range(i + 1, len(items)):
                    if items[j] < items[smallest]:
                        smallest = j
                items[i], items[smallest] = items[smallest], items[i]
        """;

    private async Task<IReadOnlyList<AlgorithmSeen>?> CountedAsync(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;

        var path = Path.Combine(_temp.Path, "sorts.py");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        var program = await PythonFrontend.ReadAsync([path], python);
        var tried = await AlgorithmTrial.TryAsync(AlgorithmRecognition.Of(program), program, python, CancellationToken.None);
        return await AlgorithmTrial.CountComparisonsAsync(tried, program, python, CancellationToken.None);
    }

    private const string Right = "Called with 10 lists of Axiom's own - empty, of one item, in order, in reverse order, with repeats and below zero - it gave each back in order, with the same items.";

    [Fact]
    public async Task EachSortsComparisonsAreCountedAndSetBesideTheFormulaTheyFit()
    {
        if (await CountedAsync(Sorts) is not { } seen) return;
        foreach (var recognition in seen) output.WriteLine($"{recognition.Function}: {recognition.Tried}");

        Assert.Equal([
            $"bubble: {Right} Its comparisons counted, with lists in reverse order of 8, 16, 32, 64 and 128 items it compared items 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and 499,999,500,000 for 1,000,000 items if it keeps to it, and with lists already in order 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and 499,999,500,000 for 1,000,000 items if it keeps to it.",
            $"bubble_every_pass_whole: {Right} Its comparisons counted, with lists in reverse order of 8, 16, 32, 64 and 128 items it compared items 49, 225, 961, 3,969 and 16,129 times - (n-1)^2 each time, so 998,001 for 1,000 items and 999,998,000,001 for 1,000,000 items if it keeps to it, and with lists already in order 49, 225, 961, 3,969 and 16,129 times - (n-1)^2 each time, so 998,001 for 1,000 items and 999,998,000,001 for 1,000,000 items if it keeps to it.",
            $"insertion: {Right} Its comparisons counted, with lists in reverse order of 8, 16, 32, 64 and 128 items it compared items 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and 499,999,500,000 for 1,000,000 items if it keeps to it, and with lists already in order 7, 15, 31, 63 and 127 times - n-1 each time, so 999 for 1,000 items and 999,999 for 1,000,000 items if it keeps to it.",
            $"selection: {Right} Its comparisons counted, with lists in reverse order of 8, 16, 32, 64 and 128 items it compared items 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and 499,999,500,000 for 1,000,000 items if it keeps to it, and with lists already in order 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and 499,999,500,000 for 1,000,000 items if it keeps to it.",
        ], seen.Where(recognition => recognition.IsSort).Select(recognition => $"{recognition.Function}: {recognition.Tried}"));
    }

    /// <summary>A sort its trials found wrong is not counted: what its trials showed is said as it was.</summary>
    [Fact]
    public async Task ASortTheTrialsFoundWrongIsNotCounted()
    {
        const string oneShort = "def bubble(items):\n    for i in range(len(items) - 1):\n        for j in range(len(items) - 2 - i):\n" +
                                "            if items[j] > items[j + 1]:\n                items[j], items[j + 1] = items[j + 1], items[j]\n";
        if (await CountedAsync(oneShort) is not { } seen) return;

        var bubble = Assert.Single(seen, recognition => recognition.IsSort);
        Assert.StartsWith("Called with [2, 1], `bubble` gave back [2, 1]", bubble.Tried, StringComparison.Ordinal);
        Assert.DoesNotContain("comparisons counted", bubble.Tried, StringComparison.Ordinal);
    }
}
