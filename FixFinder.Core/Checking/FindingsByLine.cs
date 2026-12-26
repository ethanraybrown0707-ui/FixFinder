namespace FixFinder.Core.Checking;

/// <summary>
/// The findings kept, in the order they came, found by the lines a twin has to share with one: two findings are the same
/// mistake only when they are of one file and share a line, or the first line of a fix, or one is a crash whose calls went
/// through the other's line. So a finding's twin is looked for among those findings alone - the ones on its line, the ones
/// whose fix starts where its own does, the ones on the lines its crash went through, and the crashes - rather than among
/// every finding kept, which for the tens of thousands a file read in parts can find would be billions of comparisons. Of
/// the twins, the one that came first is given, as going through the findings in order would give it.
/// </summary>
internal sealed class FindingsByLine
{
    /// <summary>The line kept for a finding that names none, as two findings that name no line share it.</summary>
    private const int NoLine = int.MinValue;

    private readonly SortedDictionary<long, Finding> _inOrder = new();
    private readonly Dictionary<Finding, long> _placeOf = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, Dictionary<int, List<Finding>>> _onLine = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<int, List<Finding>>> _fixStartingOn = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Finding>> _crashesIn = new(StringComparer.OrdinalIgnoreCase);
    private long _nextPlace;

    public FindingsByLine(IEnumerable<Finding> kept)
    {
        foreach (var finding in kept) Add(finding);
    }

    /// <summary>The findings kept, in the order they came.</summary>
    public IEnumerable<Finding> InOrder() => _inOrder.Values;

    public void Add(Finding finding)
    {
        var place = _nextPlace++;
        _inOrder[place] = finding;
        _placeOf[finding] = place;
        ListAt(_onLine, finding.File, finding.Line ?? NoLine).Add(finding);
        if (finding.Fix is { } fix) ListAt(_fixStartingOn, finding.File, fix.StartLine).Add(finding);
        if (finding.Error is not null) CrashesIn(finding.File).Add(finding);
    }

    public void Remove(Finding finding)
    {
        if (!_placeOf.Remove(finding, out var place)) return;
        _inOrder.Remove(place);
        RemoveThisOne(ListAt(_onLine, finding.File, finding.Line ?? NoLine), finding);
        if (finding.Fix is { } fix) RemoveThisOne(ListAt(_fixStartingOn, finding.File, fix.StartLine), finding);
        if (finding.Error is not null) RemoveThisOne(CrashesIn(finding.File), finding);
    }

    /// <summary>Takes this very finding out of a list - not another equal to it, which is kept in its own place.</summary>
    private static void RemoveThisOne(List<Finding> findings, Finding finding)
    {
        var index = findings.FindIndex(kept => ReferenceEquals(kept, finding));
        if (index >= 0) findings.RemoveAt(index);
    }

    /// <summary>The first finding kept that <paramref name="isTwin"/> says is the same mistake as <paramref name="arriving"/>, or null.</summary>
    public Finding? FirstTwinOf(Finding arriving, Func<Finding, Finding, bool> isTwin)
    {
        var mightBeTwins = new List<Finding>(ListAt(_onLine, arriving.File, arriving.Line ?? NoLine));
        if (arriving.Fix is { } fix) mightBeTwins.AddRange(ListAt(_fixStartingOn, arriving.File, fix.StartLine));
        if (arriving.Error is { } error)
            foreach (var frame in error.Frames)
                if (frame.Line is { } frameLine) mightBeTwins.AddRange(ListAt(_onLine, arriving.File, frameLine));
        mightBeTwins.AddRange(CrashesIn(arriving.File));

        Finding? firstTwin = null;
        var firstPlace = long.MaxValue;
        foreach (var kept in mightBeTwins)
        {
            var place = _placeOf[kept];
            if (place >= firstPlace || !isTwin(kept, arriving)) continue;
            firstTwin = kept;
            firstPlace = place;
        }

        return firstTwin;
    }

    private List<Finding> CrashesIn(string file)
    {
        if (!_crashesIn.TryGetValue(file, out var crashes)) _crashesIn[file] = crashes = [];
        return crashes;
    }

    private static List<Finding> ListAt(Dictionary<string, Dictionary<int, List<Finding>>> byFile, string file, int line)
    {
        if (!byFile.TryGetValue(file, out var byLine)) byFile[file] = byLine = [];
        if (!byLine.TryGetValue(line, out var atLine)) byLine[line] = atLine = [];
        return atLine;
    }
}
