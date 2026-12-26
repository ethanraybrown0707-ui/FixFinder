using System.Security.Cryptography;
using System.Text;

namespace FixFinder.Core.Execution;

/// <summary>
/// The scripts of Axiom's that a program it starts reads from a file - a check, a launcher, a runner - each kept in the temp
/// folder, which every program can read (the Microsoft Store's Python sees it, and not LocalAppData), under a name made from
/// its own text: every check reads the same file, and a changed script is a new one.
/// </summary>
internal static class TempScripts
{
    /// <summary>
    /// Where a script is kept, whether or not it is written yet: its folder in the temp folder, and a name of its prefix, the
    /// start of a hash of its text and its extension - <c>FixFinder-tests\fixfinder_parse_1a2b3c4d5e6f.ps1</c>.
    /// </summary>
    public static string PathOf(string folder, string prefix, string source, string extension) =>
        Path.Combine(Path.GetTempPath(), folder,
            $"{prefix}_{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)))[..12].ToLowerInvariant()}{extension}");

    /// <summary>
    /// Writes a script where it is kept, when it is not there yet, and says where. It is written whole under a name of its own
    /// and then moved to its name, so no one is told where it is while it is half written, and two writing it at once do not
    /// clash: when another moved it there first, theirs is the same text, and is kept.
    /// </summary>
    public static string Written(string file, string source)
    {
        if (!File.Exists(file))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var beingWritten = $"{file}.{Guid.NewGuid():N}.part";
            File.WriteAllText(beingWritten, source, new UTF8Encoding(false));
            try
            {
                File.Move(beingWritten, file);
            }
            catch (IOException) when (File.Exists(file))
            {
                File.Delete(beingWritten);
            }
        }

        return file;
    }

    /// <summary>
    /// Writes a script where it is kept, as <see cref="Written"/> does, and says null - or, when it could not be written, as
    /// when a file stands where its folder goes, why, in the error's own words.
    /// </summary>
    public static string? WhyNotWritten(string file, string source)
    {
        try
        {
            Written(file, source);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }
}
