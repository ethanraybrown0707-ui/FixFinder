using FixFinder.Core.Checking;

namespace FixFinder.Core.Teaching;

/// <summary>When a language's message about a program was given: before it ran, or while it ran.</summary>
public enum MessagePhase
{
    /// <summary>While the program was being read or built - a compiler's error or warning, or Python's SyntaxError.</summary>
    BeforeRunning,

    /// <summary>While the program was running - a crash.</summary>
    WhileRunning,
}

/// <summary>What a language said about a finding, as it said it, and how to read a message like it.</summary>
/// <param name="SaidBy">Who said it: the language's name.</param>
/// <param name="Message">The message, as it was printed - its first lines, when it went on for longer.</param>
/// <param name="HowToRead">How a message of this kind is laid out, part by part, in plain words.</param>
public sealed record MessageRead(string SaidBy, MessagePhase Phase, string Message, string HowToRead, bool WasShortened);

/// <summary>
/// How to read each language's messages. Each description is of the layout the language really prints - checked against
/// the messages its own tools printed in FixFinder's tests - and says nothing about the particular mistake, which the
/// finding explains. A C or C++ program that crashes prints nothing of its own - Windows stops it - so there is no
/// message of its to read, and none is described.
/// </summary>
public static class MessageReading
{
    /// <summary>How many lines of a message are shown: enough for the part that names the mistake and where it is.</summary>
    public const int MostLinesShown = 12;

    private static readonly Dictionary<(string Language, MessagePhase Phase), string> HowToRead = new()
    {
        [("Python", MessagePhase.BeforeRunning)] =
            "Python reads a whole file before it runs any of it. Its message names the file and the line number, shows that " +
            "line with ^ marks under the place where it stopped understanding, and ends with the kind of error - SyntaxError, " +
            "or IndentationError - and what it expected. The real slip can be just before the ^ marks, or on the line above: " +
            "a bracket that was never closed, say.",
        [("Python", MessagePhase.WhileRunning)] =
            "This is a traceback: the calls that led to the error, the first call at the top and the line that failed at the " +
            "bottom. Each call is a line naming the file and the line number, with the line of code under it. The very last " +
            "line names the kind of error - such as ZeroDivisionError - and what went wrong. Start reading from the bottom.",
        [("Java", MessagePhase.BeforeRunning)] =
            "javac names the file and the line number, then error: and what is wrong. It reports every error it finds, and one " +
            "slip can cause several of them - fix the first, then check again.",
        [("Java", MessagePhase.WhileRunning)] =
            "The first line names the exception - such as java.lang.ArithmeticException - and its message. Each line under it " +
            "that starts with at is a method that was running, the one that failed first: at Main.main(Main.java:5) means " +
            "line 5 of Main.java, in the method main of the class Main. Look for the first at line in a file of your own.",
        [("C#", MessagePhase.BeforeRunning)] =
            "The C# compiler names the file, then the line and the column in brackets - (5,13) is line 5, column 13 - then " +
            "error or warning, a code such as CS0103, and the message. The code can be looked up by its number. One slip can " +
            "cause several errors: fix the first, then check again.",
        [("C#", MessagePhase.WhileRunning)] =
            "Unhandled exception names the exception - such as System.DivideByZeroException - and its message. Each line under " +
            "it that starts with at is a method that was running, the one that failed first, and the end of that line gives " +
            "the file and line number where it was.",
        [("C", MessagePhase.BeforeRunning)] =
            "The compiler - gcc or clang - names the file, the line and the column - main.c:5:12 is line 5, column 12 - then " +
            "error: or warning: and what is wrong. Fix the first error first: the ones after it can follow from it.",
        [("C++", MessagePhase.BeforeRunning)] =
            "The compiler - g++ or clang - names the file, the line and the column - main.cpp:5:12 is line 5, column 12 - then " +
            "error: or warning: and what is wrong. Fix the first error first: the ones after it can follow from it.",
        [("JavaScript", MessagePhase.BeforeRunning)] =
            "SyntaxError names what Node did not expect where it stopped reading the file. None of the file ran. The lines " +
            "under it that start with at are inside Node itself - node: files - as it was still reading your file, so they " +
            "can be passed over.",
        [("JavaScript", MessagePhase.WhileRunning)] =
            "The first line names the kind of error - TypeError, ReferenceError - and its message. Each line under it that " +
            "starts with at is a function that was running, the one that failed first, with its file, line and column in " +
            "brackets; the ones in node: files are Node's own, and can be passed over.",
        [("TypeScript", MessagePhase.BeforeRunning)] =
            "Node.js runs TypeScript by taking its types out. The message names the file and the line, shows the line with ^ under " +
            "the place, then SyntaxError and, in brackets, Node's code for it: ERR_INVALID_TYPESCRIPT_SYNTAX for TypeScript it could " +
            "not read, with what it expected, and ERR_UNSUPPORTED_TYPESCRIPT_SYNTAX for a part of TypeScript that is more than types, " +
            "such as an enum. None of the file ran. The lines under it that start with at are inside Node itself, and can be passed over.",
        [("TypeScript", MessagePhase.WhileRunning)] =
            "Once its types are taken out, the program runs as JavaScript, so this is JavaScript's message: the kind of error - " +
            "TypeError, ReferenceError - and its message, then a line starting with at for each function that was running, the one " +
            "that failed first, with its file, line and column - the lines of your .ts file, as written. The ones in node: files are " +
            "Node's own, and can be passed over.",
        [("Go", MessagePhase.BeforeRunning)] =
            "Go names the file, the line and the column - main.go:7:5 is line 7, column 5 - and what is wrong. Go refuses " +
            "to build a program with even one such error, so none of it ran.",
        [("Go", MessagePhase.WhileRunning)] =
            "This is a panic. The first line says what went wrong - such as runtime error: index out of range [3] with length " +
            "3. Under goroutine 1 [running]: comes each function that was running, the one that failed first, with its file " +
            "and line number on the line below it; the +0x... at the end is a place in the built program, and can be ignored.",
        [("Scala", MessagePhase.BeforeRunning)] =
            "The Scala compiler names the file and the line - and, in Scala 3, the column - says what kind of error it is, and shows the line " +
            "with ^ marks under the part it means. Scala 3 numbers its errors, such as [E007], and the number can be looked " +
            "up. Fix the first error first: the ones after it can follow from it.",
        [("Scala", MessagePhase.WhileRunning)] =
            "Scala runs on the Java virtual machine, so a crash reads as Java's does: the first line names the exception and " +
            "its message, and each line under it that starts with at is a method that was running, the one that failed " +
            "first, with its file and line number in brackets.",
        [("Rust", MessagePhase.BeforeRunning)] =
            "rustc starts with error or warning - an error often with a code in brackets, such as error[E0425], which rustc --explain " +
            "E0425 explains at length - and what is wrong. After --> come the file, the line and the column, then the line itself, " +
            "with ^ marks under the part it means, and often help: with the change rustc suggests.",
        [("Rust", MessagePhase.WhileRunning)] =
            "This is a panic. The first line says which thread stopped - main, for the program itself - and, after panicked at, the " +
            "file, the line and the column where it happened. The line under it is the message saying what went wrong.",
        [("Ruby", MessagePhase.BeforeRunning)] =
            "ruby -c names the file and the line, then what it could not make sense of, with (SyntaxError) at the end. Under it are " +
            "the line and a ^ at the place it stopped - which, for an end that is missing, is often the last line of the file, as " +
            "Ruby only finds out there.",
        [("Ruby", MessagePhase.WhileRunning)] =
            "The first line names the file, the line and the method it was in, then what went wrong and, in brackets at the end, the " +
            "kind of error - such as (ZeroDivisionError). Ruby then shows the line with ^ marks under the part it means, and Did you " +
            "mean? with the name it thinks was meant. Each line starting with from is a call that led there.",
        [("PHP", MessagePhase.BeforeRunning)] =
            "PHP reads a whole file before it runs any of it. Parse error: - or PHP Parse error:, where PHP is set up to log its messages " +
            "- says what it could not make sense of, then after in come the file and, after on line, the line it was reading when it " +
            "noticed - which, for a missing semicolon, is the line after the one that needs it.",
        [("PHP", MessagePhase.WhileRunning)] =
            "Fatal error: Uncaught - or PHP Fatal error: Uncaught, where PHP is set up to log its messages - names the kind of error, " +
            "such as DivisionByZeroError, and what went wrong, then after in come the file and, after a colon, the line. Under Stack " +
            "trace: is each call that led there, the latest first, with its line in brackets; {main} is the program itself, and thrown " +
            "in repeats where it happened. A line that starts Warning: - or PHP Warning: - is one PHP carried on past: it names the " +
            "file, and the line after on line.",
        [("Lua", MessagePhase.BeforeRunning)] =
            "Lua reads a whole file before it runs any of it. Its message starts with the name of the program that read it - luac or " +
            "lua, or the whole path to it - then the file, the line, and what it expected or could not make sense of, ending with near " +
            "and the word or symbol where it stopped. The mistake is often just before that place.",
        [("Lua", MessagePhase.WhileRunning)] =
            "The first line starts with the name of lua - or the whole path to it - then the file, the line and what went wrong; Lua " +
            "gives its errors no type names. In brackets at the end it often says which name held the wrong value - such as (global " +
            "'totl'). Under stack traceback: is each call that led there, the latest first; main chunk is the file itself, and [C] " +
            "lines are inside Lua.",
        [("Bash", MessagePhase.BeforeRunning)] =
            "The message starts with the script and, after line, the line Bash stopped reading at. near unexpected token names the word " +
            "or symbol it could not place there, and the line itself is repeated under it. The mistake is often above: a then, a do or " +
            "a quote left out further up. unexpected end of file means a block was never closed, and names the line it starts on.",
        [("Bash", MessagePhase.WhileRunning)] =
            "The message starts with the script and, after line, the line that met the error. A command that is part of Bash - [, cd, " +
            "read - names itself next, and then comes what was wrong. Bash goes on to the next line after most errors, so what is " +
            "printed further down can be wrong because of this one: the first error is the one to mend first. A message with no line, " +
            "such as cat: marks.txt: No such file or directory, is from a program the script started.",
        [("Perl", MessagePhase.BeforeRunning)] =
            "Perl reads a whole file before it runs any of it. Its message says what is wrong, then after at come the file and the line " +
            "- and, for a syntax error, near and the code where it stopped reading; the mistake is often just before that, at the end " +
            "of the line above.",
        [("Perl", MessagePhase.WhileRunning)] =
            "The message says what went wrong, then at, the file and the line, and ends with a full stop - with, while the program " +
            "reads its input, which line of the input it was on, such as <STDIN> line 1. Perl gives these messages no type names. A " +
            "warning looks the same, but Perl carries on past it.",
        [("Dart", MessagePhase.BeforeRunning)] =
            "Dart will not run a program with even one error in it. Each message names the file, the line and the column - main.dart:3:9 " +
            "is line 3, column 9 - and what is wrong. From dart analyze, it starts with error or warning, often gives Dart's own advice " +
            "after Try, and ends with the problem's name, such as undefined_identifier, which can be looked up; from dart itself, the " +
            "line follows, with ^ marks under the place.",
        [("Dart", MessagePhase.WhileRunning)] =
            "Unhandled exception: comes first, then the exception - such as RangeError - and what went wrong, or the message alone. " +
            "Each line under it that starts with # is a call that was running, the latest first: #1 main (file:///C:/marks/main.dart:3:12) " +
            "is line 3, column 12 of main.dart, in main. The ones in dart: files are inside Dart itself.",
        [("Fortran", MessagePhase.BeforeRunning)] =
            "gfortran names the file, the line and the column - marks.f90:5:15 is line 5, column 15 - then shows the line, with a 1 " +
            "under the place it means, then Error: or Warning: and what is wrong, calling that place (1). It often says which declared " +
            "name it thinks was meant. gfortran will not build a program with even one error, so none of it ran.",
        [("Fortran", MessagePhase.WhileRunning)] =
            "At line and the file say where the program stopped; Fortran runtime error: says what went wrong - for a position outside " +
            "an array, which position, which array and its bounds. A program stopped by a signal - SIGFPE, for a whole number divided " +
            "by zero - names no line of its own on Windows.",
        [("PowerShell", MessagePhase.BeforeRunning)] =
            "PowerShell reads a whole script before it runs any of it. Axiom's check names the file, the line and the column - " +
            "marks.ps1:4:7 is line 4, column 7 - then PowerShell's own name for the mistake, such as MissingStatementBlockAfterElse, " +
            "and what is wrong. Run, the script shows the place after At, the line with ~ under it, and the message.",
        [("PowerShell", MessagePhase.WhileRunning)] =
            "The message comes first - after the command's name and a colon, when a command gave it - then after At the file, the " +
            "line and, after char:, the column; then the line itself with ~ under the part it means, and after FullyQualifiedErrorId " +
            "PowerShell's own name for the error. PowerShell carries on with the next line, so a script can print several.",
        [("Elixir", MessagePhase.BeforeRunning)] =
            "Elixir compiles a whole file before it runs any of it. Its message starts with error: and what is wrong, shows the line " +
            "with ^ marks under the place, and ends with └─ and the file, the line and the column - marks.exs:3:9 is line 3, column 9 " +
            "- and, in a module, the function it is in. Code it cannot read at all starts with its kind, such as ** (TokenMissingError), " +
            "and └ unclosed delimiter marks where a bracket or a do was opened. A warning is laid out the same way, after warning:.",
        [("Erlang", MessagePhase.BeforeRunning)] =
            "erlc names the file, the line and the column - marks.erl:7:24 is line 7, column 24 - then what is wrong, often ending with " +
            "did you mean and the name it knows. Under it is the line itself, each line of it starting with %, with ^ under the place. " +
            "A warning says Warning: before its message, and the program is compiled all the same.",
        [("Erlang", MessagePhase.WhileRunning)] =
            "After ** exception error: comes what went wrong, in Erlang's words. Then come the functions it was in, the latest first - in " +
            "function, then in call from - each as module:function/number of arguments, with its file and line in brackets. Under one of " +
            "Erlang's own functions, called as shows what it was given, and *** which argument was wrong.",
        [("Elixir", MessagePhase.WhileRunning)] =
            "After ** comes the kind of error in brackets, such as (ArithmeticError), and what went wrong - for some kinds on the lines " +
            "below too, with the value it had and, after Did you mean:, what Elixir suggests. Then come the calls that led there, the " +
            "latest first: the file and the line, then the function - (file) for the file's own lines. Lines starting with a bracket, " +
            "such as (elixir 1.20.4), are inside Elixir, and lines starting with : are inside Erlang, which Elixir runs on.",
        [("F#", MessagePhase.BeforeRunning)] =
            "F# names the file, then the line and the column in brackets - main.fsx(3,15) is line 3, column 15 - then error, warning " +
            "or info, F#'s own number for the message, such as FS0039, and what is wrong. The lines under it belong to it: after Maybe " +
            "you want one of the following:, the names F# thinks were meant; and for two types that do not match, the type F# expected " +
            "and the one it found. F# checks the whole script before it runs any of it, and stops at its first error.",
        [("F#", MessagePhase.WhileRunning)] =
            "The first line names what stopped the script - .NET's name for it, such as System.DivideByZeroException - and after the colon " +
            "what went wrong. The lines starting with at are the calls that led there, the latest first, each with in, the file and " +
            ":line and the line number - FSI_0001.average is the script's function average, and main@ is the script's own lines. Lines " +
            "with no file of yours, and the ones after the script's - System.Reflection and FSharp.Compiler - are F#'s and .NET's own.",
        [("OCaml", MessagePhase.BeforeRunning)] =
            "OCaml names the file, the line and the characters it means - characters 20-26 are the 21st to the 26th of the " +
            "line, as it counts the first one as 0 - shows the line with ^ marks under them, then Error: or Warning and " +
            "what is wrong. A Hint: after it is OCaml's own suggestion.",
        [("OCaml", MessagePhase.WhileRunning)] =
            "Fatal error: exception names what stopped the program, with what it carries in brackets after it. The lines " +
            "under it - Raised at, Called from - are where it was raised and the calls that led there, each with its file " +
            "and line number.",
    };

    /// <summary>Whether this language's messages of this kind have a description - for the tests that read each one.</summary>
    public static bool Describes(string language, MessagePhase phase) => HowToRead.ContainsKey((language, phase));

    /// <summary>Every description, for the tests that read each one.</summary>
    public static IReadOnlyDictionary<(string Language, MessagePhase Phase), string> All => HowToRead;

    /// <summary>
    /// What the language said about a finding and how to read it - or null for a finding no language's message stands
    /// behind, such as one a logic check found, or one in a language whose messages are not described here.
    /// </summary>
    public static MessageRead? For(Finding finding)
    {
        if (finding.Error is not { } error || error.RawText.Trim().Length == 0) return null;

        MessagePhase? phase = finding.Kind == FindingKind.Runtime ? MessagePhase.WhileRunning
            : finding.Kind == FindingKind.Syntax || error.ExceptionType is "compile error" or "compile warning" or "link error" ? MessagePhase.BeforeRunning
            : null;
        if (phase is not { } when) return null;

        var language = CodeLanguage.Of(finding.InNotebook?.Notebook ?? finding.File)
                       ?? CodeLanguage.All.FirstOrDefault(each => !each.IsAny && each.ParserIds.Contains(error.LanguageId));
        if (language is null || !HowToRead.TryGetValue((language.Name, when), out var howToRead)) return null;

        // MSVC lays its messages out as file(line): error C2065 - not as gcc and clang do, which is what is described.
        if (language.Name is "C" or "C++" && error.LanguageId != "gcc") return null;

        var lines = error.RawText.Replace("\r\n", "\n").Trim('\n').Split('\n');
        var shown = string.Join("\n", lines.Take(MostLinesShown));

        return new MessageRead(language.Name, when, shown, howToRead, lines.Length > MostLinesShown);
    }
}
