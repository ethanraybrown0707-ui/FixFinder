using System.Globalization;
using System.Text;
using System.Text.Json;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Analysis.Recognition;

/// <summary>
/// How a sort's work grows with its list, counted rather than guessed at: a Python sort that has given every list of its
/// trials back in order is called again with lists of 8, 16, 32, 64 and 128 items, in reverse order and already in order,
/// each item one that counts every comparison made with it, and how many comparisons each list took is said beside what
/// its trials showed - with the formula of the length every count of an order fits, when one does: n(n-1)/2, (n-1)^2,
/// n-1. The counts are what the run made, for those lengths; they say how the work grew there, not what it must be for
/// every list.
/// </summary>
public static partial class AlgorithmTrial
{
    /// <summary>The lengths a sort's comparisons are counted at, each twice the one before.</summary>
    private static readonly int[] ComparisonCountSizes = [8, 16, 32, 64, 128];

    /// <summary>
    /// The lengths the formula every count fits is worked out for, far past those counted: what the same formula gives
    /// there, if the sort keeps to it - worked out from it, not counted.
    /// </summary>
    private static readonly long[] ForecastSizes = [1_000, 1_000_000];

    /// <summary>The lengths a formula of log2(n) is worked out for: powers of two, as the lengths counted are, so log2 of each is a whole number.</summary>
    private static readonly long[] ForecastSizesOfLogarithms = [1_024, 1_048_576];

    private const string ComparisonsFile = "fixfinder_comparisons.py";

    /// <summary>
    /// The formulas a count of comparisons is set beside, in the order they are tried, each of the list's length n, and
    /// whether it is of log2(n), which is worked out only at powers of two.
    /// </summary>
    private static readonly (string Said, Func<long, long> Of, bool OfLogarithm)[] ComparisonFormulas =
    [
        ("n(n-1)/2", n => n * (n - 1) / 2, false),
        ("(n-1)^2", n => (n - 1) * (n - 1), false),
        ("n^2", n => n * n, false),
        ("n(n+1)/2", n => n * (n + 1) / 2, false),
        ("n-1", n => n - 1, false),
        ("n", n => n, false),
        ("2(n-1)", n => 2 * (n - 1), false),
        ("log2(n)", n => Log2(n), true),
        ("log2(n)+1", n => Log2(n) + 1, true),
        ("2log2(n)", n => 2 * Log2(n), true),
        ("2log2(n)+1", n => 2 * Log2(n) + 1, true),
        ("2(log2(n)+1)", n => 2 * (Log2(n) + 1), true),
    ];

    /// <summary>log2 of a power of two, as a whole number.</summary>
    private static long Log2(long n) => (long)Math.Round(Math.Log2(n));

    /// <summary>Whether a recognition is a search for a value - a linear or a binary search - whose comparisons can be counted.</summary>
    private static bool IsCountedSearch(AlgorithmSeen recognition) => recognition.Algorithm is "a linear search" or "a binary search";

    /// <summary>
    /// The sorts and searches of a Python program its trials found right, each with its comparisons counted beside what
    /// its trials showed; the others as they were. Nothing changes for a program of any other language, one its trials
    /// found wrong, one not tried, or a run that gave no count for every list.
    /// </summary>
    public static async Task<IReadOnlyList<AlgorithmSeen>> CountComparisonsAsync(Outcome tried, IrProgram program, string python, CancellationToken cancellationToken)
    {
        if (program.Language != SourceLanguage.Python) return tried.Seen;

        var wrong = tried.Findings.Select(finding => (finding.File, finding.Line)).ToHashSet();
        var seen = tried.Seen.ToList();
        for (var index = 0; index < seen.Count; index++)
        {
            var recognised = seen[index];
            var isSearch = IsCountedSearch(recognised);
            if (!recognised.IsSort && !isSearch || recognised.Tried is null || wrong.Contains((recognised.File, (int?)recognised.Line)) ||
                Roles(recognised, program) is not { } roles)
                continue;

            var counts = await CountedComparisonsAsync(recognised, roles, isSearch, python, cancellationToken);
            if (counts is not null) seen[index] = recognised with { Tried = $"{recognised.Tried} {(isSearch ? SearchComparisonsSaid(counts) : ComparisonsSaid(counts))}" };
        }

        return seen;
    }

    /// <summary>
    /// How many comparisons the sort made for each list, by order - reverse, then in order - and length, or the search
    /// made looking in lists in order for a value none of them holds; null when a call stopped, did not finish, or gave
    /// no count.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, IReadOnlyList<long>>?> CountedComparisonsAsync(AlgorithmSeen sort, List<(string Name, string? Role)> roles,
        bool isSearch, string python, CancellationToken cancellationToken)
    {
        var orders = isSearch ? new[] { "absent" } : ["reverse", "order"];
        var plan = JsonSerializer.Serialize(new
        {
            roles = roles.Where(role => role.Role is not null).ToDictionary(role => role.Name, role => role.Role),
            sizes = ComparisonCountSizes,
            orders,
        });

        var folder = Path.Combine(Path.GetTempPath(), "FixFinder-trial", Guid.NewGuid().ToString("N")[..12]);
        try
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(Path.Combine(folder, PlanFile), plan, new UTF8Encoding(false), cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder, ComparisonsFile), ComparisonsScript, new UTF8Encoding(false), cancellationToken);

            var ran = await new TargetRunner().RunAsync(new TargetSpec
            {
                ExecutablePath = python,
                Arguments = $"-X utf8 \"{Path.Combine(folder, ComparisonsFile)}\" \"{sort.File}\" {sort.Function} \"{Path.Combine(folder, PlanFile)}\"",
                WorkingDirectory = Path.GetDirectoryName(sort.File)!,
                Timeout = RunTimeout,
                StandardInput = "",
            }, cancellationToken);

            var counts = orders.ToDictionary(order => order, _ => new List<long>(), StringComparer.Ordinal);
            foreach (var line in ran.Lines.Where(line => line.Stream == StreamKind.StdOut && line.Text.StartsWith(Said, StringComparison.Ordinal)))
            {
                using var answer = JsonDocument.Parse(line.Text[Said.Length..]);
                var root = answer.RootElement;
                if (!root.TryGetProperty("comparisons", out var comparisons)) return null;
                counts[root.GetProperty("order").GetString()!].Add(comparisons.GetInt64());
            }

            return counts.Values.All(order => order.Count == ComparisonCountSizes.Length)
                ? counts.ToDictionary(order => order.Key, order => (IReadOnlyList<long>)order.Value, StringComparer.Ordinal)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The counts in words: "Its comparisons counted, with lists in reverse order of 8, 16, 32, 64 and 128 items it
    /// compared items 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and
    /// 499,999,500,000 for 1,000,000 items if it keeps to it - and with lists already in order 7, 15, 31, 63 and 127 times
    /// - n-1 each time, so 999 for 1,000 items and 999,999 for 1,000,000 items if it keeps to it."
    /// </summary>
    private static string ComparisonsSaid(IReadOnlyDictionary<string, IReadOnlyList<long>> counts) =>
        $"Its comparisons counted, with lists in reverse order of {Joined(ComparisonCountSizes.Select(size => size.ToString("N0", CultureInfo.InvariantCulture)))} items it compared items " +
        $"{OrderSaid(counts["reverse"])}, and with lists already in order {OrderSaid(counts["order"])}.";

    /// <summary>
    /// A search's counts in words: "Its comparisons counted, looking in lists in order of 8, 16, 32, 64 and 128 items for a
    /// value none of them holds, it compared items 8, 10, 12, 14 and 16 times - 2(log2(n)+1) each time, so 22 for 1,024
    /// items and 42 for 1,048,576 items if it keeps to it."
    /// </summary>
    private static string SearchComparisonsSaid(IReadOnlyDictionary<string, IReadOnlyList<long>> counts) =>
        $"Its comparisons counted, looking in lists in order of {Joined(ComparisonCountSizes.Select(size => size.ToString("N0", CultureInfo.InvariantCulture)))} items " +
        $"for a value none of them holds, it compared items {OrderSaid(counts["absent"])}.";

    /// <summary>
    /// One order's counts, with the formula every one of them fits; or, when they grew by the same each time the list
    /// doubled, by how much; or else how many times as many the last doubling took.
    /// </summary>
    private static string OrderSaid(IReadOnlyList<long> counts)
    {
        var said = $"{Joined(counts.Select(count => count.ToString("N0", CultureInfo.InvariantCulture)))} times";
        if (counts.All(count => count == 0)) return "no times at all";

        var fitting = ComparisonFormulas.FirstOrDefault(formula => counts.Select((count, at) => (count, at)).All(pair => formula.Of(ComparisonCountSizes[pair.at]) == pair.count));
        if (fitting.Said is not null)
        {
            var forecast = (fitting.OfLogarithm ? ForecastSizesOfLogarithms : ForecastSizes)
                .Select(size => $"{fitting.Of(size).ToString("N0", CultureInfo.InvariantCulture)} for {size.ToString("N0", CultureInfo.InvariantCulture)} items").ToList();
            return $"{said} - {fitting.Said} each time, so {forecast[0]} and {forecast[1]} if it keeps to it";
        }

        var growth = counts.Zip(counts.Skip(1), (before, after) => after - before).Distinct().ToList();
        if (growth is [> 0 and var step]) return $"{said} - {step.ToString("N0", CultureInfo.InvariantCulture)} more each time the list doubled";

        return counts[^2] == 0 ? said : $"{said} - about {((double)counts[^1] / counts[^2]).ToString("0.0", CultureInfo.InvariantCulture)} times as many each time the list doubled";
    }

    private static string Joined(IEnumerable<string> parts)
    {
        var all = parts.ToList();
        return all.Count == 1 ? all[0] : $"{string.Join(", ", all.SkipLast(1))} and {all[^1]}";
    }

    /// <summary>
    /// Calls the sort with each list of the plan - its items each a Counted, which counts every comparison made with it
    /// and compares as its number - and prints how many comparisons each took. A call that stops, or is still going after 2
    /// seconds, ends the count, and nothing more is printed.
    /// </summary>
    private const string ComparisonsScript = PythonTrialHelpers + "\n\n" + """
        import operator

        target, name, plan_file = sys.argv[1], sys.argv[2], sys.argv[3]
        with open(plan_file, encoding="utf-8") as given:
            plan = json.load(given)

        function = definitions(target)[name]

        class Counted:
            __slots__ = ("value",)
            comparisons = 0

            def __init__(self, value):
                self.value = value

            def __repr__(self):
                return repr(self.value)

        def value_of(other):
            return other.value if isinstance(other, Counted) else other

        def counting(compare):
            def method(self, other):
                Counted.comparisons += 1
                return compare(self.value, value_of(other))
            return method

        for dunder, compare in [("__lt__", operator.lt), ("__le__", operator.le), ("__gt__", operator.gt),
                                ("__ge__", operator.ge), ("__eq__", operator.eq), ("__ne__", operator.ne)]:
            setattr(Counted, dunder, counting(compare))

        for order in plan["orders"]:
            for size in plan["sizes"]:
                values = list(range(size, 0, -1)) if order == "reverse" else list(range(1, size + 1))
                items = [Counted(value) for value in values]
                arguments = {parameter: (items if role == "list" else size + 1 if role == "sought" else len(items))
                             for parameter, role in plan["roles"].items()}
                outcome = {"order": order, "size": size}

                def call():
                    try:
                        Counted.comparisons = 0
                        function(**arguments)
                        outcome["comparisons"] = Counted.comparisons
                    except BaseException as error:
                        outcome["error"] = type(error).__name__

                worker = threading.Thread(target=call, daemon=True)
                worker.start()
                worker.join(2)
                if worker.is_alive() or "error" in outcome:
                    say({"order": order, "size": size, "stopped": True})
                    sys.exit(0)
                say(outcome)
        """;
}
