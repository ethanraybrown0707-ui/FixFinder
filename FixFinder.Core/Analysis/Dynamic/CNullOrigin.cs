using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// The root cause of a C or C++ program stopping on a NULL pointer: the pointer the line read through, the line that gave it
/// NULL, and - when one of the program's own functions gave it - which return gave back NULL and why the others never ran.
/// A C++ program's nullptr is said as NULL, as the copy prints both.
/// </summary>
/// <remarks>
/// A C program that reads through NULL is stopped by Windows with an access violation at an address in the first page of
/// memory, and prints nothing. AddressSanitizer, or Axiom's crash report (<see cref="Execution.NativeCrashReport"/>), says
/// which line that was; what was NULL is read from the line: the pointers it reads through with -&gt;, a * or [ ], of those the
/// program sets or is given as a parameter. Only when that is one pointer is anything said. <see cref="BraceMissingValue"/>
/// then runs a copy of the program, built with gcc and the crash report, that prints where the NULL could have come from -
/// and what the copy printed for the pointer has to be NULL, as an address in the first page that is not NULL reads the same.
/// </remarks>
public static partial class CNullOrigin
{
    /// <summary>The words the crash's message ends with when the address it read was in the first page of memory.</summary>
    public const string NullPointerWords = "(a null pointer)";

    /// <summary>name-&gt;member, and whether the line sets the member - found-&gt;age = 31 - or calls it: found-&gt;size().</summary>
    [GeneratedRegex(@"(?<![\w.>\]$])(?<name>[A-Za-z_]\w*)\s*->\s*(?<member>[A-Za-z_]\w*)(?:(?<sets>\s*=(?!=))|(?<calls>\s*\())?")]
    private static partial Regex ReadThroughArrow();

    /// <summary>*name where the * reads through it - at the start, or after ( , = return and the like - and not a multiplication.</summary>
    [GeneratedRegex(@"(?:^|[-+*/%<>^~=(,!&|?:;{}]|\breturn\b)\s*\*\s*(?<name>[A-Za-z_]\w*)\b(?!\s*(?:->|\[|\.|\())(?<sets>\s*=(?!=))?")]
    private static partial Regex ReadThroughStar();

    /// <summary>name[...], and whether the line stores into it: marks[0] = 5.</summary>
    [GeneratedRegex(@"(?<![\w.>\]$])(?<name>[A-Za-z_]\w*)\s*\[[^\]]*\](?<sets>\s*=(?!=))?")]
    private static partial Regex ItemOf();

    private static readonly CDialect C = new();

    /// <summary>How C is written, for a copy of a program in it that prints what each condition around a line read.</summary>
    internal static BraceDialect Dialect => C;

    /// <summary>Whether a file is one of C++'s, which is followed as C is, with C++'s own way of writing functions and types.</summary>
    public static bool IsCpp(string file) => CodeLanguage.Cpp.Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a crash in the file can be followed back: a file of C or of C++.</summary>
    public static bool Follows(string file) => string.Equals(Path.GetExtension(file), ".c", StringComparison.OrdinalIgnoreCase) || IsCpp(file);

    /// <summary>How the file's language is written: C's, or C++'s.</summary>
    private static CDialect DialectOf(string file) => IsCpp(file) ? CppDialect.Instance : C;

    /// <summary>
    /// Whether the crash was a read or write through a NULL pointer: an access violation at an address in the first page of
    /// memory, as AddressSanitizer's zero-page hint or Axiom's crash report says.
    /// </summary>
    public static bool ReadsThroughNull(ParsedError error) =>
        error.LanguageId == "gcc" && error.ExceptionType is "access-violation" or "SEGV" && error.Message?.EndsWith(NullPointerWords, StringComparison.Ordinal) == true;

    /// <summary>
    /// Runs a copy of the program with the places the NULL could have come from marked, and says where it came from - or null
    /// when what was NULL is not one pointer, or the copy does not stop the same way. A cause is kept only when the last value
    /// the copy printed for the pointer was NULL.
    /// </summary>
    /// <param name="program">The file the program is built from.</param>
    /// <param name="file">The file it stopped in.</param>
    /// <param name="calledFrom">The line of the same file the function it stopped in was called from, when the report says so.</param>
    public static async Task<BraceTraced?> TraceAsync(string program, string file, string? typed, int crashLine, int? calledFrom, CancellationToken cancellationToken)
    {
        if (SourceFile.Read(file) is not { } source || Read(source, crashLine) is not var (name, doing)) return null;

        var traced = await BraceMissingValue.TraceAsync(DialectOf(file), program, source, typed, crashLine, calledFrom, doing, "NULL", name, null,
            copy => ReadsThroughNull(copy), cancellationToken);

        if (traced?.Cause is { } cause && traced.Timeline.FirstOrDefault(history => history.Name == cause.Name)?.Changes is not [.., { Value: "NULL" }])
            return traced with { Cause = null };
        return traced;
    }

    /// <summary>The change that makes the line it stopped on run only when the pointer is not NULL - or null for a line no such change suits.</summary>
    public static LocalFix? GuardFor(RootCause cause, SourceFile source, string doing) =>
        BraceMissingValue.GuardFor(DialectOf(source.Path), "c-null-guard", cause, source, doing);

    /// <summary>
    /// What was NULL on the line and what the line did with it - the one pointer it reads through with -&gt;, a * or [ ] that the
    /// function sets or is given as a parameter - or null when that is none, or more than one. An array, which is never NULL,
    /// is not one: an item of it is read through [ ] only when the name is declared as a pointer.
    /// </summary>
    public static (string Name, string Doing)? Read(SourceFile source, int crashLine)
    {
        if (source.Line(crashLine) is null) return null;

        var dialect = DialectOf(source.Path);
        var masked = dialect.Blanked(source.Lines);
        var code = new BraceCode(dialect, source.Lines, masked);
        var around = code.FunctionAround(crashLine);
        var line = masked[crashLine - 1];

        var readThrough = new List<(string Name, string Doing)>();
        foreach (Match arrow in ReadThroughArrow().Matches(line))
        {
            // A C struct's member called is a pointer to a function, read from it; a C++ class's is a method, called on it.
            var member = arrow.Groups["member"].Value;
            readThrough.Add((arrow.Groups["name"].Value,
                arrow.Groups["sets"].Success ? $"sets {member} on {{0}}"
                : arrow.Groups["calls"].Success && IsCpp(source.Path) ? $"calls {member} on {{0}}"
                : $"reads {member} from {{0}}"));
        }

        foreach (Match star in ReadThroughStar().Matches(line))
            readThrough.Add((star.Groups["name"].Value, star.Groups["sets"].Success ? "writes where {0} points" : "reads what {0} points to"));

        foreach (Match item in ItemOf().Matches(line))
        {
            var name = item.Groups["name"].Value;
            if (code.TypeOf(name, "", around).Contains('*'))
                readThrough.Add((name, item.Groups["sets"].Success ? "stores an item in {0}" : "reads an item of {0}"));
        }

        var pointers = readThrough
            .Where(each => code.LinesSetting(each.Name, around).Any() || around?.Parameters.Any(parameter => parameter.Name == each.Name) == true)
            .GroupBy(each => each.Name)
            .ToList();
        return pointers is [var only] ? only.First() : null;
    }

    /// <summary>
    /// How C writes what following a NULL needs: its functions, what sets a variable, and a line printed to standard error -
    /// and the base of how C++ writes them, for what C++ shares with C (<see cref="CppDialect"/>).
    /// </summary>
    internal partial class CDialect : BraceDialect
    {
        /// <summary>A function's header: its type, its name and its parameters, with its { on the line or the next - int *find(struct node *head, int id) {.</summary>
        [GeneratedRegex(@"^(?!\s*(?:return|else|case|goto|do|typedef)\b)\s*(?:(?:static|inline|extern|const|unsigned|signed|long|short|struct|enum|union|volatile|_Noreturn)\s+)*[A-Za-z_]\w*[\s*]+(?<name>[A-Za-z_]\w*)\s*\((?<parameters>[^()]*)\)\s*\{?\s*$")]
        private static partial Regex FunctionHeader();

        /// <summary>A return and the like, a block's first line, and a declaration, whose name the lines after it use.</summary>
        [GeneratedRegex(@"^\s*(?:return|break|continue|goto|if|else|for|while|do|switch|case|default|typedef)\b|^\s*(?:(?:const|static|volatile|register|unsigned|signed|struct|enum|union|long|short|extern)\s+)*[A-Za-z_]\w*[\s*]+[A-Za-z_]\w*\s*(?:=|;|\[|,)")]
        private static partial Regex NotToSkip();

        /// <summary>
        /// A line that gives a name a value and holds nothing else - int total = 0;, struct node *found = find(list, 2);,
        /// total += mark;, count++; - with the type it is declared with, when it is.
        /// </summary>
        [GeneratedRegex(@"^(?!\s*(?:if|else|for|while|do|return|case|switch|goto|break|continue|default|typedef)\b)\s*(?:(?<type>(?:(?:const|static|volatile|register|unsigned|signed|struct|enum|union|long|short)\s+)*[A-Za-z_]\w*(?:\s*\*+\s*|\s+))(?=[A-Za-z_]))?(?<name>[A-Za-z_]\w*)\s*(?:[-+*/%&|^]|<<|>>)?=(?!=)[^;]*;\s*$|^\s*(?<name>[A-Za-z_]\w*)\s*(?:\+\+|--)\s*;\s*$|^\s*(?:\+\+|--)\s*(?<name>[A-Za-z_]\w*)\s*;\s*$")]
        private static partial Regex SetsAny();

        /// <summary>A call of the C library documented as giving back NULL, with a cast in front of it or not: (char *)malloc(size).</summary>
        [GeneratedRegex(@"^(?:\([^()]*\)\s*)?(?<function>fopen|malloc|calloc|realloc|strchr|strrchr|memchr|strstr|strpbrk|getenv|bsearch|strtok|fgets)\s*\(")]
        private static partial Regex DocumentedToGiveNull();

        /// <summary>A parameter: its type and name, and the [ ] of one written as an array, which C passes as a pointer.</summary>
        [GeneratedRegex(@"^(?<type>.*?[\s*])(?<name>[A-Za-z_]\w*)\s*(?<array>(?:\[[^\]]*\]\s*)*)$")]
        private static partial Regex Parameter();

        public override string ErrorName => OperatingSystem.IsWindows() ? "access violation" : "segmentation fault";

        public override Regex SetsAnyName => SetsAny();

        public override IReadOnlyList<string> MissingWords { get; } = ["NULL"];

        public override string SomethingThere => "an address";

        /// <summary>A C function that reaches its end without a return gives back no value its caller may use - not NULL.</summary>
        public override string? ReachingTheEndGives => null;

        public override bool StatementsEndInSemicolons => true;

        public override Regex NotAStatementToSkip => NotToSkip();

        public override string GuardOpening(string name) => $"if ({name} != NULL) {{";

        public override bool BuildsTheCopyWithACrashReport => true;

        public override IEnumerable<BraceFunction> Functions(IReadOnlyList<string> masked)
        {
            for (var index = 0; index < masked.Count; index++)
            {
                if (FunctionHeader().Match(masked[index]) is not { Success: true } header ||
                    header.Groups["name"].Value is "if" or "for" or "while" or "switch" or "return" or "sizeof") continue;
                if (Brackets.BlockEnd(masked, index) is not { } end) continue;
                yield return new BraceFunction(header.Groups["name"].Value, index + 1, end + 1, Parameters(header.Groups["parameters"].Value));
            }
        }

        /// <summary>name = ...; or a declaration giving it a value, struct node *name = ...; - not return name = ...;, whose print would never run.</summary>
        public override Regex Sets(string name) =>
            new($@"^(?!\s*(?:return|case|goto|if|for|while|do|switch)\b)\s*(?:(?:(?:const|static|volatile|register|unsigned|signed|struct|enum|union|long|short)\s+)*[A-Za-z_]\w*(?:\s*\*+\s*|\s+))?{Regex.Escape(name)}\s*=(?!=)\s*(?<right>[^;]*[^;\s])\s*;\s*$");

        /// <summary>A declaration of the name alone, with no value - struct node *found; - and the type it declares it with.</summary>
        public override string? DeclaredType(string masked, string name) =>
            Regex.Match(masked, $@"^\s*(?<type>(?:(?:const|static|volatile|register|unsigned|signed|struct|enum|union|long|short)\s+)*[A-Za-z_]\w*(?:\s*\*+\s*|\s+)){Regex.Escape(name)}\s*;\s*$")
                is { Success: true } declared && declared.Groups["type"].Value.Trim() is var type && type is not ("return" or "goto" or "case")
                ? type
                : null;

        /// <summary>&amp;name given to a call - read_member(file, &amp;found) - which may set the pointer through it; not &amp;name-&gt;age or &amp;name[0].</summary>
        public override Regex? FilledIn(string name) => new($@"(?<![\w&])&\s*{Regex.Escape(name)}\b(?!\s*(?:->|\[|\.))");

        /// <summary>Printed to standard error, a piece at a time, by Axiom's own function the copy declares on its first line.</summary>
        public override string Print(string expression) => $"axiom_say({expression}, (const char *)0);";

        /// <summary>C has no + for text: each piece is given to the function that prints them, in turn.</summary>
        public override string Joining => ", ";

        public override string MissingOrValue(string name) => $"(({name}) == 0 ? \"NULL\" : \"value\")";

        public override bool Shows(string type) => ShowingFunction(type) is not null;

        /// <summary>
        /// The value as text, by a function of Axiom's for its type: a whole number, a number with a point, a letter in quotes,
        /// true or false, text in quotes, or an address - NULL when it is one. A struct, or a type the file names for itself,
        /// is not shown.
        /// </summary>
        public override string Shown(string type, string name) => ShowingFunction(type) switch
        {
            "axiom_text" => $"axiom_text({name})",
            "axiom_address" => $"axiom_address((const void *)({name}))",
            "axiom_real" => $"axiom_real((double)({name}))",
            "axiom_count" => $"axiom_count((unsigned long long)({name}))",
            "axiom_whole" => $"axiom_whole((long long)({name}))",
            "axiom_letter" => $"axiom_letter((int)({name}))",
            "axiom_truth" => $"axiom_truth((int)({name}))",
            _ => "\"(not shown)\"",
        };

        /// <summary>
        /// Axiom's functions, declared before the program's first line so every line can use them, then a #line that gives the
        /// program's first line its own number again - so no line of the copy moves. Declared, not defined: the headers they
        /// need are put after the program's last line, so nothing the program defines before its own headers is changed.
        /// </summary>
        public override string BeforeTheFirstLine =>
            "static void axiom_say(const char *axiom_first, ...); static const char *axiom_whole(long long axiom_number); " +
            "static const char *axiom_count(unsigned long long axiom_number); static const char *axiom_real(double axiom_number); " +
            "static const char *axiom_letter(int axiom_code); static const char *axiom_truth(int axiom_holds); " +
            "static const char *axiom_text(const char *axiom_words); static const char *axiom_address(const void *axiom_pointer);\n#line 1\n";

        /// <summary>Axiom's functions themselves, on lines of their own after the program's last line of code.</summary>
        public override IEnumerable<(int Line, string Added)> Additions(IReadOnlyList<string> masked)
        {
            var last = Enumerable.Range(0, masked.Count).LastOrDefault(index => masked[index].Trim().Length > 0, -1);
            if (last >= 0) yield return (last + 1, "\n" + Helpers);
        }

        /// <summary>
        /// What prints a line and writes each kind of value. Whole numbers are written digit by digit, as not every C library's
        /// printf takes %lld; text is cut after 90 characters and its line ends are written as \n, so a value never spreads over
        /// two lines; up to 16 values are written into rooms of their own, enough for every parameter of one call.
        /// </summary>
        private const string Helpers = """
            #include <stdio.h>
            #include <stdarg.h>
            static char axiom_rooms[16][100];
            static int axiom_next_room;
            static char *axiom_room(void)
            {
                axiom_next_room = (axiom_next_room + 1) % 16;
                return axiom_rooms[axiom_next_room];
            }
            static void axiom_say(const char *axiom_first, ...)
            {
                va_list axiom_rest;
                const char *axiom_piece = axiom_first;
                va_start(axiom_rest, axiom_first);
                while (axiom_piece != 0)
                {
                    fputs(axiom_piece, stderr);
                    axiom_piece = va_arg(axiom_rest, const char *);
                }
                va_end(axiom_rest);
                fputc('\n', stderr);
                fflush(stderr);
            }
            static const char *axiom_count(unsigned long long axiom_number)
            {
                char axiom_backwards[24];
                int axiom_length = 0;
                int axiom_at = 0;
                char *axiom_written = axiom_room();
                do
                {
                    axiom_backwards[axiom_length++] = (char)('0' + (int)(axiom_number % 10));
                    axiom_number /= 10;
                } while (axiom_number > 0);
                while (axiom_length > 0) axiom_written[axiom_at++] = axiom_backwards[--axiom_length];
                axiom_written[axiom_at] = '\0';
                return axiom_written;
            }
            static const char *axiom_whole(long long axiom_number)
            {
                const char *axiom_digits;
                char *axiom_written;
                int axiom_at = 0;
                if (axiom_number >= 0) return axiom_count((unsigned long long)axiom_number);
                axiom_digits = axiom_count(0ULL - (unsigned long long)axiom_number);
                axiom_written = axiom_room();
                axiom_written[0] = '-';
                while (axiom_digits[axiom_at] != '\0')
                {
                    axiom_written[axiom_at + 1] = axiom_digits[axiom_at];
                    axiom_at++;
                }
                axiom_written[axiom_at + 1] = '\0';
                return axiom_written;
            }
            static const char *axiom_real(double axiom_number)
            {
                char *axiom_written = axiom_room();
                sprintf(axiom_written, "%.15g", axiom_number);
                return axiom_written;
            }
            static const char *axiom_letter(int axiom_code)
            {
                char *axiom_written;
                if (axiom_code < 32 || axiom_code > 126 || axiom_code == '\'' || axiom_code == '\\') return axiom_whole(axiom_code);
                axiom_written = axiom_room();
                axiom_written[0] = '\'';
                axiom_written[1] = (char)axiom_code;
                axiom_written[2] = '\'';
                axiom_written[3] = '\0';
                return axiom_written;
            }
            static const char *axiom_truth(int axiom_holds)
            {
                return axiom_holds ? "true" : "false";
            }
            static const char *axiom_text(const char *axiom_words)
            {
                char *axiom_written;
                int axiom_read = 0;
                int axiom_at = 1;
                if (axiom_words == 0) return "NULL";
                axiom_written = axiom_room();
                axiom_written[0] = '"';
                while (axiom_words[axiom_read] != '\0' && axiom_at < 90)
                {
                    char axiom_letter_read = axiom_words[axiom_read++];
                    if (axiom_letter_read == '\n' || axiom_letter_read == '\r' || axiom_letter_read == '\t' || axiom_letter_read == '"' || axiom_letter_read == '\\')
                    {
                        axiom_written[axiom_at++] = '\\';
                        axiom_written[axiom_at++] = axiom_letter_read == '\n' ? 'n' : axiom_letter_read == '\r' ? 'r' : axiom_letter_read == '\t' ? 't' : axiom_letter_read;
                    }
                    else axiom_written[axiom_at++] = axiom_letter_read;
                }
                if (axiom_words[axiom_read] != '\0')
                {
                    axiom_written[axiom_at++] = '.';
                    axiom_written[axiom_at++] = '.';
                    axiom_written[axiom_at++] = '.';
                }
                axiom_written[axiom_at++] = '"';
                axiom_written[axiom_at] = '\0';
                return axiom_written;
            }
            static const char *axiom_address(const void *axiom_pointer)
            {
                static const char axiom_hex_digits[] = "0123456789abcdef";
                unsigned long long axiom_number = (unsigned long long)(size_t)axiom_pointer;
                char axiom_backwards[24];
                int axiom_length = 0;
                int axiom_at = 2;
                char *axiom_written;
                if (axiom_pointer == 0) return "NULL";
                axiom_written = axiom_room();
                axiom_written[0] = '0';
                axiom_written[1] = 'x';
                do
                {
                    axiom_backwards[axiom_length++] = axiom_hex_digits[axiom_number % 16];
                    axiom_number /= 16;
                } while (axiom_number > 0);
                while (axiom_length > 0) axiom_written[axiom_at++] = axiom_backwards[--axiom_length];
                axiom_written[axiom_at] = '\0';
                return axiom_written;
            }
            """;

        /// <summary>
        /// The C library calls documented as giving back NULL - in the C standard's own words, a null pointer - and when: fopen
        /// when it cannot open the file, malloc, calloc and realloc when the memory cannot be given, strchr, strrchr and memchr
        /// when the character is not there, strstr and strpbrk when what is looked for is not there, getenv for a name it does
        /// not have, bsearch when nothing matches, strtok when no pieces are left, fgets at the end of the file or on an error.
        /// </summary>
        public override Documented? Library(string right, BraceCode code)
        {
            if (DocumentedToGiveNull().Match(right) is not { Success: true } call) return null;

            var function = call.Groups["function"].Value;
            return function switch
            {
                "fopen" => new Documented("fopen gives back NULL when it cannot open the file.",
                    "Decide what the program should do when the file cannot be opened, and {check}."),
                "malloc" or "calloc" or "realloc" => new Documented($"{function} gives back NULL when the memory asked for cannot be given.",
                    "Decide what the program should do when there is no memory to be had, and {check}."),
                "strchr" or "strrchr" or "memchr" => new Documented($"{function} gives back NULL when the character it looks for is not there.",
                    "Decide what the program should do when the character is not found, and {check}."),
                "strstr" => new Documented("strstr gives back NULL when the text it looks for is not there.",
                    "Decide what the program should do when the text is not found, and {check}."),
                "strpbrk" => new Documented("strpbrk gives back NULL when none of the characters it looks for is there.",
                    "Decide what the program should do when none of them is found, and {check}."),
                "getenv" => new Documented("getenv gives back NULL when there is no environment variable of that name.",
                    "Decide what the program should do when the variable is not set, and {check}."),
                "bsearch" => new Documented("bsearch gives back NULL when no item matches.",
                    "Decide what the program should do when nothing matches, and {check}."),
                "strtok" => new Documented("strtok gives back NULL when no pieces are left.",
                    "Decide what the program should do when there are no more pieces, and {check}."),
                _ => new Documented("fgets gives back NULL at the end of the file, when nothing more was read, or when reading went wrong.",
                    "Decide what the program should do at the end of the file, and {check}."),
            };
        }

        /// <summary>
        /// The function writing a value of the type as text, for the type with its const and the like taken off - or null for a
        /// struct, or a type the file names for itself, which Axiom cannot write.
        /// </summary>
        private static string? ShowingFunction(string type)
        {
            var plain = Regex.Replace(type, @"\b(?:const|volatile|static|register|extern|restrict|inline)\b", " ");
            plain = Regex.Replace(Regex.Replace(plain, @"\s+", " ").Trim(), @"\s*\*\s*", "*");

            if (plain.EndsWith('*')) return plain == "char*" ? "axiom_text" : plain.Contains('(') ? null : "axiom_address";
            if (plain == "char") return "axiom_letter";
            if (plain is "bool" or "_Bool") return "axiom_truth";
            if (plain is "float" or "double" or "long double") return "axiom_real";
            if (Regex.IsMatch(plain, @"^(?:unsigned(?: (?:char|short|int|long|long long|short int|long int|long long int))?|size_t|uint(?:8|16|32|64|ptr|max)_t|uint_(?:least|fast)(?:8|16|32|64)_t)$"))
                return "axiom_count";
            if (Regex.IsMatch(plain, @"^(?:(?:signed )?(?:char|short|int|long|long long|short int|long int|long long int)|signed|ssize_t|ptrdiff_t|intptr_t|intmax_t|int(?:8|16|32|64)_t|int_(?:least|fast)(?:8|16|32|64)_t|time_t|clock_t|enum \w+)$"))
                return "axiom_whole";
            return null;
        }

        /// <summary>
        /// Each parameter's type and name - one written as an array taken as the pointer C passes. All of them or none: a
        /// parameter this cannot read would put every one after it at the wrong place among the call's arguments.
        /// </summary>
        private static List<(string Type, string Name)> Parameters(string parameters)
        {
            var read = new List<(string Type, string Name)>();
            foreach (var parameter in parameters.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (parameter is "void" or "...") continue;
                if (Parameter().Match(parameter) is not { Success: true } match) return [];

                var type = match.Groups["type"].Value.Trim();
                read.Add((match.Groups["array"].Length > 0 ? type + " *" : type, match.Groups["name"].Value));
            }

            return read;
        }
    }
}
