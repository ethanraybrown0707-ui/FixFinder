using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Reads PHP files into the IR with a reader of Axiom's own: PHP gives its tokens to a program but not its tree, and nothing of
/// the program is run to read it.
/// </summary>
public static class PhpFrontend
{
    public static async Task<IrProgram> ReadAsync(IReadOnlyList<string> files, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        var read = new List<(string File, string Text, IReadOnlyList<PhpStatement> Statements, IReadOnlyList<PhpItemDeclared> AlsoDeclared)>();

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

            var lexer = new PhpLexer(text);
            var parser = new PhpParser(file, lexer.Tokens());
            var statements = lexer.Problem is null ? parser.ParseFile() : [];
            if ((lexer.Problem ?? parser.Problem) is { } problem) problems.Add($"{Path.GetFileName(file)}: {problem}");
            else read.Add((file, text, statements, parser.AlsoDeclared));
        }

        var declared = new PhpDeclared();
        foreach (var (_, _, statements, alsoDeclared) in read) declared.Gather(statements, alsoDeclared);

        var functions = new List<IrFunction>();
        var classes = new List<IrClass>();
        foreach (var (file, text, statements, alsoDeclared) in read)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (fileFunctions, fileClasses) = new PhpReader(file, text, declared).ReadFile(statements, alsoDeclared);
            functions.AddRange(fileFunctions);
            classes.AddRange(fileClasses);
        }

        return ProgramStops.Lower(new IrProgram(SourceLanguage.Php, files, classes, functions, problems));
    }
}
