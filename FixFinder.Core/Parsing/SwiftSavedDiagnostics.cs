using System.Text;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Parsing;

/// <summary>
/// Reads the file swiftc saves what it says in (-serialize-diagnostics), for the changes it suggests: they are whole only there. Printed,
/// what a change takes away is not shown at all, and what it puts in stands under the line with nothing to say where.
/// </summary>
/// <remarks>
/// The file is LLVM's bitstream, the one clang saves its messages in too: records of numbers of any width, grouped in blocks, most of them
/// written in an abbreviation the file itself defines. A block of its own holds each message, with its notes in blocks inside it.
/// </remarks>
public static class SwiftSavedDiagnostics
{
    /// <summary>One message: where it is, what it says, the edits it suggests, and the notes under it with theirs.</summary>
    internal sealed record Saved(string File, int Line, int Column, string Message, IReadOnlyList<SuggestedEdit> Edits, IReadOnlyList<Saved> Notes);

    private const int BlockInfo = 0, MessageBlock = 9;

    private const int MessageRecord = 2, FileRecord = 6, EditRecord = 7;

    private const long MostRead = 32L * 1024 * 1024;

    /// <summary>The errors of a build with the changes swiftc suggested for each, read from what the build saved.</summary>
    public static IReadOnlyList<ParsedError> Placed(IReadOnlyList<ParsedError> errors, TargetSpec build)
    {
        if (!errors.Any(error => error.LanguageId == "swift" && error.CulpritFrame?.Line is not null)) return errors;

        var saved = SwiftBuild.SavedBy(build).SelectMany(Read).ToList();
        return saved.Count == 0 ? errors : [.. errors.Select(error => WithChanges(error, saved))];
    }

    private static ParsedError WithChanges(ParsedError error, IReadOnlyList<Saved> saved)
    {
        if (error.LanguageId != "swift" || error.CulpritFrame is not { File: { } file, Line: { } line } frame) return error;

        var message = (error.Message ?? "").Split('\n')[0];
        var said = saved.FirstOrDefault(each => each.Line == line && each.Column == frame.Column && IsSameFile(each.File, file) && message.StartsWith(each.Message.Split('\n')[0], StringComparison.Ordinal));
        if (said is null) return error;

        var changes = ChangesOf(said).ToList();
        return changes.Count == 0 ? error : new ParsedError
        {
            LanguageId = error.LanguageId,
            Confidence = error.Confidence,
            RawText = error.RawText,
            FirstLineSequence = error.FirstLineSequence,
            ExceptionType = error.ExceptionType,
            ErrorCode = error.ErrorCode,
            Message = error.Message,
            Frames = error.Frames,
            CulpritFrame = error.CulpritFrame,
            Causes = error.Causes,
            Suggestions = changes,
        };
    }

    /// <summary>The change a message itself makes, and then the one each note under it offers, which is one way of several.</summary>
    private static IEnumerable<SuggestedChange> ChangesOf(Saved said)
    {
        static bool HasABlank(Saved each) => each.Edits.Any(edit => edit.Replacement.Contains("<#", StringComparison.Ordinal));

        if (said.Edits.Count > 0) yield return new SuggestedChange(said.Message, HasABlank(said) ? SuggestionCertainty.HasPlaceholders : SuggestionCertainty.Certain, said.Edits);

        foreach (var note in said.Notes.Where(note => note.Edits.Count > 0))
            yield return new SuggestedChange(note.Message, HasABlank(note) ? SuggestionCertainty.HasPlaceholders : SuggestionCertainty.Possible, note.Edits);
    }

    private static bool IsSameFile(string one, string other) =>
        Path.GetFileName(one).Equals(Path.GetFileName(other), StringComparison.OrdinalIgnoreCase) &&
        (!Path.IsPathRooted(one) || !Path.IsPathRooted(other) || Path.GetFullPath(one).Equals(Path.GetFullPath(other), StringComparison.OrdinalIgnoreCase));

    /// <summary>The messages a file holds, or none when it is not one that can be read.</summary>
    internal static IReadOnlyList<Saved> Read(string path)
    {
        try
        {
            return new FileInfo(path) is { Exists: true, Length: > 4 and < MostRead } ? Read(File.ReadAllBytes(path)) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            return [];
        }
    }

    private static IReadOnlyList<Saved> Read(byte[] bytes)
    {
        if (!bytes.AsSpan(0, 4).SequenceEqual("DIAG"u8)) return [];

        var files = new Dictionary<long, string>();
        return [.. new Bitstream(bytes).Blocks().SelectMany(top => top.Blocks.Prepend(top)).Where(block => block.Id == MessageBlock).Select(block => MessageOf(block, files)).OfType<Saved>()];
    }

    private static Saved? MessageOf(Block block, Dictionary<long, string> files)
    {
        foreach (var named in block.Records.Where(record => record.Code == FileRecord)) files[named.Values[0]] = named.Text;
        if (block.Records.Find(record => record.Code == MessageRecord) is not { } said) return null;

        string FileOf(long id) => files.GetValueOrDefault(id, "");

        var edits = block.Records.Where(record => record.Code == EditRecord)
            .Select(edit => new SuggestedEdit(FileOf(edit.Values[0]), (int)edit.Values[1], (int)edit.Values[2], (int)edit.Values[5], (int)edit.Values[6], edit.Text)).ToList();

        return new Saved(FileOf(said.Values[1]), (int)said.Values[2], (int)said.Values[3], said.Text, edits,
            [.. block.Blocks.Where(inner => inner.Id == MessageBlock).Select(inner => MessageOf(inner, files)).OfType<Saved>()]);
    }

    /// <summary>A record: what kind it is, its numbers, and the text it ends with.</summary>
    private sealed record Record(long Code, IReadOnlyList<long> Values, string Text);

    private sealed record Block(long Id, List<Record> Records, List<Block> Blocks);

    private enum Form
    {
        Literal,
        Fixed,
        Variable,
        Array,
        Letter,
        Bytes,
    }

    /// <summary>One part of an abbreviation: how the next value is written, and how wide it is - or, for a literal, the value itself.</summary>
    private readonly record struct Part(Form Form, long Width);

    /// <summary>LLVM's bitstream: numbers of any width, one after another from the lowest bit of each byte.</summary>
    private sealed class Bitstream(byte[] bytes)
    {
        private const string Letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._";

        private const int EndBlock = 0, EnterBlock = 1, DefineAbbreviation = 2, Unabbreviated = 3;

        private const int DeepestBlock = 64;

        private long _at = 32;

        private long End => bytes.Length * 8L;

        private readonly Dictionary<long, List<List<Part>>> _abbreviationsOf = [];

        public List<Block> Blocks() => BlockOf(-1, width: 2, depth: 0).Blocks;

        private long Take(int width)
        {
            if (width is < 0 or > 64 || _at + width > End) throw new InvalidDataException();

            ulong value = 0;
            for (var taken = 0; taken < width;)
            {
                var (from, count) = ((int)(_at & 7), (int)Math.Min(8 - (_at & 7), width - taken));
                value |= (ulong)((bytes[_at >> 3] >> from) & ((1 << count) - 1)) << taken;
                taken += count;
                _at += count;
            }

            return (long)value;
        }

        /// <summary>A number in pieces, each with a top bit that says whether another follows.</summary>
        private long TakeVariable(int width)
        {
            if (width < 2) throw new InvalidDataException();

            long value = 0;
            for (var shift = 0; shift < 64; shift += width - 1)
            {
                var piece = Take(width);
                value |= (piece & ((1L << (width - 1)) - 1)) << shift;
                if (piece >> (width - 1) == 0) return value;
            }

            throw new InvalidDataException();
        }

        private void Align() => _at = (_at + 31) & ~31L;

        private Block BlockOf(long id, int width, int depth)
        {
            if (depth > DeepestBlock) throw new InvalidDataException();

            var block = new Block(id, [], []);
            var abbreviations = new List<List<Part>>(_abbreviationsOf.GetValueOrDefault(id, []));
            long about = 0;

            while (_at + width <= End)
            {
                switch (Take(width))
                {
                    case EndBlock:
                        Align();
                        return block;

                    case EnterBlock:
                        var (inner, innerWidth) = (TakeVariable(8), (int)TakeVariable(4));
                        Align();
                        Take(32);
                        block.Blocks.Add(BlockOf(inner, innerWidth, depth + 1));
                        break;

                    case DefineAbbreviation:
                        var defined = Abbreviation();
                        if (id != BlockInfo) abbreviations.Add(defined);
                        else if (_abbreviationsOf.TryGetValue(about, out var known)) known.Add(defined);
                        else _abbreviationsOf[about] = [defined];
                        break;

                    case Unabbreviated:
                        var code = TakeVariable(6);
                        var values = new long[CountOf(TakeVariable(6))];
                        for (var index = 0; index < values.Length; index++) values[index] = TakeVariable(6);
                        if (id == BlockInfo && code == 1 && values.Length > 0) about = values[0];
                        else block.Records.Add(new Record(code, values, ""));
                        break;

                    case var number:
                        block.Records.Add(Abbreviated(abbreviations[(int)number - 4]));
                        break;
                }
            }

            return block;
        }

        /// <summary>How many values come next, which can be no more than the bits left.</summary>
        private long CountOf(long count) => count >= 0 && count <= End - _at ? count : throw new InvalidDataException();

        private List<Part> Abbreviation()
        {
            var parts = new List<Part>();
            for (var left = CountOf(TakeVariable(5)); left > 0; left--)
            {
                if (Take(1) == 1)
                {
                    parts.Add(new Part(Form.Literal, TakeVariable(8)));
                    continue;
                }

                var form = (Form)Take(3);
                parts.Add(new Part(form, form is Form.Fixed or Form.Variable ? TakeVariable(5) : 0));
            }

            return parts;
        }

        private long ValueOf(Part part) => part.Form switch
        {
            Form.Literal => part.Width,
            Form.Fixed => part.Width == 0 ? 0 : Take((int)part.Width),
            Form.Variable => part.Width == 0 ? 0 : TakeVariable((int)part.Width),
            Form.Letter => Letters[(int)Take(6)],
            _ => throw new InvalidDataException(),
        };

        private Record Abbreviated(List<Part> parts)
        {
            var values = new List<long>();
            var text = "";

            for (var index = 0; index < parts.Count; index++)
            {
                switch (parts[index].Form)
                {
                    case Form.Array:
                        var of = parts[++index];
                        for (var left = CountOf(TakeVariable(6)); left > 0; left--) values.Add(ValueOf(of));
                        break;

                    case Form.Bytes:
                        var length = (int)CountOf(TakeVariable(6));
                        Align();
                        text = Encoding.UTF8.GetString(bytes, (int)(_at >> 3), length);
                        _at += length * 8L;
                        Align();
                        break;

                    default:
                        values.Add(ValueOf(parts[index]));
                        break;
                }
            }

            return new Record(values[0], values[1..], text);
        }
    }
}
