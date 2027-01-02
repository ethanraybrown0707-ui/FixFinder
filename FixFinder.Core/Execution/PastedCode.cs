using System.Text;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Execution;

/// <summary>
/// Code pasted in rather than chosen as a file. It is saved as a file of its own, in a folder of its own, named as its
/// language needs - a Java class in the file of its name, under the folders of its package - and checked as any program
/// is. Saved exactly as pasted, so a line the report names is that line of the pasted code.
/// </summary>
public static partial class PastedCode
{
    /// <summary>The folder pasted code is saved in, for this run of FixFinder: one of its own in the temp folder.</summary>
    public static string NewFolder() => Path.Combine(Path.GetTempPath(), "FixFinder-pasted", Guid.NewGuid().ToString("N")[..12]);

    [GeneratedRegex(@"^[ \t]*package\s+(?<name>[A-Za-z_][\w]*(?:\s*\.\s*[A-Za-z_]\w*)*)\s*;", RegexOptions.Multiline)]
    private static partial Regex JavaPackage();

    [GeneratedRegex(@"^[ \t]*-module\(\s*(?<name>[a-z]\w*)\s*\)\s*\.", RegexOptions.Multiline)]
    private static partial Regex ErlangModule();

    /// <summary>A class, interface, enum or record declared in Java, and whether it is public.</summary>
    [GeneratedRegex(@"^[ \t]*(?<public>public\s+)?(?:(?:abstract|final|sealed|non-sealed|strictfp|static)\s+)*(?:class|interface|enum|record)\s+(?<name>[A-Za-z_$][\w$]*)", RegexOptions.Multiline)]
    private static partial Regex JavaTypeDeclaration();

    [GeneratedRegex(@"\bstatic\s+(?:public\s+)?void\s+main\s*\(|\bvoid\s+main\s*\(\s*\)")]
    private static partial Regex JavaMain();

    [GeneratedRegex(@"\A(?:\s|--[^\n]*|/\*.*?\*/|\.[a-z][^\n]*)*(?:select|create|insert|update|delete|drop|alter|pragma)\s", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex StartsAsSql();

    /// <summary>
    /// Saves the code as the file its language needs, in the folder - emptied first, so nothing pasted before is left to
    /// be read with it - and says where.
    /// </summary>
    public static string Save(string code, CodeLanguage language, string folder)
    {
        if (language.IsAny) throw new ArgumentException("Pasted code is saved as one language or another.", nameof(language));

        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);

        var file = Path.Combine(folder, RelativePathFor(code, language));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, code, new UTF8Encoding(false));
        return file;
    }

    /// <summary>
    /// Where in its folder the code is saved, and as what: pasted.py, pasted.c and so on - except Java, whose file has to
    /// be named for its class, the one with main if it has one, and sit under the folders of its package, in src;
    /// Erlang, whose file erlc will compile only under its module's name; and Swift, whose programs start in main.swift.
    /// </summary>
    public static string RelativePathFor(string code, CodeLanguage language)
    {
        if (language == CodeLanguage.Erlang)
            return (ErlangModule().Match(code) is { Success: true } module ? module.Groups["name"].Value : "pasted") + ".erl";

        if (language == CodeLanguage.Swift) return "main.swift";
        if (language != CodeLanguage.Java) return "pasted" + language.Extensions[0];

        var types = JavaTypeDeclaration().Matches(code).Cast<Match>().ToList();

        // The public class has to be in the file of its name; failing that, the class with main is the one java is told to run.
        var named = types.FirstOrDefault(type => type.Groups["public"].Success)
                    ?? types.FirstOrDefault(type => JavaMain().IsMatch(BodyAfter(code, type.Index)))
                    ?? types.FirstOrDefault();

        var fileName = (named?.Groups["name"].Value ?? "Main") + ".java";

        return JavaPackage().Match(code) is { Success: true } package
            ? Path.Combine(["src", .. Regex.Replace(package.Groups["name"].Value, @"\s+", "").Split('.'), fileName])
            : fileName;
    }

    /// <summary>The code from a type's declaration up to the next one: near enough to say whether main is in it.</summary>
    private static string BodyAfter(string code, int start)
    {
        var next = JavaTypeDeclaration().Match(code, Math.Min(code.Length, start + 1));
        return code[start..(next.Success ? next.Index : code.Length)];
    }

    /// <summary>What marks code as each language, each mark one only that language writes.</summary>
    private static readonly (CodeLanguage Language, Regex[] Marks)[] LanguageMarks =
    [
        (CodeLanguage.Java, [
            new(@"\bpublic\s+static\s+void\s+main\s*\(\s*(?:final\s+)?String"), new(@"\bSystem\.(?:out|err)\.print"),
            new(@"^[ \t]*import\s+java(?:x)?\.[\w.*]+\s*;", RegexOptions.Multiline), new(@"\bnew\s+Scanner\s*\(\s*System\.in\s*\)")]),
        (CodeLanguage.CSharp, [
            new(@"\bConsole\.(?:Write|WriteLine|ReadLine|Read)\s*\("), new(@"^[ \t]*using\s+System(?:\.[\w.]+)?\s*;", RegexOptions.Multiline),
            new(@"\bstatic\s+(?:async\s+)?(?:void|int|Task)\s+Main\s*\(")]),
        (CodeLanguage.Python, [
            new(@"^[ \t]*def\s+\w+\s*\([^)]*\)\s*(?:->\s*[^:]+)?:\s*(?:#.*)?$", RegexOptions.Multiline),
            new(@"^[ \t]*if\s+__name__\s*==\s*['""]__main__['""]\s*:", RegexOptions.Multiline),
            new(@"^[ \t]*print\s*\(.*\)\s*$", RegexOptions.Multiline),
            new(@"^[ \t]*(?:elif\s.*|except\b.*|else\s*):\s*$", RegexOptions.Multiline),
            new(@"^[ \t]*(?:from\s+[\w.]+\s+)?import\s+[\w.]+(?:\s+as\s+\w+)?(?:\s*,\s*[\w.]+(?:\s+as\s+\w+)?)*\s*$", RegexOptions.Multiline)]),
        (CodeLanguage.Cpp, [
            new(@"^[ \t]*#\s*include\s*<(?:iostream|vector|string|map|unordered_map|algorithm|memory|fstream|sstream)>", RegexOptions.Multiline),
            new(@"\bstd::"), new(@"\b(?:cout|cin|cerr)\s*(?:<<|>>)"), new(@"^[ \t]*using\s+namespace\s+std\s*;", RegexOptions.Multiline)]),
        (CodeLanguage.C, [
            new(@"^[ \t]*#\s*include\s*<(?:stdio|stdlib|string|math|ctype|stdbool)\.h>", RegexOptions.Multiline),
            // Not as a method - Java's System.out.printf is not C's.
            new(@"(?<![.\w])(?:printf|scanf|malloc|free)\s*\(")]),
        // let x = 120 is F#'s and OCaml's as much as JavaScript's: a let is counted when its line ends with a semicolon.
        (CodeLanguage.JavaScript, [
            new(@"\bconsole\.(?:log|error|warn)\s*\("), new(@"\brequire\s*\(\s*['""][^'""]+['""]\s*\)"),
            new(@"^[ \t]*const\s+\w+\s*=|^[ \t]*let\s+\w+\s*=.*;\s*$", RegexOptions.Multiline), new(@"\bfunction\s+\w+\s*\([^)]*\)\s*\{")]),
        (CodeLanguage.Go, [
            new(@"^[ \t]*package\s+main\s*$", RegexOptions.Multiline), new(@"^[ \t]*func\s+\w+\s*\(", RegexOptions.Multiline),
            new(@"\bfmt\.(?:Print|Sprint|Fprint|Scan)")]),
        (CodeLanguage.Scala, [
            new(@"\bdef\s+main\s*\(\s*\w+\s*:\s*Array\s*\[\s*String\s*\]\s*\)"), new(@"^[ \t]*@main\s+def\b", RegexOptions.Multiline),
            new(@"^[ \t]*object\s+\w+\s+extends\s+App\b", RegexOptions.Multiline), new(@"^[ \t]*(?:lazy\s+)?val\s+\w+(?:\s*:\s*[^=\n]+)?\s*=", RegexOptions.Multiline),
            new(@"^[ \t]*import\s+scala\.", RegexOptions.Multiline)]),
        // println( is Scala's and Rust's too, so it is counted only where Kotlin's fun or val is about.
        (CodeLanguage.Kotlin, [
            new(@"^[ \t]*(?:(?:private|public|internal|override|suspend|inline|operator|tailrec|infix|open)\s+)*fun\s+(?:<[^>\n]+>\s*)?(?:[\w<>?]+\.)?\w+\s*\(", RegexOptions.Multiline),
            new(@"^[ \t]*fun\s+main\s*\([^)\n]*\)\s*(?:=|\{)", RegexOptions.Multiline), new(@"\b(?:listOf|mutableListOf|mapOf|mutableMapOf|setOf|arrayOf|intArrayOf)\s*[(<]"),
            new(@"\breadln(?:OrNull)?\s*\(\s*\)"), new(@"\bdata\s+class\s+\w+\s*\(\s*(?:private\s+)?va[lr]\b"), new(@"^[ \t]*import\s+kotlinx?\.", RegexOptions.Multiline),
            new(@"\bwhen\s*(?:\([^)\n]*\)\s*)?\{\s*$", RegexOptions.Multiline)]),
        // func is Go's too, so only Swift's ways of writing one are counted: a parameter with its type after a colon, or -> before what it gives back.
        (CodeLanguage.Swift, [
            new(@"^[ \t]*(?:(?:public|private|internal|static|mutating|override)\s+)*func\s+\w+\s*(?:<[^>\n]+>\s*)?\((?:\s*(?:\w+\s+)?\w+\s*:[^)\n]*)?\)\s*(?:async\s+)?(?:throws\s+)?(?:->[^{\n]+)?\{", RegexOptions.Multiline),
            new(@"\bfunc\s+\w+\s*\([^)\n]*\)\s*(?:throws\s*)?->\s*\S"), new(@"\b(?:if|guard|while)\s+(?:let|var|case)\s+\.?\w+"), new(@"^[ \t]*guard\b[^\n]*\belse\s*\{", RegexOptions.Multiline),
            new(@"\breadLine\s*\("), new(@"\bfor\s+\w+\s+in\s+[^\n{]+\{\s*$", RegexOptions.Multiline), new(@"\.{3}\s*\w|\.\.<"), new(@"\\\([^)\n]+\)"),
            new(@"^[ \t]*(?:let|var)\s+\w+\s*:\s*\[?[A-Z]\w*\]?\??", RegexOptions.Multiline), new(@"^[ \t]*import\s+(?:Foundation|SwiftUI|UIKit)\s*$", RegexOptions.Multiline)]),
        (CodeLanguage.OCaml, [
            new(@"^[ \t]*let\s+\(\)\s*=", RegexOptions.Multiline), new(@"^[ \t]*let\s+rec\s+\w+", RegexOptions.Multiline),
            new(@"\bprint_(?:endline|string|int|float|newline)\b"), new(@"\bPrintf\.printf\b"),
            new(@"\bmatch\b[^\n]*\bwith\s*$", RegexOptions.Multiline), new(@";;\s*$", RegexOptions.Multiline)]),
        (CodeLanguage.Rust, [
            new(@"^[ \t]*(?:pub\s+)?fn\s+\w+\s*(?:<[^>]*>)?\s*\(", RegexOptions.Multiline), new(@"\b(?:println|print|format|vec|panic)!\s*[(\[]"),
            new(@"^[ \t]*let\s+mut\s+\w+", RegexOptions.Multiline), new(@"^[ \t]*use\s+std::", RegexOptions.Multiline),
            new(@"\b(?:Vec|String|HashMap)::(?:new|from)\s*\(")]),
        // A def line with neither do nor a colon after it is Ruby's: Elixir's needs do, and Python's a colon.
        (CodeLanguage.Ruby, [
            new(@"^[ \t]*puts\b", RegexOptions.Multiline), new(@"^[ \t]*end\s*$", RegexOptions.Multiline), new(@"\.each\s+do\s*\|"),
            new(@"^[ \t]*require(?:_relative)?\s+['""]", RegexOptions.Multiline), new(@"\b(?:elsif|unless)\b"), new(@"#\{[^}]*\}"),
            new(@"^[ \t]*def\s+\w+[?!]?(?:\([^)]*\))?[ \t]*$", RegexOptions.Multiline)]),
        // A line $total = 10 is PowerShell's as much as PHP's, but PHP ends each statement with a semicolon and PowerShell needs none.
        (CodeLanguage.Php, [
            new(@"<\?php\b"), new(@"^[ \t]*\$\w+\s*=(?!=).*;\s*$", RegexOptions.Multiline), new(@"^[ \t]*echo\s", RegexOptions.Multiline),
            new(@"\bfunction\s+\w+\s*\([^)]*\$\w+")]),
        (CodeLanguage.Lua, [
            new(@"^[ \t]*local\s+(?:function\s+)?[A-Za-z_]\w*", RegexOptions.Multiline), new(@"\b(?:ipairs|pairs)\s*\("),
            new(@"\bthen\s*(?:--.*)?$", RegexOptions.Multiline), new(@"~="), new(@"[""']\s*\.\.\s|\s\.\.\s*[""']"),
            new(@"^[ \t]*--(?:\s|\[\[)", RegexOptions.Multiline)]),
        // fi, done and esac end a block in no other language here; then and do end their lines in Lua too, but not after a ].
        (CodeLanguage.Bash, [
            new(@"\A#!\s*(?:/usr)?/bin/(?:env\s+)?(?:ba)?sh\b"), new(@"^[ \t]*(?:fi|done|esac)\b", RegexOptions.Multiline), new(@"\bthen\s*$|;\s*do\s*$", RegexOptions.Multiline),
            new(@"\bif\s+!?\s*\[\[?\s"), new(@"\$\(\(|\$\{\w+[\[}:#%]"), new(@"^[ \t]*[A-Za-z_]\w*=(?:\$|\d|""|\()", RegexOptions.Multiline),
            new(@"^[ \t]*echo\s+(?:-\w\s+)?[""'$]?[^;]*[^;\s]\s*$", RegexOptions.Multiline), new(@"^[ \t]*read\s+-\w", RegexOptions.Multiline)]),
        // No other language here starts a line with two of these words, and SQL is written in large letters or small.
        (CodeLanguage.Sql, [
            new(@"^[ \t]*select\b[^{}]*?\bfrom\s+[\w""`\[]", RegexOptions.Multiline | RegexOptions.IgnoreCase), new(@"^[ \t]*create\s+(?:temp(?:orary)?\s+)?(?:table|view|(?:unique\s+)?index|trigger)\s+\S", RegexOptions.Multiline | RegexOptions.IgnoreCase),
            new(@"^[ \t]*insert\s+into\s+\S", RegexOptions.Multiline | RegexOptions.IgnoreCase), new(@"^[ \t]*(?:update\s+\S+\s+set|delete\s+from|drop\s+table|alter\s+table)\s", RegexOptions.Multiline | RegexOptions.IgnoreCase),
            new(@"^[ \t]*(?:group|order)\s+by\s", RegexOptions.Multiline | RegexOptions.IgnoreCase)]),
        (CodeLanguage.Perl, [
            new(@"^[ \t]*use\s+(?:strict|warnings)\s*;", RegexOptions.Multiline), new(@"^[ \t]*my\s+[$@%]\w+", RegexOptions.Multiline),
            new(@"^[ \t]*sub\s+\w+\s*\{", RegexOptions.Multiline), new(@"\$#\w+|@_\b|\bchomp\b"), new(@"<STDIN>")]),
        (CodeLanguage.Dart, [
            new(@"^[ \t]*import\s+['""](?:dart|package):", RegexOptions.Multiline), new(@"\bvoid\s+main\s*\(\s*\)\s*(?:\{|=>)"),
            // Text in single quotes with a $name in it: Dart's way, as PHP and Perl put nothing into single-quoted text.
            new(@"'[^'\n]*\$\{?[A-Za-z_]"), new(@"^[ \t]*(?:late|final)\s+\w+(?:<[^>]*>)?\??\s+\w+", RegexOptions.Multiline),
            new(@"\b(?:String|int|double)\?\s+\w+")]),
        (CodeLanguage.Fortran, [
            new(@"^[ \t]*program\s+\w+\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase), new(@"\bimplicit\s+none\b", RegexOptions.IgnoreCase),
            new(@"^[ \t]*end\s+(?:program|do|if|subroutine|function)\b", RegexOptions.Multiline | RegexOptions.IgnoreCase),
            new(@"^[ \t]*print\s*\*\s*,", RegexOptions.Multiline | RegexOptions.IgnoreCase),
            new(@"^[ \t]*(?:integer|real|character|logical|double\s+precision)\b[^:\n]*::", RegexOptions.Multiline | RegexOptions.IgnoreCase)]),
        (CodeLanguage.PowerShell, [
            new(@"\b(?:Write-Output|Write-Host|Read-Host|Get-Content|Set-Content|ForEach-Object|Where-Object|Get-ChildItem|Test-Path)\b", RegexOptions.IgnoreCase),
            new(@"\s-(?:eq|ne|lt|le|gt|ge|and|or|like|match)\s", RegexOptions.IgnoreCase), new(@"^[ \t]*param\s*\(", RegexOptions.Multiline | RegexOptions.IgnoreCase),
            new(@"\$_\b|\$PSScriptRoot\b|\$null\b"), new(@"\bforeach\s*\(\s*\$\w+\s+in\s+\$", RegexOptions.IgnoreCase),
            // $total = 10 with no semicolon at its end - nor a bracket opened, which PHP's own lines can end with - a type
            // given in square brackets, [int]"42", and a .NET method called on a variable, $word.ToUpper().
            new(@"^[ \t]*\$\w+\s*=(?!=)[^;\n]*[^;\s\[({,]\s*$", RegexOptions.Multiline),
            new(@"\[(?:int|long|double|decimal|string|char|bool|array|hashtable|datetime)\]\s*[$""'\d(]", RegexOptions.IgnoreCase),
            new(@"\$\w+\.[A-Z]\w*\s*\(")]),
        (CodeLanguage.Elixir, [
            new(@"^[ \t]*defmodule\s+[A-Z][\w.]*\s+do\b", RegexOptions.Multiline), new(@"^[ \t]*defp?\s+[a-z_]\w*[?!]?(?:\([^)]*\))?\s*(?:when\b.*)?(?:,\s*do:|\s+do\b)", RegexOptions.Multiline),
            new(@"\|>"), new(@"\bIO\.(?:puts|inspect|gets)\b"), new(@"\bfn\s+[\w,\s]*->"), new(@"\bEnum\.(?:map|each|reduce|sum|filter|at)\("),
            // A block's end on a line of its own, and #{} putting a value into text, are Elixir's as much as Ruby's.
            new(@"^[ \t]*end\s*$", RegexOptions.Multiline), new(@"#\{[^}]*\}")]),
        (CodeLanguage.Erlang, [
            new(@"^[ \t]*-module\(\s*\w+\s*\)\s*\.", RegexOptions.Multiline), new(@"^[ \t]*-export\(\s*\[", RegexOptions.Multiline),
            new(@"\bio:(?:format|fwrite|get_line)\("), new(@"\blists:(?:map|foldl|foreach|sum|seq|nth|reverse|sort)\("), new(@"~[pswn]")]),
        // TypeScript: JavaScript with types - a value, a parameter or what a function gives back written with its type (string |
        // null among them), an interface, a type, as const, as any. JavaScript has none of them.
        (CodeLanguage.TypeScript, [
            new(@"^[ \t]*(?:export\s+)?(?:const|let|var)\s+\w+\s*:\s*[\w\[\]]+(?:<[^<>=\n]*>)?(?:\[\])*(?:\s*\|\s*[\w\[\]]+(?:<[^<>=\n]*>)?(?:\[\])*)*\s*=", RegexOptions.Multiline),
            new(@"\(\s*\w+\s*:\s*(?:number|string|boolean|any|unknown)(?:\[\])?\s*[,)]"),
            new(@"\)\s*:\s*(?:number|string|boolean|void|any|Promise<[^>]*>)(?:\[\])?\s*(?:\{|=>)"),
            new(@"^[ \t]*(?:export\s+)?interface\s+[A-Z]\w*", RegexOptions.Multiline),
            new(@"^[ \t]*(?:export\s+)?type\s+[A-Z]\w*(?:<[^>]*>)?\s*=", RegexOptions.Multiline),
            new(@"\bas\s+(?:const|any|unknown)\b")]),
        // F#: printfn and let mutable are its own; OCaml writes Printf.printf, and has no List.sum or #load.
        (CodeLanguage.FSharp, [
            new(@"\bprintfn\s+[$@]?"""), new(@"^[ \t]*let\s+mutable\s+\w+", RegexOptions.Multiline), new(@"\b(?:List|Seq|Array)\.(?:sum|average|max|min|sumBy)\b"),
            new(@"^[ \t]*#load\s+""", RegexOptions.Multiline), new(@"^[ \t]*open\s+System\b", RegexOptions.Multiline), new(@"\[<EntryPoint>\]")]),
        // HTML: a doctype, and the tags only a page has. A <style> in a page holds CSS too, which these outnumber.
        (CodeLanguage.Html, [
            new(@"<!DOCTYPE\s+html", RegexOptions.IgnoreCase), new(@"<html[\s>]", RegexOptions.IgnoreCase), new(@"</(?:head|body)>", RegexOptions.IgnoreCase),
            new(@"</(?:div|p|span|a|li|ul|ol|h[1-6]|button|form|table|section|nav|header|footer|main)>", RegexOptions.IgnoreCase),
            new(@"<(?:meta|link)\s+[^>]*(?:charset|name|rel)\s*=", RegexOptions.IgnoreCase)]),
        // CSS: a rule for a class, an id or an element of a page on a line ending in {, a declaration of a property every page
        // uses on a line of its own, and the at-rules only CSS has. A line class Main { is Java's, so a selector is counted only
        // when it starts with . or # or names an element; and TypeScript writes name: type; too, so a declaration only with a
        // property's name.
        (CodeLanguage.Css, [
            new(@"^[ \t]*(?:[.#][A-Za-z][\w-]*|(?:body|html|h[1-6]|p|a|ul|ol|li|div|span|img|table|nav|header|footer|main|section|button|input|form)\b)[^{};()=\n]*\{\s*$", RegexOptions.Multiline),
            new(@"^[ \t]*(?:color|background(?:-color)?|margin|padding|font-(?:size|family|weight)|display|border|text-align|line-height)\s*:\s*[^;{}\n]+;\s*$", RegexOptions.Multiline),
            new(@"^[ \t]*@(?:media|font-face|keyframes|import|supports)\b", RegexOptions.Multiline)]),
        // SCSS: a variable defined on a line of its own, and the at-rules only Sass has - CSS has none of them, and all CSS is
        // SCSS too. CSS nests rules with & now, so & is no mark of Sass's.
        (CodeLanguage.Scss, [
            new(@"^[ \t]*\$[A-Za-z_][\w-]*\s*:[^;{}\n]+;", RegexOptions.Multiline), new(@"^[ \t]*@(?:mixin|include|extend)\s+[%.\w-]", RegexOptions.Multiline),
            new(@"^[ \t]*@(?:use|forward)\s+[""']", RegexOptions.Multiline), new(@"^[ \t]*@(?:each|function|return)\s", RegexOptions.Multiline)]),
        // JSX: a function giving back an element, className where a page writes class, an event given code - onClick={...} -
        // a component's tag closing itself, and React's hooks. JSX is JavaScript with a page's elements in it, so it is taken
        // over JavaScript and over HTML.
        (CodeLanguage.Jsx, [
            new(@"\breturn\s*\(?\s*<[A-Za-z>]"), new(@"=>\s*\(?\s*<[A-Za-z>]"), new(@"\bclassName\s*=\s*[{""']"), new(@"\bon[A-Z]\w*\s*=\s*\{"),
            new(@"<[A-Z]\w*(?:\.\w+)*(?:\s+[\w-]+(?:=(?:""[^""\n]*""|\{[^{}\n]*\}))?)*\s*/>"),
            new(@"\buse(?:State|Effect|Ref|Context|Memo|Callback|Reducer)\s*\(")]),
        // Vue: a single-file component's template and script setup blocks, Vue's directives - v-if, v-for, v-model - an event
        // written @click, and defineProps. A component holds HTML and JavaScript, so it is taken over both, and over JSX.
        (CodeLanguage.Vue, [
            new(@"^[ \t]*<template\b[^>]*>\s*$", RegexOptions.Multiline), new(@"^[ \t]*<script\s+setup\b", RegexOptions.Multiline),
            new(@"\sv-(?:if|else-if|for|model|show|bind|on|html|text)(?::[\w-]+)?(?:\.\w+)*\s*="), new(@"\s@[a-z][\w-]*(?:\.\w+)*\s*="),
            new(@"\bdefine(?:Props|Emits|Model)\s*[(<]")]),
    ];

    /// <summary>
    /// The language code looks to be written in, from marks only one language writes - or null when it has none, or as many
    /// of another's: then the person says which, rather than FixFinder guessing. C++ is taken over C when it has a mark of
    /// its own, since most C is C++ too - TypeScript over JavaScript, since all JavaScript is TypeScript - SCSS over CSS,
    /// since all CSS is SCSS - JSX over JavaScript and HTML, as it is JavaScript with a page's elements in it - and a Vue
    /// component over HTML, JavaScript and JSX, as it holds a page's template and the script of the page. Code that starts with
    /// a statement of SQL's is SQL, and a query further down is a text in a program of another language.
    /// </summary>
    public static CodeLanguage? LanguageOf(string code)
    {
        var counted = LanguageMarks
            .Select(entry => (entry.Language, Count: entry.Marks.Count(mark => mark.IsMatch(code))))
            .Where(entry => entry.Count > 0)
            .ToList();

        if (counted.Any(entry => entry.Language == CodeLanguage.Cpp)) counted.RemoveAll(entry => entry.Language == CodeLanguage.C);
        if (counted.Any(entry => entry.Language == CodeLanguage.TypeScript)) counted.RemoveAll(entry => entry.Language == CodeLanguage.JavaScript);
        if (counted.Any(entry => entry.Language == CodeLanguage.Scss)) counted.RemoveAll(entry => entry.Language == CodeLanguage.Css);
        if (counted.Any(entry => entry.Language == CodeLanguage.Jsx)) counted.RemoveAll(entry => entry.Language == CodeLanguage.JavaScript || entry.Language == CodeLanguage.Html);
        if (counted.Any(entry => entry.Language == CodeLanguage.Vue))
            counted.RemoveAll(entry => entry.Language == CodeLanguage.JavaScript || entry.Language == CodeLanguage.TypeScript || entry.Language == CodeLanguage.Html ||
                                       entry.Language == CodeLanguage.Jsx || entry.Language == CodeLanguage.Css);
        if (counted.Any(entry => entry.Language == CodeLanguage.Sql) && counted.Count > 1)
        {
            if (StartsAsSql().IsMatch(code)) return CodeLanguage.Sql;
            counted.RemoveAll(entry => entry.Language == CodeLanguage.Sql);
        }

        if (counted.Count == 0) return null;

        var most = counted.Max(entry => entry.Count);
        var leaders = counted.Where(entry => entry.Count == most).ToList();

        return leaders.Count == 1 ? leaders[0].Language : null;
    }
}
