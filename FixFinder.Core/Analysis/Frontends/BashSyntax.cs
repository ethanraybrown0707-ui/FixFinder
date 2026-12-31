namespace FixFinder.Core.Analysis.Frontends;

/// <summary>A piece of a Bash script as it is written: where it starts and ends, counted in characters from the file's start.</summary>
internal abstract record BashNode(int Start, int End);

/// <summary>One word of a command, as its parts: plain text, text in quotes, and what is put in as the script runs.</summary>
internal sealed record BashWord(int Start, int End, IReadOnlyList<BashPart> Parts) : BashNode(Start, End)
{
    /// <summary>The word's text when it is plain text alone, with nothing in quotes and nothing put in; null for any other.</summary>
    public string? Plain => Parts is [BashPlain only] ? only.Text : null;
}

internal abstract record BashPart(int Start, int End) : BashNode(Start, End);

/// <summary>Text outside quotes, as it is written, a backslash before a character among it.</summary>
internal sealed record BashPlain(int Start, int End, string Text) : BashPart(Start, End);

/// <summary>Text in single quotes, which nothing is put into: '...', or $'...', whose backslashes mean what they do in C.</summary>
internal sealed record BashSingleQuoted(int Start, int End, string Text, bool Dollar) : BashPart(Start, End);

/// <summary>Text in double quotes, with what is put into it.</summary>
internal sealed record BashDoubleQuoted(int Start, int End, IReadOnlyList<BashPart> Parts) : BashPart(Start, End);

/// <summary>What a ${...} asks for besides the value a name holds.</summary>
internal enum BashAsked
{
    /// <summary>$name or ${name}: its value.</summary>
    Value,

    /// <summary>${#name}: how many characters its value has, or, for ${#names[@]}, how many items.</summary>
    Length,

    /// <summary>${!name}: the value of the variable it names - or, for ${!names[@]}, the places its items are kept at.</summary>
    Indirect,

    /// <summary>${!prefix*}: the names of every variable starting so.</summary>
    NamesStarting,
}

/// <summary>
/// $name, $1, $?, or ${name...}: its name; the item of it asked for, when it is an array's; and what is done to the value -
/// <paramref name="Operator"/>, as Bash writes it: :-, #, %%, /, ^^, @Q, or a : for a part of it.
/// </summary>
internal sealed record BashParameter(int Start, int End, string Name, bool Braced) : BashPart(Start, End)
{
    public BashAsked Asked { get; init; }

    /// <summary>The item asked for: a number or a name worked out, or the word it is written as; null when the whole is meant.</summary>
    public BashSubscript? Item { get; init; }

    public string? Operator { get; init; }

    public BashWord? First { get; init; }

    public BashWord? Second { get; init; }

    /// <summary>For ${name:from:count}: where the part starts and how long it is.</summary>
    public BashArithmetic? From { get; init; }

    public BashArithmetic? Count { get; init; }
}

/// <summary>What stands in an array's brackets: @ or *, for all of them; what is worked out; or a key, for an array kept by names.</summary>
internal sealed record BashSubscript(int Start, int End, string Text, BashArithmetic? Worked, BashWord Word) : BashNode(Start, End)
{
    public bool All => Text is "@" or "*";
}

/// <summary>$( ... ) or `...`: the commands run, for what they print.</summary>
internal sealed record BashCommandOutput(int Start, int End, IReadOnlyList<BashStatement> Body, bool Backticks) : BashPart(Start, End);

/// <summary>&lt;( ... ) or &gt;( ... ): commands run beside this one, read from or written to as a file.</summary>
internal sealed record BashProcessFile(int Start, int End, IReadOnlyList<BashStatement> Body, bool Written) : BashPart(Start, End);

/// <summary>$(( ... )): a whole number worked out.</summary>
internal sealed record BashWorkedOut(int Start, int End, BashArithmetic Value) : BashPart(Start, End);

/// <summary>A pattern such as @(a|b) or +([0-9]), as it is written.</summary>
internal sealed record BashPatternGroup(int Start, int End, string Text) : BashPart(Start, End);

internal abstract record BashArithmetic(int Start, int End) : BashNode(Start, End);

/// <summary>A number as it is written: 70, 010, 0x1f, 2#101.</summary>
internal sealed record BashNumber(int Start, int End, string Text) : BashArithmetic(Start, End);

/// <summary>A variable named without its $, whose value is worked out as arithmetic in its turn.</summary>
internal sealed record BashArithmeticName(int Start, int End, string Name, BashSubscript? Item) : BashArithmetic(Start, End);

/// <summary>What is put in before the arithmetic is worked out: $name, $(...), or text in quotes.</summary>
internal sealed record BashArithmeticWord(int Start, int End, BashWord Word) : BashArithmetic(Start, End);

internal sealed record BashArithmeticUnary(int Start, int End, string Operator, BashArithmetic Operand) : BashArithmetic(Start, End);

/// <summary>++name, name++, --name or name--.</summary>
internal sealed record BashStep(int Start, int End, BashArithmetic Target, bool Up, bool ValueBefore) : BashArithmetic(Start, End);

internal sealed record BashArithmeticBinary(int Start, int End, string Operator, BashArithmetic Left, BashArithmetic Right) : BashArithmetic(Start, End);

internal sealed record BashArithmeticAssign(int Start, int End, BashArithmetic Target, string Operator, BashArithmetic Value) : BashArithmetic(Start, End);

internal sealed record BashArithmeticChoice(int Start, int End, BashArithmetic Test, BashArithmetic Then, BashArithmetic Otherwise) : BashArithmetic(Start, End);

/// <summary>Arithmetic that reads as none until what is in it is put in, such as $(( $left $operator $right )): the text and what is put in.</summary>
internal sealed record BashArithmeticUnread(int Start, int End, IReadOnlyList<BashPart> Parts) : BashArithmetic(Start, End);

/// <summary>A command with what follows it on its line: where its output goes, whether its answer is turned round, whether it is waited for.</summary>
internal sealed record BashStatement(int Start, int End, BashCommand Command, IReadOnlyList<BashRedirect> Redirects) : BashNode(Start, End)
{
    /// <summary>! before it: it succeeds where the command fails.</summary>
    public bool Negated { get; init; }

    /// <summary>&amp; after it: the script goes on without waiting for it.</summary>
    public bool Background { get; init; }
}

/// <summary>&gt; file, 2&gt;&amp;1, &lt;&lt;END and the rest: which stream, how, and what.</summary>
internal sealed record BashRedirect(int Start, int End, string? Stream, string Operator, BashWord Target) : BashNode(Start, End)
{
    /// <summary>For &lt;&lt;END: the lines up to END, with what is put into them.</summary>
    public BashWord? Lines { get; init; }

    /// <summary>For &lt;&lt;END whose END never came: Bash reads to the file's end and warns.</summary>
    public bool NeverEnded { get; init; }
}

internal abstract record BashCommand(int Start, int End) : BashNode(Start, End);

/// <summary>name=value, name+=value, name[item]=value or name=(items), before a command or on its own.</summary>
internal sealed record BashAssignment(int Start, int End, string Name, BashSubscript? Item, bool Adds, BashWord? Value) : BashNode(Start, End)
{
    /// <summary>The items of name=( ... ), or null when it is given one value.</summary>
    public IReadOnlyList<BashItem>? Items { get; init; }
}

/// <summary>One item of an array: its value, and the place or name it is kept under when it is written [key]=value.</summary>
internal sealed record BashItem(int Start, int End, BashSubscript? Key, BashWord Value) : BashNode(Start, End);

/// <summary>A command and its words - or, with no words, only values given to variables.</summary>
internal sealed record BashSimple(int Start, int End, IReadOnlyList<BashAssignment> Assignments, IReadOnlyList<BashWord> Words) : BashCommand(Start, End)
{
    /// <summary>The variables a local, declare, export or readonly gives values, which its words leave out.</summary>
    public IReadOnlyList<BashAssignment> Declared { get; init; } = [];

    /// <summary>The command's own name, when it is written as plain text; null when it is worked out, or there is none.</summary>
    public string? Named => Words.Count > 0 ? Words[0].Plain : null;
}

/// <summary>first | second: each reads what the one before it printed.</summary>
internal sealed record BashPipeline(int Start, int End, IReadOnlyList<BashStatement> Commands) : BashCommand(Start, End);

/// <summary>first &amp;&amp; second, which runs the second when the first succeeds, or first || second, when it fails.</summary>
internal sealed record BashAndOr(int Start, int End, BashStatement Left, bool WhenItSucceeds, BashStatement Right) : BashCommand(Start, End);

internal sealed record BashIf(int Start, int End, IReadOnlyList<BashBranch> Branches, IReadOnlyList<BashStatement>? Otherwise) : BashCommand(Start, End);

/// <summary>if or elif: the commands whose success decides, and what runs when they do.</summary>
internal sealed record BashBranch(int Start, int End, IReadOnlyList<BashStatement> Test, IReadOnlyList<BashStatement> Body) : BashNode(Start, End);

/// <summary>while, or until, which goes round as long as its test fails.</summary>
internal sealed record BashWhile(int Start, int End, bool Until, IReadOnlyList<BashStatement> Test, IReadOnlyList<BashStatement> Body) : BashCommand(Start, End);

/// <summary>for name in words - or, with no words given, the script's or function's own arguments - and select, which asks for one.</summary>
internal sealed record BashFor(int Start, int End, string Name, IReadOnlyList<BashWord>? Words, IReadOnlyList<BashStatement> Body, bool Asks) : BashCommand(Start, End);

/// <summary>for ((first; test; step)).</summary>
internal sealed record BashCountedFor(int Start, int End, BashArithmetic? First, BashArithmetic? Test, BashArithmetic? Step, IReadOnlyList<BashStatement> Body) : BashCommand(Start, End);

internal sealed record BashCase(int Start, int End, BashWord Subject, IReadOnlyList<BashChoice> Choices) : BashCommand(Start, End);

/// <summary>One of a case's choices: its patterns, its commands, and how it ends - ;; or nothing, ;&amp; or ;;&amp;.</summary>
internal sealed record BashChoice(int Start, int End, IReadOnlyList<BashWord> Patterns, IReadOnlyList<BashStatement> Body, string Ending) : BashNode(Start, End);

/// <summary>{ ...; } - run here - or ( ... ), run in a shell of its own, whose changes to variables are lost with it.</summary>
internal sealed record BashGroup(int Start, int End, IReadOnlyList<BashStatement> Body, bool ShellOfItsOwn) : BashCommand(Start, End);

internal sealed record BashFunction(int Start, int End, string Name, BashStatement Body) : BashCommand(Start, End);

/// <summary>(( ... )): succeeds when what is worked out is not 0.</summary>
internal sealed record BashArithmeticCommand(int Start, int End, BashArithmetic Value) : BashCommand(Start, End);

/// <summary>[[ ... ]].</summary>
internal sealed record BashTestCommand(int Start, int End, BashTest Test) : BashCommand(Start, End);

/// <summary>time or coproc before a command.</summary>
internal sealed record BashPrefixed(int Start, int End, string Word, BashStatement? Of) : BashCommand(Start, End);

internal abstract record BashTest(int Start, int End) : BashNode(Start, End);

internal sealed record BashTestWord(int Start, int End, BashWord Word) : BashTest(Start, End);

internal sealed record BashTestNot(int Start, int End, BashTest Of) : BashTest(Start, End);

internal sealed record BashTestBoth(int Start, int End, bool And, BashTest Left, BashTest Right) : BashTest(Start, End);

/// <summary>-f file, -z text and the rest: a question asked of one word.</summary>
internal sealed record BashTestOne(int Start, int End, string Operator, BashWord Of) : BashTest(Start, End);

internal sealed record BashTestTwo(int Start, int End, string Operator, BashWord Left, BashWord Right) : BashTest(Start, End);

/// <summary>What could not be read, and where.</summary>
internal sealed class BashNotReadException(string message, int place) : Exception(message)
{
    public int Place { get; } = place;
}
