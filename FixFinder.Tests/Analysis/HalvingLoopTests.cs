using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// A search that halves onto its middle, in each language: the state a loop is said to come back to for ever is one its own
/// arithmetic comes back to. Whole numbers halve down in Java, C, C#, Go and Rust, and with // or a floor elsewhere; [int]
/// rounds a half to the even number in PowerShell 5.1, where 0 and 1 were seen to stay as they are and 1 and 2 to end; and a
/// decimal's half is between the two, so 0 and 1 are not a state it stays in.
/// </summary>
public class HalvingLoopTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The file, its code, and the values the loop is said to stay on - empty when nothing is said.</summary>
    public static TheoryData<string, string, string> Searches => new()
    {
        { "whole.py", "def find(low, high, wanted):\n    while low < high:\n        middle = (low + high) // 2\n        if middle < wanted:\n            low = middle\n        else:\n            high = middle\n    return low\n", "`low` is 0 and `high` is 1" },
        { "cut.py", "def find(low, high, wanted):\n    while low < high:\n        middle = int((low + high) / 2)\n        if middle < wanted:\n            low = middle\n        else:\n            high = middle\n    return low\n", "`low` is 0 and `high` is 1" },
        { "decimal.py", "def find(low, high, wanted):\n    while low < high:\n        middle = (low + high) / 2\n        if middle < wanted:\n            low = middle\n        else:\n            high = middle\n    return low\n", "" },
        { "past.py", "def find(low, high, wanted):\n    while low < high:\n        middle = int((low + high) / 2)\n        if middle < wanted:\n            low = middle + 1\n        else:\n            high = middle\n    return low\n", "" },
        { "whole.js", "function find(low, high, wanted) {\n  while (low < high) {\n    const middle = Math.floor((low + high) / 2);\n    if (middle < wanted) low = middle; else high = middle;\n  }\n  return low;\n}\nconsole.log(find);\n", "`low` is 0 and `high` is 1" },
        { "shifted.js", "function find(low, high, wanted) {\n  while (low < high) {\n    const middle = (low + high) >> 1;\n    if (middle < wanted) low = middle; else high = middle;\n  }\n  return low;\n}\nconsole.log(find);\n", "`low` is 0 and `high` is 1" },
        { "decimal.js", "function find(low, high, wanted) {\n  while (low < high) {\n    const middle = (low + high) / 2;\n    if (middle < wanted) low = middle; else high = middle;\n  }\n  return low;\n}\nconsole.log(find);\n", "" },
        { "Whole.java", "class Whole {\n    static int find(int low, int high, int wanted) {\n        while (low < high) {\n            int middle = (low + high) / 2;\n            if (middle < wanted) low = middle; else high = middle;\n        }\n        return low;\n    }\n}\n", "`low` is 0 and `high` is 1" },
        { "Decimal.java", "class Decimal {\n    static double find(double low, double high, double wanted) {\n        while (low < high) {\n            double middle = (low + high) / 2;\n            if (middle < wanted) low = middle; else high = middle;\n        }\n        return low;\n    }\n}\n", "" },
        { "Whole.cs", "class Whole\n{\n    static int Find(int low, int high, int wanted)\n    {\n        while (low < high)\n        {\n            int middle = (low + high) / 2;\n            if (middle < wanted) low = middle; else high = middle;\n        }\n        return low;\n    }\n}\n", "`low` is 0 and `high` is 1" },
        { "Decimal.cs", "class Decimal\n{\n    static double Find(double low, double high, double wanted)\n    {\n        while (low < high)\n        {\n            var middle = (low + high) / 2;\n            if (middle < wanted) low = middle; else high = middle;\n        }\n        return low;\n    }\n}\n", "" },
        { "whole.c", "int find(int low, int high, int wanted) {\n    while (low < high) {\n        int middle = (low + high) / 2;\n        if (middle < wanted) low = middle; else high = middle;\n    }\n    return low;\n}\n", "`low` is 0 and `high` is 1" },
        { "decimal.c", "double find(double low, double high, double wanted) {\n    while (low < high) {\n        double middle = (low + high) / 2;\n        if (middle < wanted) low = middle; else high = middle;\n    }\n    return low;\n}\n", "" },
        { "whole.go", "package main\n\nfunc find(low, high, wanted int) int {\n\tfor low < high {\n\t\tmiddle := (low + high) / 2\n\t\tif middle < wanted {\n\t\t\tlow = middle\n\t\t} else {\n\t\t\thigh = middle\n\t\t}\n\t}\n\treturn low\n}\n\nfunc main() { find(0, 1, 1) }\n", "`low` is 0 and `high` is 1" },
        { "decimal.go", "package main\n\nfunc find(low, high, wanted float64) float64 {\n\tfor low < high {\n\t\tmiddle := (low + high) / 2\n\t\tif middle < wanted {\n\t\t\tlow = middle\n\t\t} else {\n\t\t\thigh = middle\n\t\t}\n\t}\n\treturn low\n}\n\nfunc main() { find(0, 1, 1) }\n", "" },
        { "whole.rs", "fn find(mut low: u32, mut high: u32, wanted: u32) -> u32 {\n    while low < high {\n        let middle = (low + high) / 2;\n        if middle < wanted { low = middle; } else { high = middle; }\n    }\n    low\n}\n", "`low` is 0 and `high` is 1" },
        { "decimal.rs", "fn find(mut low: f64, mut high: f64, wanted: f64) -> f64 {\n    while low < high {\n        let middle = (low + high) / 2.0;\n        if middle < wanted { low = middle; } else { high = middle; }\n    }\n    low\n}\n", "" },
        { "rounded.ps1", "function Find-Place($Low, $High, $Wanted) {\n    while ($Low -lt $High) {\n        $Middle = [int](($Low + $High) / 2)\n        if ($Middle -lt $Wanted) { $Low = $Middle } else { $High = $Middle }\n    }\n    $Low\n}\n", "`$Low` is 0 and `$High` is 1" },
        { "floored.ps1", "function Find-Place($Low, $High, $Wanted) {\n    while ($Low -lt $High) {\n        $Middle = [math]::Floor(($Low + $High) / 2)\n        if ($Middle -lt $Wanted) { $Low = $Middle } else { $High = $Middle }\n    }\n    $Low\n}\n", "`$Low` is 0 and `$High` is 1" },
        { "decimal.ps1", "function Find-Place($Low, $High, $Wanted) {\n    while ($Low -lt $High) {\n        $Middle = ($Low + $High) / 2\n        if ($Middle -lt $Wanted) { $Low = $Middle } else { $High = $Middle }\n    }\n    $Low\n}\n", "" },
    };

    /// <summary>
    /// Loops of the kind found on real code, of which some do go round for ever and some only seemed to while what is not known
    /// was taken for anything at all: a step two other variables make, a place that jumps back through a list, a number a call
    /// gave that is never 0, an unsigned number, and a list read under a test that cannot fail here.
    /// </summary>
    public static TheoryData<string, string, string> Steps => new()
    {
        { "duval.cpp", "#include <string>\n\nsize_t least(const std::string& s) {\n    size_t n = s.size();\n    size_t i = 0, ans = 0;\n    while (i < n) {\n        ans = i;\n        size_t j = i + 1, k = i;\n        while (j < n + n) {\n            k++;\n            j++;\n        }\n        while (i <= k) {\n            i += j - k;\n        }\n    }\n    return ans;\n}\n", "" },
        { "jumps.c", "int found(const char *needle, const char *haystack, const int *overlap, int most) {\n    int i = 0;\n    int j = 0;\n    while (i < most) {\n        if (needle[j] == haystack[i]) {\n            i++;\n            j++;\n        }\n        if (i < most && needle[j] != haystack[i]) {\n            if (j != 0) {\n                j = overlap[j - 1];\n            } else {\n                i++;\n            }\n        }\n    }\n    return j;\n}\n", "" },
        { "doubles.go", "package main\n\nfunc odd(number int64) int64 {\n\tif number%2 == 0 {\n\t\treturn 1\n\t}\n\treturn number\n}\n\nfunc doubles(number int64) int64 {\n\td := odd(number)\n\tfor d != number-1 {\n\t\td *= 2\n\t}\n\treturn d\n}\n\nfunc main() { doubles(5) }\n", "" },
        { "bits.go", "package main\n\nfunc bits(v []byte, wanted uint) uint32 {\n\tvar held uint32\n\tvar count uint\n\tnext := 0\n\tfor i := 0; i < 256; i++ {\n\t\tfor count < wanted {\n\t\t\tif next < len(v) {\n\t\t\t\theld |= uint32(v[next]) << count\n\t\t\t\tnext++\n\t\t\t\tcount += 8\n\t\t\t}\n\t\t}\n\t\tcount -= wanted\n\t}\n\treturn held\n}\n\nfunc main() { bits([]byte{1}, 3) }\n", "" },
        { "either.py", "def above(items, limit):\n    place = 0\n    while place < len(items):\n        if items[place] > limit:\n            place += 1\n        elif items[place] <= limit:\n            place += 1\n    return place\n", "" },
        { "nested.py", "def counted(low, high):\n    while low < high:\n        if low > 5 and high > 5:\n            low += 1\n        elif low <= 5:\n            low += 1\n        elif high <= 5:\n            low += 1\n    return low\n", "" },
        { "forgets.py", "def above(items, limit):\n    place = 0\n    while place < len(items):\n        if items[place] > limit:\n            place += 1\n    return place\n", "`items[place] > limit` being false" },
        { "forgets.js", "function above(items, limit) {\n  let place = 0;\n  while (place < items.length) {\n    if (items[place] > limit) place = place + 1;\n  }\n  return place;\n}\nconsole.log(above);\n", "`items[place] > limit` being false" },
        { "inverse.cpp", "#include <cstdint>\n\nstd::int64_t positive(std::int64_t a, std::int64_t m) {\n    while (a < 0) {\n        a += m;\n    }\n    return a;\n}\n", "`a` is -1 and `m` is 0" },
        { "columns.js", "const place = (columns, index) => {\n  while (index + 1 > columns) {\n    index = index - columns\n  }\n  return index + 1\n}\n\nexport { place }\n", "`columns` is 0" },
        { "typed.c", "#include <stdio.h>\n\nint main(void) {\n    int left = 10, step;\n    scanf(\"%d\", &step);\n    while (left > 0) {\n        left = left - step;\n    }\n    printf(\"%d\\n\", left);\n    return 0;\n}\n", "`step` is 0" },
        { "given.c", "#include <stdio.h>\n\nstatic void chosen(int *step) { *step = 2; }\n\nint main(void) {\n    int left = 10, step;\n    chosen(&step);\n    while (left > 0) {\n        left = left - step;\n    }\n    printf(\"%d\\n\", left);\n    return 0;\n}\n", "" },
    };

    [Theory]
    [MemberData(nameof(Steps))]
    [MemberData(nameof(Searches))]
    public async Task TheStateItStaysInIsOneItsArithmeticGives(string file, string code, string staysOn)
    {
        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code);
        if (await ReadAsync(path) is not { } program) return;

        var stuck = AbstractChecks.Run(program, new SourceText()).Where(finding => finding.CheckId == "analysis-loop-can-get-stuck").Select(finding => finding.Message).ToList();
        foreach (var message in stuck) output.WriteLine(message);

        if (staysOn.Length == 0) Assert.Empty(stuck);
        else Assert.Contains(staysOn, Assert.Single(stuck));
    }

    private static async Task<IrProgram?> ReadAsync(string path) => Path.GetExtension(path) switch
    {
        ".py" => PythonFrontend.FindInterpreter() is { } python ? await PythonFrontend.ReadAsync([path], python) : null,
        ".java" => JavaFrontend.FindTools() is { } tools ? await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java) : null,
        ".js" => await JavaScriptFrontend.ReadAsync([path]),
        ".cs" => await CSharpFrontend.ReadAsync([path]),
        ".c" or ".cpp" => await CFrontend.ReadAsync([path]),
        ".go" => GoFrontend.FindGo(path) is { } go ? await GoFrontend.ReadAsync([path], go) : null,
        ".rs" => await RustFrontend.ReadAsync([path]),
        ".ps1" => PowerShellFrontend.FindPowerShell() is { } powerShell ? await PowerShellFrontend.ReadAsync([path], powerShell) : null,
        _ => null,
    };
}
