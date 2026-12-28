using System.Text.Json;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>One piece of a script as PowerShell's own parser gives it, with the pieces it is made of.</summary>
/// <remarks>
/// <see cref="Kind"/> is the parser's name for it, without its Ast ending: IfStatement, Command. What each part is for is said
/// by the property it is under - a loop's test is its <see cref="Value"/> and what it repeats its <see cref="Body"/> - and
/// <see cref="Inside"/> holds every part, in the order they are written, for the pieces whose order says all there is to say.
/// </remarks>
internal sealed class PowerShellNode
{
    public required string Kind { get; init; }
    public required SourceSpan Span { get; init; }

    /// <summary>What a name, a constant or a type is written as.</summary>
    public string Text { get; private set; } = "";

    /// <summary>What kind of constant it is: text, whole, real, decimal, null or other.</summary>
    public string ConstantKind { get; private set; } = "";

    public string Operator { get; private set; } = "";
    public string Flags { get; private set; } = "";
    public string? Label { get; private set; }

    /// <summary>What it is said to be with a word of its own: bare, splat, static, constructor, filter, omitted.</summary>
    private readonly HashSet<string> _marks = new(StringComparer.Ordinal);

    public PowerShellNode? Around { get; private set; }
    public List<PowerShellNode> Inside { get; } = [];

    /// <summary>What it lists: a command's words, a call's arguments, a hashtable's keys and values in turn, an if's tests and blocks in turn.</summary>
    public IReadOnlyList<PowerShellNode> Items { get; private set; } = [];

    /// <summary>An attribute's arguments given by name, and the types a class is made from.</summary>
    public IReadOnlyList<PowerShellNode> Named { get; private set; } = [];

    public PowerShellNode? Value { get; private set; }
    public PowerShellNode? Left { get; private set; }
    public PowerShellNode? Right { get; private set; }
    public PowerShellNode? Body { get; private set; }
    public PowerShellNode? Else { get; private set; }
    public PowerShellNode? Target { get; private set; }
    public PowerShellNode? Member { get; private set; }
    public PowerShellNode? Index { get; private set; }
    public PowerShellNode? Type { get; private set; }

    public bool Is(string mark) => _marks.Contains(mark);

    /// <summary>This piece and every piece inside it, each before what is inside it.</summary>
    public IEnumerable<PowerShellNode> Within()
    {
        var pending = new Stack<PowerShellNode>([this]);
        while (pending.TryPop(out var node))
        {
            yield return node;
            for (var at = node.Inside.Count - 1; at >= 0; at--) pending.Push(node.Inside[at]);
        }
    }

    /// <summary>
    /// The pieces inside this one that run as part of it: not those of a function or a class written in it, nor - unless
    /// <paramref name="intoBlocks"/> - of a script block, each of which is code of its own.
    /// </summary>
    public IEnumerable<PowerShellNode> WithinItsOwnCode(bool intoBlocks = false)
    {
        var pending = new Stack<PowerShellNode>([this]);
        while (pending.TryPop(out var node))
        {
            yield return node;
            if (!ReferenceEquals(node, this) && (node.Kind is "FunctionDefinition" or "TypeDefinition" || !intoBlocks && node.Kind == "ScriptBlockExpression")) continue;
            for (var at = node.Inside.Count - 1; at >= 0; at--) pending.Push(node.Inside[at]);
        }
    }

    /// <summary>One file's pieces from the list the parser's script wrote, joined up into a tree; the first is the whole file.</summary>
    public static PowerShellNode Read(JsonElement nodes, string file)
    {
        var written = nodes.EnumerateArray().ToList();
        var pieces = written.Select(node => new PowerShellNode { Kind = KindOf(node), Span = SpanOf(node.GetProperty("s"), file) }).ToList();

        IReadOnlyList<PowerShellNode> Listed(JsonElement places) => places.EnumerateArray().Select(place => pieces[place.GetInt32()]).ToList();

        for (var at = 0; at < pieces.Count; at++)
        {
            var piece = pieces[at];
            foreach (var said in written[at].EnumerateObject())
            {
                switch (said.Name)
                {
                    case "v": piece.Text = said.Value.GetString() ?? ""; break;
                    case "k": piece.ConstantKind = said.Value.GetString() ?? ""; break;
                    case "op": piece.Operator = said.Value.GetString() ?? ""; break;
                    case "flags": piece.Flags = said.Value.GetString() ?? ""; break;
                    case "label": piece.Label = said.Value.GetString(); break;
                    case "in": piece.Items = Listed(said.Value); break;
                    case "named" or "bases": piece.Named = Listed(said.Value); break;
                    case "value": piece.Value = pieces[said.Value.GetInt32()]; break;
                    case "left": piece.Left = pieces[said.Value.GetInt32()]; break;
                    case "right": piece.Right = pieces[said.Value.GetInt32()]; break;
                    case "body": piece.Body = pieces[said.Value.GetInt32()]; break;
                    case "else": piece.Else = pieces[said.Value.GetInt32()]; break;
                    case "target": piece.Target = pieces[said.Value.GetInt32()]; break;
                    case "member": piece.Member = pieces[said.Value.GetInt32()]; break;
                    case "index": piece.Index = pieces[said.Value.GetInt32()]; break;
                    case "type": piece.Type = pieces[said.Value.GetInt32()]; break;
                    case "up":
                        piece.Around = pieces[said.Value.GetInt32()];
                        piece.Around.Inside.Add(piece);
                        break;
                    case "_" or "s": break;
                    default: piece._marks.Add(said.Name); break;
                }
            }
        }

        return pieces[0];
    }

    private static string KindOf(JsonElement node)
    {
        var kind = node.GetProperty("_").GetString() ?? "";
        return kind.EndsWith("Ast", StringComparison.Ordinal) ? kind[..^3] : kind;
    }

    private static SourceSpan SpanOf(JsonElement written, string file)
    {
        var places = written.EnumerateArray();
        int Next() => places.MoveNext() ? places.Current.GetInt32() : 0;
        return new SourceSpan(file, Next(), Next(), Next(), Next());
    }
}
