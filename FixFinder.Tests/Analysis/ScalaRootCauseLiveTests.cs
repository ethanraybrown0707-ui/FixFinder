using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Scala programs that stop on null, each checked the way the window checks a file: the finding for the line it stopped on
/// says which variable held null, the line that gave it null and why - all of it printed by a copy of the program - and what
/// to do. A method gives back its body's last line with no return, so a copy prints at that line as it does at a return. Each
/// row is what Axiom gave for the program on this computer when these were written, with Scala 3.8.4, and one with Scala
/// 2.13.18. A computer without Scala CLI, or without those versions in Coursier's cache, passes them over.
/// </summary>
public class ScalaRootCauseLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// The file, the program, the line it stopped on, the line the null came from, the finding's title, what it found, why
    /// (split by |), what to do, and where the change starts and the lines it writes.
    /// </summary>
    public static IEnumerable<object[]> Programs =>
    [
        new object[] { "find_member.scala", "object Main {\n  def find(marks: Map[String, String], name: String): String = {\n    var found: String = null\n    for ((key, value) <- marks) {\n      if (key == name) {\n        found = value\n      }\n    }\n    found\n  }\n\n  def main(args: Array[String]): Unit = {\n    val marks = Map(\"Ada\" -> \"a\", \"Grace\" -> \"b\")\n    val mark = find(marks, \"Linus\")\n    println(mark.toUpperCase)\n  }\n}\n", 15, 14, "mark is null on line 15 - it was made null on line 14",
            "The program stopped on line 15: it calls toUpperCase on `mark`, but `mark` is null there. `mark` became null on line 14: `val mark = find(marks, \"Linus\")`. `find` gave back null on line 9: `found`. It was called with marks = Map(Ada -> a, Grace -> b) and name = \"Linus\". `found` was set to null on line 3, `var found: String = null`, and nothing changed it after that in that call. Line 6, `found = value`, never ran in that call: the if on line 5, `if (key == name) {`, was checked twice and was never true.",
            "A copy of the program, printing a line wherever the null could come from, stopped on line 15 with the same NullPointerException.|`mark` was null when line 15 ran.|Line 14 was the last line to set `mark` before line 15, and it set it to null.|`find`, called from line 14, ended on line 9, and what it gave back was null.|Line 3 was the last line of `find` to set `found` in that call, and it set it to null.|Line 6 did not run in that call.",
            "Decide what `find` should give back on line 9, and whether its callers expect null. Or check `mark` is not null before line 15 uses it.", 15, "    if (mark != null) {|      println(mark.toUpperCase)|    }" },
        new object[] { "never_set.scala", "object Main {\n  def main(args: Array[String]): Unit = {\n    val scores = List(40, 55, 61)\n    var best: String = null\n    for (score <- scores) {\n      if (score > 90) {\n        best = \"top\"\n      }\n    }\n    println(best.length)\n  }\n}\n", 10, 4, "best is null on line 10 - it was made null on line 4",
            "The program stopped on line 10: it calls length on `best`, but `best` is null there. `best` was set to null on line 4, `var best: String = null`, and nothing changed it after that. Line 7, `best = \"top\"`, never ran: the if on line 6, `if (score > 90) {`, was checked 3 times and was never true.",
            "A copy of the program, printing a line wherever the null could come from, stopped on line 10 with the same NullPointerException.|`best` was null when line 10 ran.|Line 4 was the last line to set `best` before line 10, and it set it to null.|Line 7 did not run at all.",
            "Give `best` a value for when line 7 does not run, or check `best` is not null before line 10 uses it.", 10, "    if (best != null) {|      println(best.length)|    }" },
        new object[] { "early_return.scala", "object Main {\n  def lookup(names: List[String], wanted: String): String = {\n    if (names.isEmpty) {\n      return null\n    }\n    names.find(_ == wanted).orNull\n  }\n\n  def main(args: Array[String]): Unit = {\n    val names = List[String]()\n    val found = lookup(names, \"Ada\")\n    println(found.trim)\n  }\n}\n", 12, 11, "found is null on line 12 - it was made null on line 11",
            "The program stopped on line 12: it calls trim on `found`, but `found` is null there. `found` became null on line 11: `val found = lookup(names, \"Ada\")`. `lookup` gave back null on line 4: `return null`. It was called with names = List() and wanted = \"Ada\". Line 6, `names.find(_ == wanted).orNull`, never ran in that call.",
            "A copy of the program, printing a line wherever the null could come from, stopped on line 12 with the same NullPointerException.|`found` was null when line 12 ran.|Line 11 was the last line to set `found` before line 12, and it set it to null.|`lookup`, called from line 11, ended on line 4, and what it gave back was null.|Line 6 did not run in that call.",
            "Decide what `lookup` should give back on line 4, and whether its callers expect null. Or check `found` is not null before line 12 uses it.", 12, "    if (found != null) {|      println(found.trim)|    }" },
        new object[] { "or_null.scala", "object Main {\n  def lookup(names: List[String], wanted: String): String = {\n    if (names.isEmpty) {\n      return null\n    }\n    names.find(_ == wanted).orNull\n  }\n\n  def main(args: Array[String]): Unit = {\n    val names = List(\"Ada\", \"Grace\")\n    val found = lookup(names, \"Linus\")\n    println(found.trim)\n  }\n}\n", 12, 11, "found is null on line 12 - it was made null on line 11",
            "The program stopped on line 12: it calls trim on `found`, but `found` is null there. `found` became null on line 11: `val found = lookup(names, \"Linus\")`. `lookup` gave back null on line 6: `names.find(_ == wanted).orNull`. It was called with names = List(Ada, Grace) and wanted = \"Linus\". Line 4, `return null`, never ran in that call: the if on line 3, `if (names.isEmpty) {`, was checked once and was never true.",
            "A copy of the program, printing a line wherever the null could come from, stopped on line 12 with the same NullPointerException.|`found` was null when line 12 ran.|Line 11 was the last line to set `found` before line 12, and it set it to null.|`lookup`, called from line 11, ended on line 6, and what it gave back was null.|Line 4 did not run in that call.",
            "Decide what `lookup` should give back on line 6, and whether its callers expect null. Or check `found` is not null before line 12 uses it.", 12, "    if (found != null) {|      println(found.trim)|    }" },
        new object[] { "scala_2_13.scala", "//> using scala 2.13.18\nobject Main {\n  def find(marks: Map[String, String], name: String): String = {\n    var found: String = null\n    for ((key, value) <- marks) {\n      if (key == name) {\n        found = value\n      }\n    }\n    found\n  }\n\n  def main(args: Array[String]): Unit = {\n    val marks = Map(\"Ada\" -> \"a\", \"Grace\" -> \"b\")\n    val mark = find(marks, \"Linus\")\n    println(mark.toUpperCase)\n  }\n}\n", 16, 15, "mark is null on line 16 - it was made null on line 15",
            "The program stopped on line 16: it calls toUpperCase on `mark`, but `mark` is null there. `mark` became null on line 15: `val mark = find(marks, \"Linus\")`. `find` gave back null on line 10: `found`. It was called with marks = Map(Ada -> a, Grace -> b) and name = \"Linus\". `found` was set to null on line 4, `var found: String = null`, and nothing changed it after that in that call. Line 7, `found = value`, never ran in that call: the if on line 6, `if (key == name) {`, was checked twice and was never true.",
            "A copy of the program, printing a line wherever the null could come from, stopped on line 16 with the same NullPointerException.|`mark` was null when line 16 ran.|Line 15 was the last line to set `mark` before line 16, and it set it to null.|`find`, called from line 15, ended on line 10, and what it gave back was null.|Line 4 was the last line of `find` to set `found` in that call, and it set it to null.|Line 7 did not run in that call.",
            "Decide what `find` should give back on line 10, and whether its callers expect null. Or check `mark` is not null before line 16 uses it.", 16, "    if (mark != null) {|      println(mark.toUpperCase)|    }" },
    ];

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task TheNullIsFollowedBackToWhereItCameFrom(
        string fileName, string code, int crashLine, int introducedLine, string title, string found, string evidence, string whatToDo,
        int fixStart, string fixLines)
    {
        if (await CheckAsync(fileName, code) is not { } report) return;

        var stopped = report.Findings.SingleOrDefault(finding => finding.RootCause is not null);
        Assert.True(stopped is not null, $"no root cause among {string.Join(", ", report.Findings.Select(finding => finding.RuleId))}");

        var cause = stopped!.RootCause!;
        Assert.Equal(crashLine, stopped.Line);
        Assert.Equal(crashLine, cause.CrashLine);
        Assert.Equal(introducedLine, cause.IntroducedLine);
        Assert.Equal(title, stopped.Title);
        Assert.Equal(found, stopped.Found);
        Assert.Equal(evidence.Split('|'), cause.Evidence);
        Assert.Equal(whatToDo, cause.WhatToDo);

        Assert.NotNull(stopped.Fix);
        Assert.Equal("scala-null-guard", stopped.Fix!.RuleId);
        Assert.Equal(fixStart, stopped.Fix.StartLine);
        Assert.Equal(fixLines.Split('|'), stopped.Fix.NewLines);
        Assert.True(stopped.Verified.IsVerified, stopped.Verified.Summary);

        Assert.Equal(code, File.ReadAllText(Path.Combine(_temp.Path, fileName)));
    }

    /// <summary>
    /// A parameter given null by its caller: the call that gave it, and the line of the caller that set it. The line it
    /// stopped on is the last line shout gives back, so no check is offered for it - skipping that line would change what
    /// shout gives back, and Scala would not build it.
    /// </summary>
    [Fact]
    public async Task AParameterIsFollowedToTheCallThatGaveItNull()
    {
        if (await CheckAsync("parameter.scala", "object Main {\n  def shout(word: String): String = {\n    word.toUpperCase\n  }\n\n  def main(args: Array[String]): Unit = {\n    var word: String = null\n    if (args.length > 0) {\n      word = args(0)\n    }\n    println(shout(word))\n  }\n}\n") is not { } report) return;

        var stopped = Assert.Single(report.Findings, finding => finding.RootCause is not null);
        Assert.Equal(3, stopped.Line);
        Assert.Equal(7, stopped.RootCause!.IntroducedLine);
        Assert.Equal("The program stopped on line 3: it calls toUpperCase on `word`, but `word` is null there. `word` is a parameter of `shout`, and the call on line 11, `println(shout(word))`, gave it null. In `main`, `word` was set to null on line 7: `var word: String = null`.", stopped.Found);
        Assert.Equal("A copy of the program, printing a line wherever the null could come from, stopped on line 3 with the same NullPointerException.|`word` was null when line 3 ran.|No line of `shout` set `word` before line 3: it held what the call on line 11 gave it.|Line 7 was the last line of `main` to set `word` before the call on line 11, and it set it to null.".Split('|'), stopped.RootCause.Evidence);
        Assert.True(stopped.Fix is null || stopped.Fix.RuleId != "scala-null-guard");
    }

    private async Task<CheckReport?> CheckAsync(string fileName, string code)
    {
        var program = Path.Combine(_temp.Path, fileName);
        File.WriteAllText(program, code);

        var launch = TargetFactory.FromFile(program, LiveAllowance.For(program, TimeSpan.FromMinutes(3)));
        if (!launch.Ok)
        {
            output.WriteLine($"Not run on this computer: {launch.Problem}");
            return null;
        }

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()).CheckAsync(launch);
        foreach (var each in report.Findings)
            output.WriteLine($"[{each.RuleId}] {each.Line}: {each.Title} :: {each.Found} :: {each.Fix?.StartLine} {string.Join("|", each.Fix?.NewLines ?? [])}");

        return report;
    }
}
