using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Reads Swift files into the IR with a reader of Axiom's own, so that the values in a program are followed whether or not Swift is
/// installed. Nothing of the program is run to read it.
/// </summary>
public static class SwiftFrontend
{
    public static async Task<IrProgram> ReadAsync(IReadOnlyList<string> files, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        var texts = new List<(string File, string Text, List<SwiftToken> Tokens)>();
        foreach (var file in files)
        {
            try
            {
                var text = (await File.ReadAllTextAsync(file, cancellationToken)).Replace("\r\n", "\n");
                var lexer = new SwiftLexer(text);
                var tokens = lexer.Tokens();
                if (lexer.Problem is { } problem) problems.Add($"{Path.GetFileName(file)}: {problem}");
                else texts.Add((file, text, tokens));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }

        // An operator declared in one file is used in any other.
        var signs = SwiftSigns.In([.. texts.Select(each => (IReadOnlyList<SwiftToken>)each.Tokens)]);
        var read = new List<(string File, string Text, IReadOnlyList<SwiftNode> Nodes)>();
        foreach (var (file, text, tokens) in texts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parser = new SwiftParser(file, tokens, [], signs);
            var nodes = parser.ParseFile();
            if (parser.Problem is { } problem) problems.Add($"{Path.GetFileName(file)}: {problem}");
            else read.Add((file, text, nodes));
        }

        var declared = new SwiftDeclared();
        foreach (var (_, _, nodes) in read) declared.Gather(nodes);

        var functions = new List<IrFunction>();
        var classes = new List<IrClass>();
        foreach (var (file, text, nodes) in read)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (fileFunctions, fileClasses) = new SwiftReader(text, declared).ReadFile(nodes, files.Count == 1 || Path.GetFileName(file).Equals("main.swift", StringComparison.OrdinalIgnoreCase));
            functions.AddRange(fileFunctions);
            classes.AddRange(fileClasses);
        }

        return ProgramStops.Lower(new IrProgram(SourceLanguage.Swift, files, InOne(classes), functions, problems));
    }

    /// <summary>A type with what its extensions add, in whichever file each is, as the one type it is.</summary>
    private static List<IrClass> InOne(List<IrClass> classes)
    {
        var byName = classes.GroupBy(type => type.Name, StringComparer.Ordinal);
        return [.. byName.Select(parts => parts.Aggregate((one, other) => one with
        {
            Bases = [.. one.Bases.Union(other.Bases)],
            Fields = [.. one.Fields, .. other.Fields],
            Methods = [.. one.Methods, .. other.Methods],
            Cases = [.. one.Cases, .. other.Cases],
        }))];
    }
}
