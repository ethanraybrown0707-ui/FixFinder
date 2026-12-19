using System.Globalization;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Recognition;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// A Python sort its trials found right, called again with lists of 8 to 128 items in reverse order, in order and shuffled
/// in a fixed order, every comparison counted: the counts are said beside what its trials showed, with the formula of the
/// length they fit, and then Python's own sorted's on the same lists. The counts are those Python itself gave for the same
/// sorts counted at each comparison by hand: 28, 120, 496, 2,016 and 8,128 - n(n-1)/2 - for a bubble and a selection sort
/// in every order and an insertion sort on lists in reverse order; (n-1)^2 for a bubble whose inner loop is never
/// shortened; n-1 for an insertion sort on lists already in order; 18, 86, 273, 1,017 and 3,754 for it shuffled; and for
/// sorted n-1 in reverse order and in order. sorted's counts on the shuffled lists are each Python's own - Python 3.13.14
/// made 15, 48, 122, 303 and 743, Python 3.12.10 14, 46, 120, 300 and 736 - and are held to what every version's must be.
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
            $"bubble: {Right} Its comparisons counted, with lists in reverse order of 8, 16, 32, 64 and 128 items it compared items 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and 499,999,500,000 for 1,000,000 items if it keeps to it, with lists already in order 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and 499,999,500,000 for 1,000,000 items if it keeps to it, and with the same lengths shuffled in an order of Axiom's own 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and 499,999,500,000 for 1,000,000 items if it keeps to it. Python's own sorted, given the same lists, compared items in reverse order 7, 15, 31, 63 and 127 times - n-1 each time, so 999 for 1,000 items and 999,999 for 1,000,000 items if it keeps to it, in order 7, 15, 31, 63 and 127 times - n-1 each time, so 999 for 1,000 items and 999,999 for 1,000,000 items if it keeps to it, and shuffled ",
            $"bubble_every_pass_whole: {Right} Its comparisons counted, with lists in reverse order of 8, 16, 32, 64 and 128 items it compared items 49, 225, 961, 3,969 and 16,129 times - (n-1)^2 each time, so 998,001 for 1,000 items and 999,998,000,001 for 1,000,000 items if it keeps to it, with lists already in order 49, 225, 961, 3,969 and 16,129 times - (n-1)^2 each time, so 998,001 for 1,000 items and 999,998,000,001 for 1,000,000 items if it keeps to it, and with the same lengths shuffled in an order of Axiom's own 49, 225, 961, 3,969 and 16,129 times - (n-1)^2 each time, so 998,001 for 1,000 items and 999,998,000,001 for 1,000,000 items if it keeps to it. Python's own sorted, given the same lists, compared items in reverse order 7, 15, 31, 63 and 127 times - n-1 each time, so 999 for 1,000 items and 999,999 for 1,000,000 items if it keeps to it, in order 7, 15, 31, 63 and 127 times - n-1 each time, so 999 for 1,000 items and 999,999 for 1,000,000 items if it keeps to it, and shuffled ",
            $"insertion: {Right} Its comparisons counted, with lists in reverse order of 8, 16, 32, 64 and 128 items it compared items 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and 499,999,500,000 for 1,000,000 items if it keeps to it, with lists already in order 7, 15, 31, 63 and 127 times - n-1 each time, so 999 for 1,000 items and 999,999 for 1,000,000 items if it keeps to it, and with the same lengths shuffled in an order of Axiom's own 18, 86, 273, 1,017 and 3,754 times - about 3.7 times as many each time the list doubled. Python's own sorted, given the same lists, compared items in reverse order 7, 15, 31, 63 and 127 times - n-1 each time, so 999 for 1,000 items and 999,999 for 1,000,000 items if it keeps to it, in order 7, 15, 31, 63 and 127 times - n-1 each time, so 999 for 1,000 items and 999,999 for 1,000,000 items if it keeps to it, and shuffled ",
            $"selection: {Right} Its comparisons counted, with lists in reverse order of 8, 16, 32, 64 and 128 items it compared items 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and 499,999,500,000 for 1,000,000 items if it keeps to it, with lists already in order 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and 499,999,500,000 for 1,000,000 items if it keeps to it, and with the same lengths shuffled in an order of Axiom's own 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and 499,999,500,000 for 1,000,000 items if it keeps to it. Python's own sorted, given the same lists, compared items in reverse order 7, 15, 31, 63 and 127 times - n-1 each time, so 999 for 1,000 items and 999,999 for 1,000,000 items if it keeps to it, in order 7, 15, 31, 63 and 127 times - n-1 each time, so 999 for 1,000 items and 999,999 for 1,000,000 items if it keeps to it, and shuffled ",
        ], seen.Where(recognition => recognition.IsSort).Select(recognition => Before(recognition, ", and shuffled ")));

        // sorted's own counts on the shuffled lists are each Python's - 15, 48, 122, 303 and 743 in Python 3.13.14, 14, 46, 120,
        // 300 and 736 in Python 3.12.10 - and every one must be more than n-1, as a shuffled list is not one run, and fewer
        // than the n(n-1)/2 a bubble sort makes.
        int[] sizes = [8, 16, 32, 64, 128];
        foreach (var recognition in seen.Where(recognition => recognition.IsSort))
        {
            var shuffledSaid = recognition.Tried![(recognition.Tried!.LastIndexOf(", and shuffled ", StringComparison.Ordinal) + ", and shuffled ".Length)..];
            var shuffledCounts = shuffledSaid.Split(" times", 2)[0].Replace(" and ", ", ", StringComparison.Ordinal).Split(", ")
                .Select(count => long.Parse(count.Replace(",", "", StringComparison.Ordinal), CultureInfo.InvariantCulture)).ToList();
            Assert.Equal(sizes.Length, shuffledCounts.Count);
            Assert.All(sizes.Zip(shuffledCounts), pair => Assert.InRange(pair.Second, pair.First, pair.First * (pair.First - 1) / 2 - 1));
        }
    }

    /// <summary>What a recognition's trial said, up to and with the words that end the part every Python says alike.</summary>
    private static string Before(AlgorithmSeen recognition, string ending) =>
        $"{recognition.Function}: {recognition.Tried![..(recognition.Tried!.LastIndexOf(ending, StringComparison.Ordinal) + ending.Length)]}";

    /// <summary>
    /// A binary and a linear search, looking in lists in order of 8 to 128 items for a value larger than every item: the
    /// counts Python itself made, counting by hand - 8, 10, 12, 14 and 16 for the binary search, 2(log2(n)+1), worked out
    /// for 1,024 and 1,048,576 items as 22 and 42; and 8, 16, 32, 64 and 128 for the linear one, n.
    /// </summary>
    [Fact]
    public async Task ASearchsComparisonsAreCountedForAValueNoneOfTheListsHolds()
    {
        const string searches = """
            def binary_search(items, target):
                low = 0
                high = len(items) - 1
                while low <= high:
                    mid = (low + high) // 2
                    if items[mid] == target:
                        return mid
                    elif items[mid] < target:
                        low = mid + 1
                    else:
                        high = mid - 1
                return -1


            def linear_search(items, target):
                for index in range(len(items)):
                    if items[index] == target:
                        return index
                return -1
            """;
        if (await CountedAsync(searches) is not { } seen) return;

        var binary = Assert.Single(seen, recognition => recognition.Function == "binary_search");
        var linear = Assert.Single(seen, recognition => recognition.Function == "linear_search");
        Assert.EndsWith(" Its comparisons counted, looking in lists in order of 8, 16, 32, 64 and 128 items for a value none of them holds, it compared " +
                        "items 8, 10, 12, 14 and 16 times - 2(log2(n)+1) each time, so 22 for 1,024 items and 42 for 1,048,576 items if it keeps to it.",
                        binary.Tried, StringComparison.Ordinal);
        Assert.EndsWith(" Its comparisons counted, looking in lists in order of 8, 16, 32, 64 and 128 items for a value none of them holds, it compared " +
                        "items 8, 16, 32, 64 and 128 times - n each time, so 1,000 for 1,000 items and 1,000,000 for 1,000,000 items if it keeps to it.",
                        linear.Tried, StringComparison.Ordinal);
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
