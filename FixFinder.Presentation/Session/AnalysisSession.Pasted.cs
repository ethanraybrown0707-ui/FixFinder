using FixFinder.Core;
using FixFinder.Core.Execution;

namespace FixFinder.Presentation;

/// <summary>Code pasted in rather than chosen as a file.</summary>
public sealed partial class AnalysisSession
{
    /// <summary>The folder this session saves pasted code in, to analyse it; removed when it ends.</summary>
    private string? _pastedFolder;

    /// <summary>Whether a file is code pasted in, saved to be analysed.</summary>
    public bool IsPasted(string? file) => file is not null && _pastedFolder is not null && file.StartsWith(_pastedFolder, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Saves pasted code as the file its language needs, makes it the program open and analyses it: as the language chosen, or the one the
    /// code shows it is written in. What came of saving it, and whether it is being analysed.
    /// </summary>
    public (bool Ok, string Said) AnalysePasted(string code, CodeLanguage chosen)
    {
        if (IsBusy) return (false, "Another program is being analysed.");
        if (string.IsNullOrWhiteSpace(code)) return (false, "There is no code to analyse. Paste the program's code into the box first.");

        var language = chosen.IsAny ? PastedCode.LanguageOf(code) : chosen;
        if (language is null)
            return (false, "Axiom cannot tell which language this is: the code does not show it clearly enough. Choose it in the box, and it is analysed as that.");

        string saved;
        try
        {
            saved = PastedCode.Save(code, language, _pastedFolder ??= PastedCode.NewFolder());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, $"The pasted code could not be saved to be analysed: {ex.Message}");
        }

        StopFollowingSaves();
        OpenFile = saved;
        Launch = null;
        Language = chosen;
        WorkedOutLanguage = chosen.IsAny ? language : null;
        _ = AnalyseAgainAsync();
        return (true, $"Analysed as {language.Name}{(chosen.IsAny ? ", worked out from the code" : "")}, saved as {Path.GetFileName(saved)} in a folder of its own.");
    }

    /// <summary>The pasted code was saved only to be analysed; it is not kept.</summary>
    private void DeletePastedCode()
    {
        try
        {
            if (_pastedFolder is not null && Directory.Exists(_pastedFolder)) Directory.Delete(_pastedFolder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
