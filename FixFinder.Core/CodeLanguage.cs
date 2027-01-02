using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Core;

/// <summary>The language a program is written in, when the person running FixFinder has said so.</summary>
public sealed record CodeLanguage(
    string Name,
    IReadOnlyList<string> Extensions,
    IReadOnlyList<string> ParserIds,
    IReadOnlyList<string> RulePrefixes)
{
    public static CodeLanguage Any { get; } = new("Any language", [], [], []);

    public static CodeLanguage Python { get; } = new("Python", [".py", ".pyw", ".ipynb"], ["python"], ["python-"]);

    public static CodeLanguage Java { get; } = new("Java", [".java", ".jar"], ["java"], ["java-"]);

    public static CodeLanguage C { get; } = new("C", [".c"], ["gcc", "msvc", "c-assert"], ["c-", "cpp-"]);

    public static CodeLanguage Cpp { get; } = new("C++", [".cpp", ".cc", ".cxx", ".c++"], ["gcc", "msvc", "c-assert"], ["cpp-", "c-"]);

    public static CodeLanguage CSharp { get; } = new("C#", [".cs", ".csproj", ".sln"], ["csharp", "msvc"], ["csharp-"]);

    public static CodeLanguage JavaScript { get; } = new("JavaScript", [".js", ".mjs", ".cjs"], ["node"], ["js-"]);

    public static CodeLanguage Go { get; } = new("Go", [".go"], ["go"], ["go-"]);

    /// <summary>Scala: its compilers' errors and its crashes, which are the JVM's stack traces with frames in .scala files.</summary>
    public static CodeLanguage Scala { get; } = new("Scala", [".scala", ".sc"], ["scala"], ["scala-"]);

    /// <summary>Kotlin: its compiler's errors and warnings, and its crashes, which are Java's stack traces with frames in .kt files.</summary>
    public static CodeLanguage Kotlin { get; } = new("Kotlin", [".kt"], ["kotlin"], ["kotlin-"]);

    /// <summary>Swift: its compiler's errors and warnings, with the changes it suggests, and what Swift prints when a program stops itself.</summary>
    public static CodeLanguage Swift { get; } = new("Swift", [".swift"], ["swift"], ["swift-"]);

    /// <summary>OCaml: its compiler's errors and warnings, and the exceptions that stop its programs.</summary>
    public static CodeLanguage OCaml { get; } = new("OCaml", [".ml"], ["ocaml"], ["ocaml-"]);

    /// <summary>Rust: rustc's errors and warnings, with the changes it suggests, and the panics that stop its programs.</summary>
    public static CodeLanguage Rust { get; } = new("Rust", [".rs"], ["rust"], ["rust-"]);

    /// <summary>Ruby: ruby -wc's syntax errors and warnings, and the exceptions that stop its programs.</summary>
    public static CodeLanguage Ruby { get; } = new("Ruby", [".rb"], ["ruby"], ["ruby-"]);

    /// <summary>PHP: php -l's parse errors, the fatal errors that stop its programs, and the warnings it carries on past.</summary>
    public static CodeLanguage Php { get; } = new("PHP", [".php"], ["php"], ["php-"]);

    /// <summary>Lua: luac -p's syntax errors, and the runtime errors that stop its programs.</summary>
    public static CodeLanguage Lua { get; } = new("Lua", [".lua"], ["lua"], ["lua-"]);

    /// <summary>Perl: perl -wc's compilation errors and warnings, what stops its programs, and the warnings it carries on past.</summary>
    public static CodeLanguage Perl { get; } = new("Perl", [".pl", ".pm"], ["perl"], ["perl-"]);

    /// <summary>Dart: what dart analyze says before it runs, and the exceptions that stop its programs.</summary>
    public static CodeLanguage Dart { get; } = new("Dart", [".dart"], ["dart"], ["dart-"]);

    /// <summary>Fortran: what gfortran says as it builds a program, and what stops the program it built.</summary>
    public static CodeLanguage Fortran { get; } = new("Fortran", [".f90", ".f95", ".f03", ".f08"], ["fortran"], ["fortran-"]);

    /// <summary>PowerShell: what its parser says before a script runs, and the errors a script prints as it carries on.</summary>
    public static CodeLanguage PowerShell { get; } = new("PowerShell", [".ps1"], ["powershell"], ["powershell-"]);

    /// <summary>Bash: what bash -n says before a script runs, and the errors Bash prints as it goes on past them.</summary>
    public static CodeLanguage Bash { get; } = new("Bash", [".sh", ".bash"], ["bash"], ["bash-"]);

    /// <summary>SQL: a script run in the SQLite that is a part of Windows, and what it says of each statement it will not take.</summary>
    public static CodeLanguage Sql { get; } = new("SQL", [".sql"], ["sql"], ["sql-"]);

    /// <summary>Elixir: what it says as it compiles a program, run none of it, and what stops the program it runs.</summary>
    public static CodeLanguage Elixir { get; } = new("Elixir", [".exs", ".ex"], ["elixir"], ["elixir-"]);

    /// <summary>Erlang: what erlc says as it compiles a program, and what stops the program it compiled.</summary>
    public static CodeLanguage Erlang { get; } = new("Erlang", [".erl"], ["erlang"], ["erlang-"]);

    /// <summary>F#: what F# Interactive says as it checks a script, and the .NET exceptions that stop the script it runs.</summary>
    public static CodeLanguage FSharp { get; } = new("F#", [".fsx"], ["fsharp"], ["fsharp-"]);

    /// <summary>
    /// TypeScript: run by Node.js, which strips its types, so its messages are Node's - and JavaScript's fix rules read it as they
    /// read JavaScript, which is what it is once its types are gone.
    /// </summary>
    public static CodeLanguage TypeScript { get; } = new("TypeScript", [".ts", ".mts", ".cts"], ["node"], ["js-", "ts-"]);

    /// <summary>
    /// HTML: a web page, read as saved and never opened in a browser - its tags, as the HTML standard says a browser reads them,
    /// the CSS in it, and the files it names.
    /// </summary>
    public static CodeLanguage Html { get; } = new("HTML", [".html", ".htm"], ["html"], ["html-"]);

    /// <summary>CSS: a stylesheet, read as saved and never opened in a browser - its rules, as CSS Syntax Level 3 says a browser reads them.</summary>
    public static CodeLanguage Css { get; } = new("CSS", [".css"], ["css"], ["css-"]);

    /// <summary>
    /// SCSS: a Sass stylesheet, read as saved and never compiled - its variables, mixins, @extends and the stylesheets it loads,
    /// as Dart Sass reads them, and its properties.
    /// </summary>
    public static CodeLanguage Scss { get; } = new("SCSS", [".scss"], ["scss"], ["scss-"]);

    /// <summary>
    /// JSX: JavaScript - or, in a .tsx file, TypeScript - with JSX's elements in it, read as saved and never built or run: its
    /// JSX, as TypeScript's compiler reads it, and the JavaScript it is written as, by JavaScript's checks or TypeScript's.
    /// </summary>
    public static CodeLanguage Jsx { get; } = new("JSX", [".jsx", ".tsx"], ["node"], ["js-", "ts-", "jsx-"]);

    /// <summary>
    /// Vue: a single-file component, read as saved and never compiled - its template as HTML, its scripts as JavaScript or
    /// TypeScript and its styles as CSS or SCSS, each by the checks of its language, and the component by Vue's own.
    /// </summary>
    public static CodeLanguage Vue { get; } = new("Vue", [".vue"], ["node"], ["js-", "ts-", "vue-"]);

    public static IReadOnlyList<CodeLanguage> All { get; } = [Any, Python, Java, C, Cpp, CSharp, JavaScript, Go, Scala, Kotlin, Swift, OCaml, Rust, Ruby, Php, Lua, Perl, Dart, Fortran, PowerShell, Bash, Sql, Elixir, Erlang, FSharp, TypeScript, Html, Css, Scss, Jsx, Vue];

    /// <summary>
    /// Whether a program in this language is only read - as a web page or a stylesheet is - and never built, compiled or run: a
    /// JSX file too, which a build tool turns into JavaScript before anything runs it, and a Vue component, which Vue's compiler does.
    /// </summary>
    public bool IsOnlyRead => this == Html || this == Css || this == Scss || this == Jsx || this == Vue;

    public bool IsAny => ParserIds.Count == 0;

    public ParserRegistry Parsers() => IsAny
        ? new ParserRegistry()
        : new ParserRegistry(new ParserRegistry().Parsers.Where(p => p.LanguageId == "generic" || ParserIds.Contains(p.LanguageId)));

    public bool Reads(ILocalFixRule rule) =>
        IsAny || rule.Id.StartsWith("logic-", StringComparison.Ordinal) || RulePrefixes.Any(prefix => rule.Id.StartsWith(prefix, StringComparison.Ordinal));

    public static CodeLanguage? Of(string path)
    {
        var extension = System.IO.Path.GetExtension(path);

        return All.FirstOrDefault(l => l.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase));
    }

    public string? Refuses(string path) =>
        IsAny || Of(path) is not { } actual || actual == this
            ? null
            : $"{System.IO.Path.GetFileName(path)} is a {actual.Name} file, but {Name} is selected.";

    public string FileDialogFilter(string everything) => IsAny
        ? everything
        : $"{Name} files ({string.Join(";", Extensions.Select(e => "*" + e))})|{string.Join(";", Extensions.Select(e => "*" + e))}|{everything}";
}
