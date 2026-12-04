using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Checking;

/// <summary>How big a program is, counted from its own files as the check read them.</summary>
/// <param name="Files">The program's own files the check read.</param>
/// <param name="Lines">Their lines that hold anything other than spaces.</param>
/// <param name="Classes">
/// Its classes, as Axiom's reader of its language reads them; null for a program whose language Axiom does not read into
/// classes and functions, or whose code could not be read.
/// </param>
/// <param name="Functions">
/// Its functions and methods, as that reader reads them: neither the top level of a file nor a function written without a
/// name - a lambda - is counted. Null likewise.
/// </param>
public sealed record ProgramSize(int Files, int Lines, int? Classes, int? Functions)
{
    /// <summary>The size of the program made of these files, with its classes and functions from the code as it was read.</summary>
    public static ProgramSize? Of(IReadOnlyList<string> files, IrProgram? program)
    {
        if (files.Count == 0) return null;

        var lines = files.Sum(NonBlankLinesIn);
        if (program is null || program.NotRead is not null) return new ProgramSize(files.Count, lines, null, null);

        var classes = program.Classes.Count(declared => IsNamedInTheCode(declared.Name));
        var functions = program.AllFunctions.Count(declared => IsNamedInTheCode(declared.Name));
        return new ProgramSize(files.Count, lines, classes, functions);
    }

    /// <summary>
    /// Whether a name is one the code gives: not the top level of a file, and not one a reader made up for something the
    /// code left unnamed, which it writes with a space - "lambda at line 4" - or in angle brackets.
    /// </summary>
    private static bool IsNamedInTheCode(string name) =>
        name != IrFunction.ModuleBody && !name.StartsWith('<') && !name.Contains(' ');

    private static int NonBlankLinesIn(string file)
    {
        try
        {
            return File.ReadLines(file).Count(line => !string.IsNullOrWhiteSpace(line));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}
