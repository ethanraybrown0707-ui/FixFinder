namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>A file's lines as written, and the same lines with their text and comments blanked, which say what is code and where on its line.</summary>
internal sealed class CodeLines(IReadOnlyList<string> written, IReadOnlyList<string> masked)
{
    public IReadOnlyList<string> Written => written;

    public IReadOnlyList<string> Masked => masked;

    /// <summary>The line's code as written, without a comment it ends with.</summary>
    public string Text(int line) => CodeOf(written[line - 1], masked[line - 1]);

    /// <summary>A line's code as written, without a comment it ends with - which the masked line, blank there, says.</summary>
    public static string CodeOf(string written, string masked)
    {
        var text = written.TrimEnd();
        var codeEnd = masked.TrimEnd().Length;
        return (codeEnd > 0 && codeEnd < text.Length ? text[..codeEnd] : text).Trim();
    }
}
