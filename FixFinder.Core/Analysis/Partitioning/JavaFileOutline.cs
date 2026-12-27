using System.Text;

namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>Where a part of a file starts and ends, and the classes open at each end, by their place among the file's classes.</summary>
/// <param name="Number">Which part it is, from 1.</param>
/// <param name="FirstLine">The file's line the part starts on.</param>
/// <param name="LastLine">The file's line the part ends on.</param>
/// <param name="Characters">How many characters its lines hold, their line endings left out.</param>
/// <param name="OpenAtStart">The classes whose bodies are open where the part starts, outermost first.</param>
/// <param name="OpenAtEnd">The classes whose bodies are still open where it ends, outermost first.</param>
public sealed record PartPlan(int Number, int FirstLine, int LastLine, long Characters, IReadOnlyList<int> OpenAtStart, IReadOnlyList<int> OpenAtEnd)
{
    public int LineCount => LastLine - FirstLine + 1;
}

/// <summary>
/// A Java file read once, from start to end, a line at a time - never held whole - for what its parts need: every class's
/// declaration, fields and methods, the package and imports, and where the file is cut into parts, each of whole members.
/// </summary>
public sealed class JavaFileOutline
{
    /// <summary>A file of more lines than this cannot be read: a line's number is a whole number of 32 bits throughout Axiom.</summary>
    public const long MostLines = int.MaxValue - 1;

    public required string File { get; init; }

    /// <summary>The file's size in bytes, as it was when it was read.</summary>
    public required long Bytes { get; init; }

    /// <summary>When the file was last written, as it was when it was read.</summary>
    public required DateTime LastWritten { get; init; }

    /// <summary>How many lines it has.</summary>
    public required int Lines { get; init; }

    public required IReadOnlyList<JavaClassOutline> Classes { get; init; }

    /// <summary>The package and imports, on one line.</summary>
    public required string Prologue { get; init; }

    /// <summary>Whether the package and imports were longer than Axiom keeps.</summary>
    public required bool PrologueCut { get; init; }

    /// <summary>Where the file is cut, in order.</summary>
    public required IReadOnlyList<PartPlan> Parts { get; init; }

    /// <summary>Whether the file ended with a comment, a text block or a brace still open - Java's parser says what is wrong there, in the last part.</summary>
    public required bool EndedOpen { get; init; }

    private ILookup<string, JavaClassOutline>? _classesByName;

    /// <summary>
    /// Whether the method of a key - "Shop.perBox/0" - is the one method a call by its name and number of arguments runs:
    /// the class's own name is that of one class of the file only, whose body closed, and the class writes no other method
    /// of the name with as many parameters, nor one of the name taking a variable number of arguments. Anything less, and a
    /// call by that name could run another method than the one the key was offered for.
    /// </summary>
    public bool MethodWrittenOnce(string key) =>
        ClassesNamed(key) is [{ OverloadsNotToldApart: { } notToldApart }] && !CouldBeTakenForAnother(notToldApart, key);

    /// <summary>
    /// Whether a call by the name and number of arguments of a key could run a method of the file other than one a part
    /// holds: a class of the key's own name writes the name more than once with as many parameters, or with a variable
    /// number, or its body never closed. A part's reading does not take such a call to run the one method it holds.
    /// </summary>
    public bool MayRunAnotherMethod(string key) =>
        ClassesNamed(key).Any(declared => declared.OverloadsNotToldApart is not { } notToldApart || CouldBeTakenForAnother(notToldApart, key));

    private List<JavaClassOutline> ClassesNamed(string key)
    {
        _classesByName ??= Classes.ToLookup(declared => declared.Name, StringComparer.Ordinal);
        return _classesByName[Checks.MethodsElsewhere.ClassOfKey(key)].ToList();
    }

    private static bool CouldBeTakenForAnother(IReadOnlySet<string> notToldApart, string key) =>
        notToldApart.Contains(Checks.MethodsElsewhere.MethodAndArgumentsOfKey(key)) || notToldApart.Contains($"{Checks.MethodsElsewhere.MethodOfKey(key)}/*");

    /// <summary>
    /// Reads the file a line at a time and plans its parts: each ends after the member that takes it to
    /// <paramref name="linesPerPart"/> lines or <paramref name="charactersPerPart"/> characters, whichever comes first - or,
    /// if no member ends for twice that, wherever the file can be cut between two members at all.
    /// </summary>
    public static async Task<JavaFileOutline> ReadAsync(string file, int linesPerPart, long charactersPerPart, CancellationToken stop,
        Action<long, long>? bytesRead = null)
    {
        var info = new FileInfo(file);
        var size = info.Length;
        var lastWritten = info.LastWriteTimeUtc;
        var members = new JavaMemberReader();
        var parts = new List<PartPlan>();
        var partFirstLine = 1;
        long partCharacters = 0;
        IReadOnlyList<int> openAtPartStart = [];
        var lastReported = DateTime.UtcNow;

        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 20);

        while (await reader.ReadLineAsync(stop) is { } line)
        {
            if (members.LinesRead >= MostLines)
                throw new InvalidDataException($"{Path.GetFileName(file)} has more than {MostLines:N0} lines, the most a line's number can be in Axiom.");

            members.Read(line);
            partCharacters += line.Length;
            var partLines = members.LinesRead - partFirstLine + 1;
            var fullEnough = partLines >= linesPerPart || partCharacters >= charactersPerPart;
            var overFull = partLines >= 2L * linesPerPart || partCharacters >= 2 * charactersPerPart;

            if (fullEnough && members.EndsAMember || overFull && members.CanCutHere)
            {
                var openAtEnd = members.OpenClasses();
                parts.Add(new PartPlan(parts.Count + 1, partFirstLine, members.LinesRead, partCharacters, openAtPartStart, openAtEnd));
                partFirstLine = members.LinesRead + 1;
                partCharacters = 0;
                openAtPartStart = openAtEnd;
            }

            if (bytesRead is not null && (DateTime.UtcNow - lastReported).TotalSeconds >= 1)
            {
                lastReported = DateTime.UtcNow;
                bytesRead(stream.Position, size);
            }
        }

        if (members.LinesRead >= partFirstLine)
            parts.Add(new PartPlan(parts.Count + 1, partFirstLine, members.LinesRead, partCharacters, openAtPartStart, members.OpenClasses()));

        return new JavaFileOutline
        {
            File = Path.GetFullPath(file),
            Bytes = size,
            LastWritten = lastWritten,
            Lines = members.LinesRead,
            Classes = members.Classes,
            Prologue = members.Prologue,
            PrologueLine = members.PrologueLine,
            PrologueCut = members.PrologueCut,
            Parts = parts,
            EndedOpen = !members.CanCutHere || members.BracesOpen > 0,
        };
    }

    /// <summary>The line the package and imports start on.</summary>
    public required int PrologueLine { get; init; }

    /// <summary>
    /// The line Axiom writes before a part's own lines: the package and imports, then each class open where the part starts -
    /// its declaration, and its fields declared outside the part - with where each piece starts on it and the file's line it
    /// is written on; or null for the file's first part, which starts with them.
    /// </summary>
    public (string? Header, IReadOnlyList<HeaderPlace> Places) HeaderOf(PartPlan part)
    {
        if (part.FirstLine == 1) return (null, []);

        var header = new StringBuilder();
        var places = new List<HeaderPlace>();

        void Add(string piece, int fileLine, bool isClass)
        {
            if (header.Length > 0) header.Append(' ');
            places.Add(new HeaderPlace(header.Length + 1, fileLine, isClass));
            header.Append(piece);
        }

        if (Prologue.Length > 0) Add(Prologue, PrologueLine, false);
        foreach (var classIndex in part.OpenAtStart)
        {
            var open = Classes[classIndex];

            // A part never starts among an enum's constants, so one that starts inside an enum starts after them, and Java
            // reads an enum's other members only after a ; says its constants have ended.
            Add(open.IsEnum ? open.Declaration + " ;" : open.Declaration, open.DeclaredOn, true);
            foreach (var field in open.Fields.Where(field => field.Line < part.FirstLine || field.Line > part.LastLine))
                Add(field.Text, field.Line, false);
        }

        return header.Length == 0 ? (null, []) : (header.ToString(), places);
    }
}
