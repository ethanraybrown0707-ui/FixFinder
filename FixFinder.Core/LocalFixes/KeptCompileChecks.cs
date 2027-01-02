using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Execution.Libraries;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.LocalFixes;

/// <summary>
/// Compiles of a fix's copy kept between checks - those that compiled and those that did not alike - so the next check of
/// a program that has not changed uses what the compiler said rather than compiling the same copy again. Each is kept
/// under its own key, which holds everything the in-process memory's key does (the compiler, its arguments, the copy's
/// SHA-256 and the folders the compile reads) and more: Axiom's own build, every file beside the compiler - so a compiler
/// replaced where it was is a different check - and, for Java, the class path, processor path and other source roots.
/// Only what the compiler printed and its exit code is kept; what it means is read from them again with the same parsers,
/// so a kept check reads exactly as a new one would. Kept only for the languages whose check reads nothing but the copy
/// and the toolchain, or, for Java, nothing the key does not list - see <see cref="KeptFor"/>.
/// </summary>
public static class KeptCompileChecks
{
    /// <summary>Raised when what is kept is laid out differently, so nothing kept before is read as something it is not.</summary>
    private const int Format = 1;

    /// <summary>The most checks kept; past it, the quarter used longest ago is deleted.</summary>
    public const int MostKept = 2000;

    /// <summary>A compile that printed more than this is not kept: reading it back would cost more than it saves.</summary>
    private const int MostBytesKept = 4 * 1024 * 1024;

    /// <summary>A folder of more files than this beside a compiler, or on a class path, is not listed, and nothing is kept.</summary>
    private const int MostFilesListed = 2000;

    /// <summary>Where Axiom keeps them: a folder of its data folder.</summary>
    public static string UsualFolder => Path.Combine(DataFolder.Root, "fix-checks");

    private static string? _keptForTheProcess;

    private static readonly AsyncLocal<WhereKept?> KeptHere = new();

    private sealed record WhereKept(string? Folder);

    private static long _used;
    private static long _written;

    /// <summary>How many compiles kept from an earlier check were used in place of compiling, since Axiom started.</summary>
    public static long Used => Interlocked.Read(ref _used);

    /// <summary>How many compiles were kept for a later check, since Axiom started.</summary>
    public static long Written => Interlocked.Read(ref _written);

    /// <summary>
    /// The folder checks are kept in now, or none: the one <see cref="KeepHere"/> chose for this check, else the one
    /// <see cref="KeepForThisProcess"/> chose for all of them. Nothing is kept until one of them is called.
    /// </summary>
    public static string? Folder => KeptHere.Value is { } chosenHere ? chosenHere.Folder : Volatile.Read(ref _keptForTheProcess);

    /// <summary>Keeps checks in this folder - or none, given none - for every check this process makes: what the window does.</summary>
    public static void KeepForThisProcess(string? folder) => Volatile.Write(ref _keptForTheProcess, folder);

    /// <summary>
    /// Keeps checks in this folder - or none, given none - for what runs from here until the result is disposed, and what it
    /// starts: one command-line check, a benchmark that must start cold, a test with a folder of its own.
    /// </summary>
    public static IDisposable KeepHere(string? folder)
    {
        var before = KeptHere.Value;
        KeptHere.Value = new WhereKept(folder);
        return new PutBack(before);
    }

    private sealed class PutBack(WhereKept? before) : IDisposable
    {
        public void Dispose() => KeptHere.Value = before;
    }

    /// <summary>
    /// Whether a check of a file of this kind is kept between checks. It is for the languages whose check reads the copy
    /// alone, in a folder of its own, with the toolchain - Python, JavaScript, TypeScript, Ruby, PHP, Lua, Dart,
    /// PowerShell and Bash - and for Java, whose source root, other source roots and libraries are in the key. Not for C# or F#,
    /// whose compiler is the .NET SDK dotnet chooses, which changes when one is installed without dotnet itself changing;
    /// C and C++, Go, Rust, Scala, Kotlin, Swift, OCaml, Fortran and Erlang, whose builds read headers, modules or libraries from folders
    /// the key does not list in full; Perl, whose check loads installed modules; or Elixir, which runs on an Erlang installed
    /// elsewhere. Those are remembered only while Axiom is open, as before.
    /// </summary>
    public static bool KeptFor(string original) => Path.GetExtension(original).ToLowerInvariant() is
        ".py" or ".java" or ".js" or ".mjs" or ".cjs" or ".ts" or ".mts" or ".cts" or ".rb" or ".php" or ".lua" or ".dart" or ".ps1" or ".sh" or ".bash";

    /// <summary>
    /// The key a check is kept under, from the key the in-process memory has for it; or none when it is not to be kept -
    /// nowhere to keep it, a language not kept, or a toolchain or library that cannot be listed.
    /// </summary>
    public static string? KeyFor(string rememberedKey, TargetSpec spec, string original)
    {
        if (Folder is null || !KeptFor(original)) return null;
        return KeyFor(rememberedKey, spec.ExecutablePath, original);
    }

    internal static string? KeyFor(string rememberedKey, string compiler, string original)
    {
        if (ToolchainListing(compiler) is not { } toolchain) return null;

        var key = new StringBuilder()
            .Append(Format).Append('\n')
            .Append(AxiomBuild).Append('\n')
            .Append(rememberedKey).Append('\n')
            .Append(toolchain);

        if (Path.GetExtension(original).Equals(".java", StringComparison.OrdinalIgnoreCase))
        {
            if (JavaLibrariesListing(original) is not { } libraries) return null;
            key.Append(libraries);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString())));
    }

    /// <summary>
    /// Axiom's own build: what it gives a compiler and how it reads what comes back can change from one build to the next,
    /// so a check kept by one build is never used by another.
    /// </summary>
    private static readonly string AxiomBuild = typeof(KeptCompileChecks).Assembly.ManifestModule.ModuleVersionId.ToString("N");

    /// <summary>Every file beside the compiler - name, size and when it was written - so a compiler replaced in place is noticed.</summary>
    internal static string? ToolchainListing(string compiler)
    {
        if (!Path.IsPathRooted(compiler) || !File.Exists(compiler)) return null;

        var itself = SystemPrograms.Followed(compiler);
        if (Path.GetDirectoryName(itself) is not { } folder) return null;

        return !OperatingSystem.IsWindows() && folder is "/usr/bin" or "/bin" ? ListingAmongTheSystems(itself) : Listing(folder, recursive: false);
    }

    /// <summary>What a Linux writes to each time it installs, updates or removes anything: Debian's and Ubuntu's, Fedora's and Arch's.</summary>
    private static readonly string[] PackageRecords = ["/var/lib/dpkg/status", "/var/lib/rpm/rpmdb.sqlite", "/usr/lib/sysimage/rpm/rpmdb.sqlite", "/var/lib/pacman/local"];

    /// <summary>
    /// A compiler kept among every program of a Linux, where the files beside it are not its own: the compiler, and when the system last
    /// installed anything, as the libraries it uses are elsewhere. Nothing is kept on a system that does not say when that was.
    /// </summary>
    private static string? ListingAmongTheSystems(string compiler)
    {
        var records = PackageRecords.Where(record => File.Exists(record) || Directory.Exists(record)).ToList();
        if (records.Count == 0) return null;

        var file = new FileInfo(compiler);
        return string.Join('\n', [$"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}", .. records.Select(record => $"{record}|{File.GetLastWriteTimeUtc(record).Ticks}"), ""]);
    }

    /// <summary>What a Java check reads besides its own source root: the program's other source roots and its libraries.</summary>
    private static string? JavaLibrariesListing(string original)
    {
        var libraries = JavaLibraries.For(original);
        var listing = new StringBuilder();

        foreach (var root in libraries.OtherSourceRoots(original))
        {
            if (Listing(root, recursive: true) is not { } files) return null;
            listing.Append(files);
        }

        foreach (var entry in libraries.ClassPath.Concat(libraries.ProcessorPath))
        {
            if (Directory.Exists(entry))
            {
                if (Listing(entry, recursive: true) is not { } files) return null;
                listing.Append(files);
            }
            else if (File.Exists(entry))
            {
                var file = new FileInfo(entry);
                listing.Append(file.FullName).Append('|').Append(file.Length).Append('|').Append(file.LastWriteTimeUtc.Ticks).Append('\n');
            }
            else
            {
                listing.Append(entry).Append("|missing\n");
            }
        }

        return listing.ToString();
    }

    private static string? Listing(string folder, bool recursive)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = recursive, IgnoreInaccessible = true, AttributesToSkip = 0 };
        var listing = new StringBuilder();
        var counted = 0;

        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options).OrderBy(file => file.FullName, StringComparer.OrdinalIgnoreCase))
            {
                if (++counted > MostFilesListed) return null;
                listing.Append(file.FullName).Append('|').Append(file.Length).Append('|').Append(file.LastWriteTimeUtc.Ticks).Append('\n');
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }

        return listing.ToString();
    }

    private sealed record KeptLine(int Sequence, StreamKind Stream, string Text, long ElapsedTicks);

    /// <summary>Written without indenting: a check is read back by Axiom, not by people.</summary>
    private static readonly JsonSerializerOptions Compact = new();

    private sealed record KeptCheck(int Format, string Key, int? ExitCode, IReadOnlyList<KeptLine> Lines);

    /// <summary>
    /// The check kept under this key, read as a new one would be - its errors parsed again from what the compiler printed -
    /// or none. One that cannot be read, or that is not what its name says, is deleted and taken for none.
    /// </summary>
    public static CheckResult? Read(string key)
    {
        if (Folder is not { } folder) return null;
        var path = Path.Combine(folder, key + ".json");

        try
        {
            if (!File.Exists(path)) return null;

            var kept = JsonSerializer.Deserialize<KeptCheck>(File.ReadAllBytes(path), Compact);
            if (kept is not { Format: Format } || kept.Key != key || kept.Lines is null)
            {
                Forget(path);
                return null;
            }

            var lines = kept.Lines.Select(line => new CapturedLine(line.Sequence, line.Stream, line.Text ?? "", TimeSpan.FromTicks(line.ElapsedTicks))).ToList();

            // Used now, so it is among the last to go when the oldest are deleted.
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            Interlocked.Increment(ref _used);

            return new CheckResult(true, kept.ExitCode, lines, CompileCheck.ErrorsIn(new ParserRegistry(), lines));
        }
        catch (JsonException)
        {
            Forget(path);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Keeps a check that ran under this key, for a later check; one that printed too much is left out.</summary>
    public static void Write(string key, CheckResult result)
    {
        if (Folder is not { } folder || !result.Ran) return;

        try
        {
            var kept = new KeptCheck(Format, key, result.ExitCode,
                [.. result.Lines.Select(line => new KeptLine(line.Sequence, line.Stream, line.Text, line.Elapsed.Ticks))]);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(kept, Compact);
            if (bytes.Length > MostBytesKept) return;

            Directory.CreateDirectory(folder);
            MakeRoom(folder);

            var path = Path.Combine(folder, key + ".json");
            var written = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            File.WriteAllBytes(written, bytes);
            File.Move(written, path, overwrite: true);
            Interlocked.Increment(ref _written);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>How many checks are kept in the folder now.</summary>
    public static int Count(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.json").Count() : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>Deletes every check kept in the folder: each is compiled again the next time it is needed.</summary>
    public static void Clear(string folder)
    {
        if (!Directory.Exists(folder)) return;

        foreach (var kept in Directory.EnumerateFiles(folder, "*.json").Concat(Directory.EnumerateFiles(folder, "*.tmp")).ToList())
            Forget(kept);
    }

    private static void MakeRoom(string folder)
    {
        var kept = new DirectoryInfo(folder).GetFiles("*.json");
        if (kept.Length < MostKept) return;

        foreach (var usedLongestAgo in kept.OrderBy(file => file.LastWriteTimeUtc).Take(kept.Length - MostKept * 3 / 4))
            Forget(usedLongestAgo.FullName);
    }

    private static void Forget(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
