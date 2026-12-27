using System.Text.RegularExpressions;

namespace FixFinder.Core.Web;

/// <summary>What an address a stylesheet loads turned out to be.</summary>
public enum SassLoadFound
{
    /// <summary>A stylesheet beside the one loading it, found as Sass finds one.</summary>
    File,

    /// <summary>One of Sass's own modules - sass:math, sass:color - whose members are Sass's.</summary>
    BuiltIn,

    /// <summary>One found somewhere this computer cannot say - a package (pkg:), another site, a path from the top of a disk.</summary>
    Elsewhere,

    /// <summary>No stylesheet beside the one loading it has the name.</summary>
    NotFound,

    /// <summary>Two stylesheets beside the one loading it have the name - x.scss and _x.scss, or x.scss and x.sass - so Sass cannot tell which is meant.</summary>
    Ambiguous,
}

/// <summary>A load, what its address turned out to be, the file it names when that is one here, and the files it could name when it is ambiguous.</summary>
public sealed record SassLoaded(SassLoad Load, SassLoadFound Found, string? File)
{
    public IReadOnlyList<string> Choices { get; init; } = [];
}

/// <summary>
/// The variables and mixins a stylesheet gives the one loading it, by the name Sass compares them by, and whether that is
/// all of them - not when some come from a stylesheet that could not be read, or are passed on with show, hide or as.
/// </summary>
public sealed record SassMembers(IReadOnlySet<string> Variables, IReadOnlySet<string> Mixins, bool Complete);

/// <summary>
/// The stylesheets a Sass stylesheet loads, found as Sass finds them, read once each: what each module gives through @use and
/// @forward, what an @import makes seen, the selectors each loads in, and which stylesheets near one load it.
/// </summary>
/// <remarks>
/// A stylesheet is looked for as Sass's own rules say: beside the one loading it, as the address with .scss, .sass or .css put
/// after it, each with and without a _ before its name, and failing those as the folder's _index or index. Sass then looks in
/// the load paths its compiler is given, which are not known here - so a stylesheet not found beside the one loading it is
/// never taken to have no members, only to have members not known.
/// </remarks>
public sealed class SassModules
{
    /// <summary>The most stylesheets read for one check, so a folder of thousands is not read whole.</summary>
    public const int MostSheetsRead = 400;

    /// <summary>The largest stylesheet read, in bytes - one larger is taken as not readable.</summary>
    public const long LargestSheet = 4_000_000;

    private readonly Dictionary<string, SassSheet?> _sheets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SassMembers> _exported = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SassMembers> _imported = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (IReadOnlySet<string> Names, bool Complete)> _selectors = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _membersBeingWorkedOut = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _selectorsBeingWorkedOut = new(StringComparer.OrdinalIgnoreCase);

    private static readonly SassMembers NoneKnown = new(new HashSet<string>(), new HashSet<string>(), false);

    /// <summary>
    /// Stylesheets read before, by file, with when each was last written and its length - so a stylesheet many checks look at,
    /// as each partial of a large project looks at the others, is read again only when it has changed - up to the most kept.
    /// </summary>
    private static readonly Dictionary<string, (DateTime Written, long Length, SassSheet? Sheet)> ReadBefore = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The most stylesheets kept read between checks, so a check of thousands keeps no more than this many in memory.</summary>
    private const int MostKeptRead = 2000;

    /// <summary>How far below the folder looked from a stylesheet that loads another is looked for, and the most folders looked in.</summary>
    private const int DeepestLookedIn = 4, MostFoldersLookedIn = 400;

    /// <summary>Starts with the stylesheet being checked already read, as the check read it.</summary>
    public SassModules(string checkedFile, SassSheet checkedSheet) => _sheets[Path.GetFullPath(checkedFile)] = checkedSheet;

    public static bool IsScss(string path) => Path.GetExtension(path).Equals(".scss", StringComparison.OrdinalIgnoreCase);

    /// <summary>The stylesheet a file holds, read once - or null for one that is not there, too large, past the most read, or in Sass's indented syntax (.sass), which this does not read.</summary>
    public SassSheet? SheetOf(string file)
    {
        var full = Path.GetFullPath(file);
        if (_sheets.TryGetValue(full, out var known)) return known;
        if (_sheets.Count >= MostSheetsRead) return null;

        SassSheet? read = null;
        try
        {
            var extension = Path.GetExtension(full).ToLowerInvariant();
            var info = new FileInfo(full);
            if (extension is ".scss" or ".css" && info.Exists && info.Length <= LargestSheet)
            {
                var written = info.LastWriteTimeUtc;
                lock (ReadBefore)
                {
                    if (ReadBefore.TryGetValue(full, out var kept) && kept.Written == written && kept.Length == info.Length) return _sheets[full] = kept.Sheet;
                }

                read = SassSheet.Read(File.ReadAllText(full));
                lock (ReadBefore)
                {
                    if (ReadBefore.Count >= MostKeptRead) ReadBefore.Clear();
                    ReadBefore[full] = (written, info.Length, read);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            read = null;
        }

        _sheets[full] = read;
        return read;
    }

    /// <summary>The files Sass tries for an address, in its order: as written with each extension, with a _ before its name, then as a folder's index.</summary>
    public static IReadOnlyList<string> Candidates(string url, string fromFile) => [.. CandidateGroups(url, fromFile).SelectMany(group => group)];

    /// <summary>
    /// The files Sass tries for an address, in groups it tries in turn: the .sass and .scss files, with and without a _ before
    /// the name; then the .css ones; then the same as the folder's index. The first group with a file there gives it - and
    /// with two there, Sass cannot tell which is meant.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> CandidateGroups(string url, string fromFile)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(fromFile))!;
        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(folder, url.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return [];
        }

        var inFolder = Path.GetDirectoryName(full)!;
        var name = Path.GetFileName(full);
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension is ".scss" or ".sass" or ".css")
            return [[full, Path.Combine(inFolder, "_" + name)]];

        IReadOnlyList<string> Named(string folder, string file, params string[] extensions) =>
            [.. extensions.SelectMany(each => new[] { Path.Combine(folder, file + each), Path.Combine(folder, "_" + file + each) })];

        return
        [
            Named(inFolder, name, ".scss", ".sass"),
            Named(inFolder, name, ".css"),
            Named(full, "index", ".scss", ".sass"),
            Named(full, "index", ".css"),
        ];
    }

    /// <summary>What a load's address is: one of Sass's own modules, a stylesheet here, one found elsewhere, or none beside the one loading it.</summary>
    public static SassLoaded Resolve(SassLoad load, string fromFile)
    {
        var url = load.Url.Trim();
        if (url.StartsWith("sass:", StringComparison.Ordinal)) return new SassLoaded(load, SassLoadFound.BuiltIn, null);
        if (url.Length == 0 || url.Contains(':') || url.StartsWith('/') || url.StartsWith('\\') || url.StartsWith('~') || url.Contains("#{", StringComparison.Ordinal))
            return new SassLoaded(load, SassLoadFound.Elsewhere, null);

        foreach (var group in CandidateGroups(url, fromFile))
        {
            var there = group.Where(File.Exists).ToList();
            if (there.Count == 1) return new SassLoaded(load, SassLoadFound.File, there[0]);
            if (there.Count > 1) return new SassLoaded(load, SassLoadFound.Ambiguous, null) { Choices = there };
        }

        return new SassLoaded(load, SassLoadFound.NotFound, null);
    }

    /// <summary>Whether a variable or mixin is private to its module: Sass keeps one whose name starts with - or _ from those loading it.</summary>
    public static bool IsPrivate(string name) => name.StartsWith('-') || name.StartsWith('_');

    /// <summary>What a @use or @forward of the stylesheet gives: its own variables and mixins defined at its top, not private, and all it passes on with @forward or takes in with @import.</summary>
    public SassMembers Exported(string file) => Remembered(_exported, file, sheet =>
    {
        var variables = sheet.Variables.Where(variable => variable.IsGlobal && !IsPrivate(variable.Name)).Select(variable => variable.Key).ToHashSet();
        var mixins = sheet.Mixins.Where(mixin => mixin.IsGlobal && !IsPrivate(mixin.Name)).Select(mixin => mixin.Key).ToHashSet();
        var complete = AddPassedOn(sheet, file, variables, mixins);
        return new SassMembers(variables, mixins, complete);
    });

    /// <summary>What an @import of the stylesheet makes seen: every variable and mixin at its top, and all it passes on with @forward or takes in with @import.</summary>
    public SassMembers Imported(string file) => Remembered(_imported, file, sheet =>
    {
        var variables = sheet.Variables.Where(variable => variable.IsGlobal).Select(variable => variable.Key).ToHashSet();
        var mixins = sheet.Mixins.Where(mixin => mixin.IsGlobal).Select(mixin => mixin.Key).ToHashSet();
        var complete = AddPassedOn(sheet, file, variables, mixins);
        return new SassMembers(variables, mixins, complete);
    });

    /// <summary>Adds what a stylesheet's @forwards pass on and its @imports take in, saying whether all of it was known.</summary>
    private bool AddPassedOn(SassSheet sheet, string file, HashSet<string> variables, HashSet<string> mixins)
    {
        var complete = true;
        foreach (var load in sheet.Loads.Where(load => load.Rule != SassLoadRule.Use))
        {
            var loaded = Resolve(load, file);
            if (loaded.Found != SassLoadFound.File || load.PassesOnSome)
            {
                complete = false;
                continue;
            }

            var members = load.Rule == SassLoadRule.Forward ? Exported(loaded.File!) : Imported(loaded.File!);
            variables.UnionWith(members.Variables);
            mixins.UnionWith(members.Mixins);
            complete &= members.Complete;
        }

        return complete;
    }

    /// <summary>
    /// The variables a @use with (...) can set in the module: those at its top defined with !default, and those of every module
    /// it passes on with @forward - with where each it defines without !default is, by name - and whether that is all of them:
    /// not when a @forward passes on only some, or renamed, or sets them itself, or a stylesheet could not be read.
    /// </summary>
    public (IReadOnlySet<string> Settable, IReadOnlyDictionary<string, SassDefinition> NotDefault, bool Complete) Configurable(string file)
    {
        var settable = new HashSet<string>();
        var notDefault = new Dictionary<string, SassDefinition>();
        var complete = true;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string module)
        {
            if (!visited.Add(Path.GetFullPath(module))) return;
            if (SheetOf(module) is not { } sheet)
            {
                complete = false;
                return;
            }

            foreach (var variable in sheet.Variables.Where(variable => variable.IsGlobal))
            {
                if (variable.IsDefault) settable.Add(variable.Key);
                else notDefault.TryAdd(variable.Key, variable);
            }

            foreach (var load in sheet.Loads.Where(load => load.Rule != SassLoadRule.Use))
            {
                var loaded = Resolve(load, module);
                if (load.Rule == SassLoadRule.Import || load.PassesOnSome || load.Configured.Count > 0 || loaded.Found != SassLoadFound.File)
                {
                    complete = false;
                    continue;
                }

                Add(loaded.File!);
            }
        }

        Add(file);
        return (settable, notDefault, complete);
    }

    /// <summary>A module's members, worked out once - a stylesheet that loads itself, round a loop, is taken as having none known.</summary>
    private SassMembers Remembered(Dictionary<string, SassMembers> remembered, string file, Func<SassSheet, SassMembers> work)
    {
        var full = Path.GetFullPath(file);
        if (remembered.TryGetValue(full, out var known)) return known;
        if (!_membersBeingWorkedOut.Add(full)) return NoneKnown;

        try
        {
            var members = SheetOf(full) is { } sheet ? work(sheet) : NoneKnown;
            remembered[full] = members;
            return members;
        }
        finally
        {
            _membersBeingWorkedOut.Remove(full);
        }
    }

    /// <summary>
    /// The class and placeholder names in the stylesheet's selectors and in those of every stylesheet it loads, however far
    /// down - those an @extend in it can extend - and whether that is all of them: not when one could not be read or found,
    /// or builds a selector with #{}.
    /// </summary>
    public (IReadOnlySet<string> Names, bool Complete) SelectorsUpstream(string file)
    {
        var full = Path.GetFullPath(file);
        if (_selectors.TryGetValue(full, out var known)) return known;
        if (!_selectorsBeingWorkedOut.Add(full)) return (new HashSet<string>(), true);

        try
        {
            if (SheetOf(full) is not { } sheet) return _selectors[full] = (new HashSet<string>(), false);

            var names = new HashSet<string>(sheet.SelectorNames, StringComparer.Ordinal);
            var complete = !sheet.HasSelectorsBuilt;
            foreach (var load in sheet.Loads)
            {
                var loaded = Resolve(load, full);
                if (loaded.Found == SassLoadFound.BuiltIn) continue;
                if (loaded.Found != SassLoadFound.File)
                {
                    complete = false;
                    continue;
                }

                var (upstream, upstreamComplete) = SelectorsUpstream(loaded.File!);
                names.UnionWith(upstream);
                complete &= upstreamComplete;
            }

            return _selectors[full] = (names, complete);
        }
        finally
        {
            _selectorsBeingWorkedOut.Remove(full);
        }
    }

    /// <summary>
    /// The stylesheets near this one that load it, and how: those in its folder, or up to two folders above it - not above a
    /// project's own folder, one with a package.json, a .git or a .sln - and in the folders inside, node_modules left out, up
    /// to four deep and the most read.
    /// </summary>
    /// <remarks>
    /// A load can give this stylesheet only when its path is one of the files Sass would try for the load's address, which
    /// is worked out from the two paths alone; so only such a load is looked for on the disk, where Sass's order and the
    /// other files there decide what it gives. Every other load is passed over without asking the disk about its files.
    /// </remarks>
    public IEnumerable<(string File, SassLoadRule Rule)> LoadersNear(string file)
    {
        var full = Path.GetFullPath(file);
        var top = Path.GetDirectoryName(full)!;
        for (var climbed = 0; climbed < 2 && !IsProjectFolder(top) && Path.GetDirectoryName(top) is { } above; climbed++) top = above;

        foreach (var near in StylesheetsUnder(top).Where(near => !near.Equals(full, StringComparison.OrdinalIgnoreCase)))
        {
            if (SheetOf(near) is not { } sheet) continue;
            foreach (var load in sheet.Loads)
            {
                var couldGiveThisOne = CandidateGroups(load.Url.Trim(), near).Any(group => group.Contains(full, StringComparer.OrdinalIgnoreCase));
                if (!couldGiveThisOne) continue;

                var loaded = Resolve(load, near);
                if (loaded.Found == SassLoadFound.File && loaded.File!.Equals(full, StringComparison.OrdinalIgnoreCase))
                    yield return (near, load.Rule);
            }
        }
    }

    /// <summary>Whether a folder is a project's own: one with a package.json, a .git or a Visual Studio solution in it.</summary>
    private static bool IsProjectFolder(string folder)
    {
        try
        {
            return File.Exists(Path.Combine(folder, "package.json")) || Directory.Exists(Path.Combine(folder, ".git")) || File.Exists(Path.Combine(folder, ".git")) ||
                   Directory.EnumerateFiles(folder, "*.sln").Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The .scss files in a folder and the folders inside it, node_modules and hidden folders left out, up to four deep, the most folders and the most read.</summary>
    private static IEnumerable<string> StylesheetsUnder(string top)
    {
        var folders = new Queue<(string Folder, int Depth)>([(top, 0)]);
        var found = 0;
        var foldersLookedIn = 0;
        while (folders.Count > 0 && found < MostSheetsRead && foldersLookedIn < MostFoldersLookedIn)
        {
            var (folder, depth) = folders.Dequeue();
            foldersLookedIn++;
            string[] files, inside;
            try
            {
                files = Directory.GetFiles(folder, "*.scss");
                inside = Directory.GetDirectories(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var each in files.Take(MostSheetsRead - found))
            {
                found++;
                yield return each;
            }

            if (depth >= DeepestLookedIn) continue;
            foreach (var each in inside)
            {
                var name = Path.GetFileName(each);
                if (name.Equals("node_modules", StringComparison.OrdinalIgnoreCase) || name.StartsWith('.')) continue;
                folders.Enqueue((each, depth + 1));
            }
        }
    }

    /// <summary>
    /// Whether an address names a package, or a folder a build tool gives a short name, rather than a stylesheet by its place:
    /// one starting with @ or ~, or with the name of a package that a package.json above asks for - not yet installed here.
    /// </summary>
    public static bool NamesAPackage(string url, string file)
    {
        if (url.StartsWith('@') || url.StartsWith('~')) return true;

        var package = url.Split('/')[0];
        for (var folder = Path.GetDirectoryName(Path.GetFullPath(file)); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            var manifest = Path.Combine(folder, "package.json");
            if (!File.Exists(manifest)) continue;

            try
            {
                if (Regex.IsMatch(File.ReadAllText(manifest), $@"""{Regex.Escape(package)}""\s*:\s*""")) return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // One that cannot be read says nothing about the package; one above it may.
            }
        }

        return false;
    }

    /// <summary>Whether a node_modules folder is beside the stylesheet or above it - where a package's stylesheets, loaded through a load path, would be.</summary>
    public static bool PackagesNear(string file)
    {
        for (var folder = Path.GetDirectoryName(Path.GetFullPath(file)); folder is not null; folder = Path.GetDirectoryName(folder))
            if (Directory.Exists(Path.Combine(folder, "node_modules"))) return true;
        return false;
    }
}
