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

/// <summary>A class of a file read in parts, as the outline of the whole file has it.</summary>
public interface IClassOutline
{
    /// <summary>Its name.</summary>
    string Name { get; }

    /// <summary>The file's line it is declared on.</summary>
    int DeclaredOn { get; }

    /// <summary>How many methods it has over the whole file, counted as <see cref="Checks.ClassTooBig"/> counts them.</summary>
    int Methods { get; }
}

/// <summary>
/// A file read once, from start to end, a line at a time - never held whole - for what its parts need: where it is cut into
/// parts, what each part has to be told of the rest, and how many methods each class has over the whole file. Each language
/// read in parts has an outline of its own, as each says in its own way where a class or a function ends.
/// </summary>
public abstract class FileOutline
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

    /// <summary>Where the file is cut, in order.</summary>
    public required IReadOnlyList<PartPlan> Parts { get; init; }

    /// <summary>Whether the file ended with something still open - a brace, a comment, a text - which its language's parser says in the last part.</summary>
    public required bool EndedOpen { get; init; }

    /// <summary>Every class of the file whose members a part can be cut between.</summary>
    public abstract IReadOnlyList<IClassOutline> ClassesDeclared { get; }

    /// <summary>The lines Axiom writes before a part's own: the file's imports, and each class open where the part starts.</summary>
    protected abstract IReadOnlyList<WrittenLine> HeaderOf(PartPlan part);

    /// <summary>The lines Axiom writes after a part's own.</summary>
    protected abstract IReadOnlyList<WrittenLine> FooterOf(PartPlan part);

    /// <summary>
    /// Whether the file may write the function a key names, so a call by it is worth keeping for the parts to be read again:
    /// always so in a language whose outline does not hold the name of everything it calls.
    /// </summary>
    public virtual bool MayWrite(string key) => true;

    /// <summary>Whether the function a key names is, for what the outline knows, written in the file, so that what it does is no secret.</summary>
    public virtual bool MayHold(string key) => MayWrite(key);

    /// <summary>The cases of each enum the file declares, by the enum's name, for a language whose outline keeps them.</summary>
    public virtual IReadOnlyDictionary<string, IReadOnlyList<string>> EnumCases => new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>
    /// Whether the function of a key - "Shop.perBox/0" - is the one a call by its name runs, wherever in the file the call is.
    /// Anything less, and a call by that name could run another than the one the key was offered for.
    /// </summary>
    public abstract bool MethodWrittenOnce(string key);

    /// <summary>Whether the file itself, outside every class and function, is known to give a name a value somewhere.</summary>
    public virtual bool GivesAValueTo(string name) => false;

    /// <summary>
    /// Whether a call by a key could run a function of the file other than one a part holds, as the file gives the name more
    /// than one meaning. A part's reading does not take such a call to run the one function it holds.
    /// </summary>
    public abstract bool MayRunAnotherMethod(string key);

    /// <summary>
    /// Whether the function of a key is known never to come back to what calls it, as it always raises: a part that calls it
    /// and does not hold it must not be read as going on past the call.
    /// </summary>
    public virtual bool NeverComesBack(string key) => false;

    /// <summary>A part as it is read: its own lines, with what Axiom writes before and after them.</summary>
    public FilePart PartOf(PartPlan plan, IReadOnlyList<string> ownLines) =>
        new(plan.Number, File, plan.FirstLine, ownLines, HeaderOf(plan), FooterOf(plan));

    /// <summary>A file's size and time as they were when it was read.</summary>
    protected sealed record FileRead(string File, long Bytes, DateTime LastWritten);

    /// <summary>Hands each line of a file to <paramref name="eachLine"/>, saying about once a second how many of its bytes have been read.</summary>
    protected static async Task<FileRead> ReadLinesAsync(string file, Action<string> eachLine, CancellationToken stop, Action<long, long>? bytesRead)
    {
        var info = new FileInfo(file);
        var read = new FileRead(Path.GetFullPath(file), info.Length, info.LastWriteTimeUtc);
        var lastReported = DateTime.UtcNow;
        long lines = 0;

        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 20);

        while (await reader.ReadLineAsync(stop) is { } line)
        {
            if (++lines > MostLines)
                throw new InvalidDataException($"{Path.GetFileName(file)} has more than {MostLines:N0} lines, the most a line's number can be in Axiom.");

            eachLine(line);
            if (bytesRead is not null && (DateTime.UtcNow - lastReported).TotalSeconds >= 1)
            {
                lastReported = DateTime.UtcNow;
                bytesRead(stream.Position, read.Bytes);
            }
        }

        return read;
    }

    /// <summary>
    /// Plans a file's parts as its lines are read: each ends after the member that takes it to <paramref name="linesPerPart"/>
    /// lines or <paramref name="charactersPerPart"/> characters, whichever comes first - or, if no member ends for twice that,
    /// wherever the file can be cut between two members at all.
    /// </summary>
    protected sealed class PartPlanner(int linesPerPart, long charactersPerPart)
    {
        private readonly List<PartPlan> _parts = [];
        private int _firstLine = 1;
        private long _charactersBefore;
        private IReadOnlyList<int> _openAtStart = [];

        /// <summary>The file can be cut after a line: ends the part there when it holds enough.</summary>
        /// <param name="line">The line the cut would fall after.</param>
        /// <param name="charactersUpToIt">How many characters the file holds up to its end.</param>
        /// <param name="afterAMember">Whether a member ended there, where a cut is best made.</param>
        /// <param name="openThere">The classes open there, asked for only when the cut is made.</param>
        public void CanCutAfter(int line, long charactersUpToIt, bool afterAMember, Func<IReadOnlyList<int>> openThere)
        {
            var lines = line - _firstLine + 1;
            if (lines <= 0) return;

            var characters = charactersUpToIt - _charactersBefore;
            var fullEnough = lines >= linesPerPart || characters >= charactersPerPart;
            var overFull = lines >= 2L * linesPerPart || characters >= 2 * charactersPerPart;
            if (!(fullEnough && afterAMember || overFull)) return;

            var open = openThere();
            _parts.Add(new PartPlan(_parts.Count + 1, _firstLine, line, characters, _openAtStart, open));
            _firstLine = line + 1;
            _charactersBefore = charactersUpToIt;
            _openAtStart = open;
        }

        /// <summary>The parts planned, with the lines past the last cut, if any, as the last of them.</summary>
        public IReadOnlyList<PartPlan> Finished(int lastLine, long characters, IReadOnlyList<int> openAtTheEnd)
        {
            if (lastLine >= _firstLine)
                _parts.Add(new PartPlan(_parts.Count + 1, _firstLine, lastLine, characters - _charactersBefore, _openAtStart, openAtTheEnd));
            return _parts;
        }
    }
}
