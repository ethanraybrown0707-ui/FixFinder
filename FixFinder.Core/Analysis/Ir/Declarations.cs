namespace FixFinder.Core.Analysis.Ir;

public enum SourceLanguage { Python, Java, CSharp, C, Cpp, JavaScript, Go, PowerShell, Rust, Php, Bash, Kotlin, Swift }

public static class SourceLanguages
{
    /// <summary>
    /// Whether giving a name a value in a function makes it a variable of the function's own, as in Python, PowerShell and PHP,
    /// where no variable is declared first. Bash's reader says of each function which names are the script's: every one not made with local.
    /// </summary>
    public static bool AssigningDeclares(this SourceLanguage language) => language is SourceLanguage.Python or SourceLanguage.PowerShell or SourceLanguage.Php or SourceLanguage.Bash;
}

/// <summary>A type as the source declared it, or as far as it could be worked out.</summary>
public sealed record IrType(string Name, IReadOnlyList<IrType> Arguments, bool Nullable = false)
{
    public static IrType Unknown { get; } = Named("?");
    public static IrType Integer { get; } = Named("int");
    public static IrType Real { get; } = Named("float");
    public static IrType Boolean { get; } = Named("bool");
    public static IrType Text { get; } = Named("str");
    public static IrType Nothing { get; } = Named("None");

    public static IrType Named(string name, params IrType[] arguments) => new(name, arguments);

    public bool IsUnknown => Name == "?";

    /// <summary>For a type that may hold nothing, which nothing: TypeScript's <c>user?: User</c> may be undefined and <c>User | null</c> null.</summary>
    public NothingKind NothingIs { get; init; }

    /// <summary>
    /// Whether the program's own words leave no room for nothing: TypeScript's <c>user: User</c>, not <c>user?: User</c>,
    /// <c>user: User | null</c> or <c>user: any</c>.
    /// </summary>
    public bool SaidToBeThere { get; init; }

    /// <summary>
    /// A binary floating-point type - float or double, whatever the language calls it. Dividing one by zero gives
    /// infinity or NaN rather than an error. C#'s decimal is not one: dividing a decimal by zero does fail.
    /// </summary>
    public bool IsFloatingPoint => Name is "float" or "double" or "Float" or "Double" or "Single" or "float32" or "float64";

    public override string ToString() =>
        (Arguments.Count == 0 ? Name : $"{Name}[{string.Join(", ", Arguments)}]") +
        (!Nullable ? "" : NothingIs switch { NothingKind.Null => " | null", NothingKind.Undefined => " | undefined", _ => "?" });
}

/// <summary>How a parameter takes its argument: in order, only by name, or all the rest (*args, **kwargs).</summary>
public enum ParameterKind { Normal, KeywordOnly, Rest, Keywords }

public sealed record IrParameter(SourceSpan Span, string Name, IrType Type, Expr? Default = null, ParameterKind Kind = ParameterKind.Normal)
{
    /// <summary>
    /// A C++ reference the function can write through - int&amp; n, not const int&amp; n - or a C# ref or out parameter. It
    /// is another name for the variable the caller gives it, so what the function writes to it, it writes to that variable.
    /// </summary>
    public bool ByReference { get; init; }
}

public sealed record IrField(SourceSpan Span, string Name, IrType Type, Expr? Initial, bool IsStatic)
{
    /// <summary>Declared volatile: every thread sees each write to it straight away.</summary>
    public bool IsVolatile { get; init; }

    /// <summary>Whether no code but its own class's can reach it, and all of the class is in this file.</summary>
    public bool IsPrivate { get; init; }
}

public sealed record IrFunction(
    SourceSpan Span,
    string Name,
    string? Owner,
    IReadOnlyList<IrParameter> Parameters,
    IrType ReturnType,
    IReadOnlyList<Stmt> Body)
{
    public const string ModuleBody = "<module>";

    public bool IsStatic { get; init; }
    public bool IsConstructor { get; init; }
    public bool IsAsync { get; init; }
    public bool IsGenerator { get; init; }

    /// <summary>Whether the whole method holds its object's lock while it runs (Java's synchronized modifier).</summary>
    public bool IsSynchronized { get; init; }

    /// <summary>Whether a decorator wraps it - one that can change what calling it means, like @property.</summary>
    public bool IsDecorated { get; init; }

    /// <summary>Whether it is written one way for one computer and another way for another, as #if os(Linux) has it, and only the way for this one is read.</summary>
    public bool DiffersByComputer { get; init; }

    /// <summary>Whether no class made from this one can put another in its place, as Kotlin has it unless the class and the function are both marked open.</summary>
    public bool CannotBeReplaced { get; init; }

    /// <summary>The function this one is written inside - it can see and change that function's variables - or the module.</summary>
    public string? EnclosedBy { get; init; }

    /// <summary>
    /// Whether it is a method written in an object - JavaScript's <c>{ draw() { ... } }</c> - so that it is called on the
    /// object, and its name alone means something else, even in its own code.
    /// </summary>
    public bool IsMethodOfAnObject { get; init; }

    /// <summary>Names this function declares as belonging to an outer scope (Python's global and nonlocal).</summary>
    public IReadOnlyList<string> OuterNames { get; init; } = [];

    /// <summary>Variables whose address this function takes, which any call it hands the pointer to can change.</summary>
    public IReadOnlyList<string> AddressTaken { get; init; } = [];

    /// <summary>What a C macro the function uses gives a value without being given it: count, for #define RESET() (count = 0).</summary>
    public IReadOnlyList<string> SetUnseen { get; init; } = [];

    /// <summary>What code the function has and the reader did not follow reads: a macro's text, another way through an #if.</summary>
    public IReadOnlyList<string> ReadUnseen { get; init; } = [];

    /// <summary>
    /// Code that runs as the function ends only if the line it is written on was reached: a call Go defers inside an if. It is read as
    /// run on every way out, so what is seen there of one that never reached the line is not so.
    /// </summary>
    public IReadOnlyList<SourceSpan> RunsOnlyIfReached { get; init; } = [];

    /// <summary>
    /// Exceptions a test framework expects the whole function to raise - JUnit 4's
    /// @Test(expected = IndexOutOfBoundsException.class) - so that raising one is the test passing.
    /// </summary>
    public IReadOnlyList<string> ExpectedToRaise { get; init; } = [];

    /// <summary>
    /// For a JavaScript module's top level: the names it takes from other modules, by import or require. Empty for
    /// every other function, and for every other language, whose readers say what is imported in the code itself.
    /// </summary>
    public IReadOnlyList<ModuleImport> Imports { get; init; } = [];

    /// <summary>
    /// For a JavaScript module's top level: what it exports, from the name another module asks for to the value this
    /// module gives under it - one of its own names, or a function written in place. Null where the module may give more
    /// than one value under the name, or passes on what another module exports.
    /// </summary>
    public IReadOnlyDictionary<string, Expr?> Exports { get; init; } = new Dictionary<string, Expr?>();

    public string FullName => Owner is null ? Name : $"{Owner}.{Name}";
}

/// <summary>
/// A name one module takes from another: <c>import { key as local } from "specifier"</c>, or
/// <c>const { key: local } = require("specifier")</c>. With no key the name stands for whatever a plain
/// <c>require</c> gives - the module's exports object, or the one thing it exports whole.
/// </summary>
public sealed record ModuleImport(string Local, string Specifier, string? Key)
{
    /// <summary>The key a default import asks for: <c>import thing from</c>, which ES modules' <c>export default</c> gives.</summary>
    public const string DefaultExport = "default";

    /// <summary>
    /// The key <c>import * as all</c> asks for: an object holding every export as a member of its own, which can be
    /// called through - all.total() - but is never itself a function.
    /// </summary>
    public const string Namespace = "*";

    /// <summary>
    /// The key CommonJS's <c>module.exports = thing</c> is kept under: the module is the thing itself, which is what a
    /// plain require gives - and what a default import of a CommonJS module gives too.
    /// </summary>
    public const string WholeModule = "";
}

public sealed record IrClass(SourceSpan Span, string Name, IReadOnlyList<string> Bases, IReadOnlyList<IrField> Fields, IReadOnlyList<IrFunction> Methods)
{
    /// <summary>For an enum of Java's or PHP's, the names of its cases in the order they are written; empty for any other class.</summary>
    public IReadOnlyList<string> Cases { get; init; } = [];
}

/// <summary>A whole program in one form for every language: its classes, its functions, and what could not be read.</summary>
public sealed record IrProgram(
    SourceLanguage Language,
    IReadOnlyList<string> Files,
    IReadOnlyList<IrClass> Classes,
    IReadOnlyList<IrFunction> Functions,
    IReadOnlyList<string> Problems)
{
    public IEnumerable<IrFunction> AllFunctions => Functions.Concat(Classes.SelectMany(c => c.Methods));

    /// <summary>Why none of the program could be read, when the language's reader could not run at all; null when it ran.</summary>
    public string? NotRead { get; init; }

    /// <summary>
    /// For a part of a file read in parts, told a method's key - "Shop.perBox/1" - whether a call by that name and
    /// number of arguments could run a method of the file that the part does not hold, so that the one it holds is not
    /// taken for the one the call runs. Null for a program read whole, which holds every method a call could run.
    /// </summary>
    public Func<string, bool>? MayRunAMethodNotHeld { get; init; }

    /// <summary>For a part of a file read in parts, the cases of the enums the file declares outside the part, by the enum's name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? EnumsElsewhere { get; init; }

    /// <summary>
    /// For a part of a file read in parts, the first and last of the file's lines it holds: what a check counts over the
    /// program it counts over those lines alone, and says so. Null for a program read whole.
    /// </summary>
    public (int First, int Last)? LinesHeld { get; init; }
}
