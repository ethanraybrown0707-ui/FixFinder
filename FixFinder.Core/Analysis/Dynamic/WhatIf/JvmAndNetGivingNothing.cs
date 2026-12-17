using System.Text.RegularExpressions;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>Java's copy: each value passed through a class of Axiom's own after the program's last line, with the type the method gives back.</summary>
internal sealed partial class JavaGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } = new(["null", "Optional.empty()"]);

    protected override string? ResultType(string header, string written, string name) =>
        TypeBefore(header, name, "public|private|protected|static|final|synchronized|abstract|native|default|strictfp") is { Length: > 0 } type && !Primitive().IsMatch(type) ? type : null;

    [GeneratedRegex(@"^(?:int|long|short|byte|char|boolean|float|double|void)$")]
    private static partial Regex Primitive();

    protected override (string Before, string After) Passing(GivesNothing function) =>
        ($"FixFinderWhatIf.<{function.ResultType}>gave({function.Id}, \"{function.Function.Name}\", {function.Missing}, (", "))");

    /// <summary>The call that gave the value is the one under the method of that name nearest the top of the stack: a lambda inside the method has frames of its own.</summary>
    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code) =>
    [
        AtTheEnd(code,
            " class FixFinderWhatIf { private static final java.util.Set<Integer> already = new java.util.HashSet<>();" +
            " static synchronized <T> T gave(int function, String name, T nothing, T value) {" +
            " if (value == null || value.equals(nothing) || !already.add(function)) return value;" +
            " StackTraceElement[] calls = new Throwable().getStackTrace(); int at = 1;" +
            " while (at < calls.length && !calls[at].getMethodName().equals(name)) at++;" +
            " int line = at + 1 >= calls.length ? -1 : java.util.Objects.equals(calls[at + 1].getFileName(), calls[at].getFileName()) ? calls[at + 1].getLineNumber() : 0;" +
            " String shown = value instanceof String ? \"\\\"\" + value + \"\\\"\" : String.valueOf(value);" +
            " if (value.getClass().isArray()) { shown = java.util.Arrays.deepToString(new Object[] { value }); shown = shown.substring(1, shown.length() - 1); }" +
            $" System.err.println(\"{Gave}\" + function + \" \" + line + \" \" + shown.replace('\\n', ' ').replace('\\r', ' '));" +
            $" return String.valueOf(function).equals(System.getenv(\"{AskedBy}\")) ? nothing : value; }} }}"),
    ];
}

/// <summary>Scala's copy: as Java's, from an object after the last line; None is nothing as well as null, and a last line gives back its value.</summary>
internal sealed partial class ScalaGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } = new(["null", "None"], LastLineGivesBack: true, ValueAlone: OneValue(), NotOneValue: ABlock());

    /// <summary>A name, or a name's call with what it is given: member, Some(member), members.find(...).</summary>
    [GeneratedRegex(@"^[A-Za-z_][\w.]*(?:\(.*\))?$")]
    private static partial Regex OneValue();

    /// <summary>An if, a for or a try, whose other branch may be on the next line.</summary>
    [GeneratedRegex(@"^\s*(?:if|for|while|try|throw)\b|\bmatch\b")]
    private static partial Regex ABlock();

    protected override string? ResultType(string header, string written, string name)
    {
        var result = AfterParameters(header, written, name)?.TrimEnd('=').Trim();
        return result is { Length: > 1 } && result.StartsWith(':') && result[1..].Trim() is var type and not ("Unit" or "Int" or "Long" or "Double" or "Boolean") ? type : null;
    }

    protected override (string Before, string After) Passing(GivesNothing function) =>
        ($"FixFinderWhatIf.gave[{function.ResultType}]({function.Id}, \"{function.Function.Name}\", {function.Missing}, (", "))");

    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code) =>
    [
        AtTheEnd(code,
            "; object FixFinderWhatIf { private val already = scala.collection.mutable.Set[Int]();" +
            " def gave[T](function: Int, name: String, nothing: T, value: T): T = synchronized {" +
            " if ((value: Any) == null || (value: Any) == (nothing: Any) || !already.add(function)) value else {" +
            " val calls = new Throwable().getStackTrace; val at = calls.indexWhere(_.getMethodName == name);" +
            " val line = if (at < 0 || at + 1 >= calls.length) -1 else if (calls(at + 1).getFileName == calls(at).getFileName) calls(at + 1).getLineNumber else 0;" +
            $" val shown = {Dialect.Shown("", "value")};" +
            $" System.err.println(\"{Gave}\" + function + \" \" + line + \" \" + shown.replace('\\n', ' ').replace('\\r', ' '));" +
            $" if (String.valueOf(function) == System.getenv(\"{AskedBy}\")) nothing else value }} }} }}"),
    ];
}

/// <summary>C#'s copy: each value passed through a class of Axiom's own after the program's last line, with the type the method gives back.</summary>
internal sealed partial class CSharpGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } = new(["null"]);

    /// <summary>An async method's value is what its Task holds.</summary>
    [GeneratedRegex(@"^(?:System\.Threading\.Tasks\.)?(?:Task|ValueTask)<(?<held>.+)>$")]
    private static partial Regex HeldByATask();

    [GeneratedRegex(@"(?<!\w)async\s")]
    private static partial Regex Async();

    protected override string? ResultType(string header, string written, string name)
    {
        if (TypeBefore(header, name, "public|private|protected|internal|static|async|virtual|override|sealed|unsafe|extern|new|partial|readonly") is not { Length: > 0 } type) return null;
        if (!Async().IsMatch(header)) return type is "void" ? null : type;
        return HeldByATask().Match(type) is { Success: true } task ? task.Groups["held"].Value : null;
    }

    protected override (string Before, string After) Passing(GivesNothing function) =>
        ($"FixFinderWhatIf.Gave<{function.ResultType}>({function.Id}, \"{function.Function.Name}\", (", "))");

    /// <summary>A function written inside another, or among a file's top-level statements, is named g__Name| in the stack.</summary>
    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code) =>
    [
        AtTheEnd(code,
            " static class FixFinderWhatIf { static readonly System.Collections.Generic.HashSet<int> Already = new System.Collections.Generic.HashSet<int>();" +
            " [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]" +
            " internal static T Gave<T>(int function, string name, T value) { lock (Already) {" +
            " if (value is null || !Already.Add(function)) return value;" +
            " var calls = new System.Diagnostics.StackTrace(true).GetFrames(); var at = 1;" +
            " while (at < calls.Length && calls[at].GetMethod()?.Name is var called && called != name && !(called ?? \"\").Contains(\"g__\" + name + \"|\")) at++;" +
            " var caller = at + 1 < calls.Length ? calls[at + 1] : null;" +
            " var line = caller is null || calls[at].GetFileName() is null ? -1 : caller.GetFileName() == calls[at].GetFileName() ? caller.GetFileLineNumber() : 0;" +
            $" string shown = {Dialect.Shown("", "value")};" +
            $" System.Console.Error.WriteLine(\"{Gave}\" + function + \" \" + line + \" \" + shown.Replace('\\n', ' ').Replace('\\r', ' '));" +
            $" return System.Environment.GetEnvironmentVariable(\"{AskedBy}\") == function.ToString() ? default(T) : value; }} }} }}"),
    ];
}
