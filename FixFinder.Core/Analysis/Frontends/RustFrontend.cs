using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Reads Rust files into the IR with a reader of Axiom's own: the compiler has no form of its tree another program can be sure
/// of, and nothing of the program is run to read it.
/// </summary>
public static class RustFrontend
{
    public static async Task<IrProgram> ReadAsync(IReadOnlyList<string> files, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        var read = new List<(string File, string Text, IReadOnlyList<RustItem> Items)>();

        foreach (var file in files)
        {
            string text;
            try
            {
                text = (await File.ReadAllTextAsync(file, cancellationToken)).Replace("\r\n", "\n");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{Path.GetFileName(file)}: {ex.Message}");
                continue;
            }

            var lexer = new RustLexer(text);
            var tokens = lexer.Tokens();
            var parser = new RustParser(file, tokens);
            var items = lexer.Problem is null ? parser.ParseFile() : [];
            if ((lexer.Problem ?? parser.Problem) is { } problem) problems.Add($"{Path.GetFileName(file)}: {problem}");
            else read.Add((file, text, items));
        }

        var declared = new RustDeclared();
        foreach (var (file, _, items) in read) declared.Gather(file, items);
        foreach (var (_, _, items) in read) declared.GatherVariantsInReach(items);

        var functions = new List<IrFunction>();
        var methods = new List<IrFunction>();
        foreach (var (_, text, items) in read)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (fileFunctions, fileMethods) = new RustReader(text, declared).ReadFile(items);
            functions.AddRange(fileFunctions);
            methods.AddRange(fileMethods);
        }

        return ProgramStops.Lower(new IrProgram(SourceLanguage.Rust, files, declared.Classes(methods), functions, problems));
    }
}
