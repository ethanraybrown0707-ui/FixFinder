using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Sources;

/// <summary>
/// A module of Python's own library that the Python a program ran with does not have: one only other systems have, one left out of this
/// Python, or one a later Python took out. None of them is a package, so installing one under its name is never what puts it right.
/// </summary>
/// <remarks>Which Python removed a module, and what its documentation says to use instead, is from the Removed Modules pages of Python 3.15's documentation.</remarks>
public static class MissingLibraryModule
{
    public sealed record Answer(string Module, string Explanation, string SuggestedFix);

    private static readonly HashSet<string> OnlyUnixHas = new(StringComparer.Ordinal)
    {
        "fcntl", "pwd", "grp", "termios", "tty", "pty", "resource", "syslog", "readline", "curses", "posix",
    };

    private static readonly HashSet<string> OnlyWindowsHas = new(StringComparer.Ordinal) { "msvcrt", "winreg", "winsound", "winapi", "nt" };

    private static readonly HashSet<string> OfTkinter = new(StringComparer.Ordinal) { "tkinter", "turtle", "turtledemo", "idlelib" };

    /// <summary>The Python that removed each, and what its documentation names to use in its place.</summary>
    private static readonly Dictionary<string, (string RemovedIn, string? Instead)> Removed = new(StringComparer.Ordinal)
    {
        ["aifc"] = ("3.13", null),
        ["asynchat"] = ("3.12", "the asyncio module"),
        ["asyncore"] = ("3.12", "the asyncio module"),
        ["audioop"] = ("3.13", null),
        ["cgi"] = ("3.13", "the legacy-cgi package, a copy of the module"),
        ["cgitb"] = ("3.13", "the legacy-cgi package, a copy of the module"),
        ["chunk"] = ("3.13", null),
        ["crypt"] = ("3.13", "the hashlib module, or the bcrypt package"),
        ["distutils"] = ("3.12", null),
        ["imghdr"] = ("3.13", "the filetype package"),
        ["imp"] = ("3.12", "the importlib module"),
        ["mailcap"] = ("3.13", null),
        ["msilib"] = ("3.13", null),
        ["nis"] = ("3.13", null),
        ["nntplib"] = ("3.13", null),
        ["ossaudiodev"] = ("3.13", null),
        ["pipes"] = ("3.13", "the subprocess module"),
        ["smtpd"] = ("3.12", "the aiosmtpd package"),
        ["sndhdr"] = ("3.13", "the filetype package"),
        ["spwd"] = ("3.13", "the python-pam package"),
        ["sunau"] = ("3.13", null),
        ["telnetlib"] = ("3.13", "the telnetlib3 package"),
        ["uu"] = ("3.13", "codecs.encode and codecs.decode, with \"uu\" as the encoding"),
        ["xdrlib"] = ("3.13", null),
    };

    /// <summary>Whether a module, or the one it is inside, is Python's own, as the interpreter itself lists them or as it once did.</summary>
    public static bool IsPythonsOwn(string module, string? interpreter)
    {
        var top = module.Split('.')[0];
        return PythonStandardLibrary.Names(interpreter).Contains(top) || Removed.ContainsKey(top);
    }

    /// <summary>What to say of a module of Python's own that was not there, or null when what was missing is not one.</summary>
    public static Answer? For(ParsedError error, string? interpreter)
    {
        if (MissingModule.ModuleIn(error) is not { } missing || !IsPythonsOwn(missing, interpreter)) return null;
        if (MissingModule.OwnModuleOutOfReach(error) is not null) return null;

        if (missing.Contains('.')) return NoSuchPart(error, missing);

        var library = PythonStandardLibrary.Names(interpreter);
        var module = missing.StartsWith('_') && library.Contains(missing.TrimStart('_')) ? missing.TrimStart('_') : missing;

        if (!library.Contains(missing)) return TakenOut(module, Removed[missing]);
        if (OperatingSystem.IsWindows() ? OnlyUnixHas.Contains(module) : OnlyWindowsHas.Contains(module.TrimStart('_'))) return OnAnotherSystem(module);

        return new Answer(module,
            $"{module} is part of Python's own library, not a package, but the Python that ran this program was put together without it. " +
            "The program stops at this import, and nothing after it runs.",
            OfTkinter.Contains(module) ? HowToAddTkinter() :
            $"pip cannot install it. How to add it is in the documentation of whoever provided this Python; or run the program with a Python that has {module}.");
    }

    private static Answer TakenOut(string module, (string RemovedIn, string? Instead) gone) => new(module,
        $"{module} was part of Python's own library until Python {gone.RemovedIn} took it out, and this program ran with a Python that no longer has it. " +
        "It stops at this import, and nothing after it runs.",
        (gone.Instead is { } instead ? $"Python's documentation names what to use in its place: {instead}. " : "") +
        $"Code that has to keep using {module} needs a Python older than {gone.RemovedIn}.");

    private static Answer OnAnotherSystem(string module)
    {
        var (here, there) = OperatingSystem.IsWindows() ? ("Windows", "Linux and macOS") : (OperatingSystem.IsMacOS() ? "macOS" : "Linux", "Windows");

        return new Answer(module,
            $"{module} is part of Python's own library, not a package, and only the Python for {there} has it. On {here} the program stops at this import, " +
            "and nothing after it runs.",
            $"pip cannot install it. Run the program on {there.Replace(" and ", " or ", StringComparison.Ordinal)}" +
            (OperatingSystem.IsWindows() ? " - Windows Subsystem for Linux is a Linux on this computer - " : ", ") +
            $"or take out what it uses {module} for.");
    }

    private static string HowToAddTkinter() =>
        OperatingSystem.IsWindows()
            ? "pip cannot install it. Python's own installer for Windows has it: run the installer again, choose Modify, and tick tcl/tk and IDLE."
            : OperatingSystem.IsMacOS()
            ? "pip cannot install it. For a Python from Homebrew it is a package of Homebrew's, python-tk@ and the Python's version: brew install python-tk@3.14, for Python 3.14."
            : "pip cannot install it. For the system's own Python it is a package of the system's: sudo apt install python3-tk on Debian and Ubuntu, sudo dnf install python3-tkinter on Fedora.";

    /// <summary>Python found the module and not the part of it that was named. With a file of that name in the program, it is that file Python found.</summary>
    private static Answer? NoSuchPart(ParsedError error, string missing)
    {
        var top = missing.Split('.')[0];
        if (LocalFixContext.OwnFrame(error)?.File is { } importing && Path.GetDirectoryName(importing) is { } folder &&
            (File.Exists(Path.Combine(folder, top + ".py")) || Directory.Exists(Path.Combine(folder, top)))) return null;

        var inside = missing[..missing.LastIndexOf('.')];
        var part = missing[(missing.LastIndexOf('.') + 1)..];
        return new Answer(missing,
            $"Python found its own {inside}, and nothing called {part} in it. The program stops at this import, and nothing after it runs.",
            $"Check the name after {inside}. against Python's documentation of {inside}, for the version of Python the program runs with.");
    }
}
