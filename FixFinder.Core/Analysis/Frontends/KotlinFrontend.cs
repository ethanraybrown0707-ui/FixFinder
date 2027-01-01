using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Reads Kotlin files into the IR with a reader of Axiom's own, so that the values in a program are followed whether or not a
/// Kotlin compiler is installed. Nothing of the program is run to read it.
/// </summary>
public static partial class KotlinFrontend
{
    /// <summary>typealias Mark = Int?</summary>
    [GeneratedRegex(@"(?m)^[ \t]*(?:\w+[ \t]+)*typealias[ \t]+(?<name>\w+)[^=\n]*=[^\n]*\?[ \t]*$")]
    private static partial Regex OtherNamesForWhatMayBeNull();

    public static async Task<IrProgram> ReadAsync(IReadOnlyList<string> files, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        var texts = new List<(string File, string Text)>();
        foreach (var file in files)
        {
            try
            {
                texts.Add((file, (await File.ReadAllTextAsync(file, cancellationToken)).Replace("\r\n", "\n")));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }

        // One file's name for Int? may stand in another's types.
        var mayBeNull = texts.SelectMany(each => OtherNamesForWhatMayBeNull().Matches(each.Text)).Select(alias => alias.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
        var read = new List<(string File, string Text, KotlinParser Parser, IReadOnlyList<KotlinDeclaration> Declarations)>();
        foreach (var (file, text) in texts)
        {
            var lexer = new KotlinLexer(text);
            var tokens = lexer.Tokens();
            var parser = new KotlinParser(file, tokens, mayBeAnything: [.. mayBeNull]);
            var declarations = lexer.Problem is null ? parser.ParseFile() : [];
            if ((lexer.Problem ?? parser.Problem) is { } problem) problems.Add($"{Path.GetFileName(file)}: {problem}");
            else read.Add((file, text, parser, declarations));
        }

        var declared = new KotlinDeclared();
        foreach (var (_, _, _, declarations) in read) declared.Gather(declarations);

        var functions = new List<IrFunction>();
        var classes = new List<IrClass>();
        foreach (var (_, text, parser, declarations) in read)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (fileFunctions, fileClasses) = new KotlinReader(text, declared, parser.BroughtIn).ReadFile(declarations);
            functions.AddRange(fileFunctions);
            classes.AddRange(fileClasses);
        }

        return ProgramStops.Lower(new IrProgram(SourceLanguage.Kotlin, files, classes, functions, problems));
    }
}
