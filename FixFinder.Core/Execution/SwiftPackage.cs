using System.Text.RegularExpressions;

namespace FixFinder.Core.Execution;

/// <summary>
/// What a Package.swift says of the program a file is part of: the target the file is in, the package's own targets it is built with, and
/// what it takes from other packages. The manifest is a Swift program itself; it is read here, and never run.
/// </summary>
internal static partial class SwiftPackage
{
    private const int FoldersLookedUp = 6;

    /// <summary>The folders a package keeps its targets in, when a target gives no path of its own.</summary>
    private static readonly IReadOnlyList<string> SourceFolders = ["Sources", "Source", "src", "srcs"];

    private sealed record Target(string Name, string Folder, IReadOnlyList<string> Needs, IReadOnlyList<string> Products);

    [GeneratedRegex(@"\.(?:executableTarget|target)\s*\(\s*name\s*:\s*")]
    private static partial Regex TargetStart();

    [GeneratedRegex("\"(?<text>[^\"\\n]*)\"")]
    private static partial Regex Quoted();

    [GeneratedRegex("""\.product\s*\(\s*name\s*:\s*"(?<name>[^"\n]+)"[^)]*\)""")]
    private static partial Regex Product();

    [GeneratedRegex("\\bpath\\s*:\\s*\"(?<path>[^\"\\n]+)\"")]
    private static partial Regex GivenPath();

    [GeneratedRegex(@"\bdependencies\s*:\s*\[")]
    private static partial Regex Dependencies();

    [GeneratedRegex(@"^\s*//\s*swift-tools-version\s*:\s*(?<major>\d+)", RegexOptions.Multiline)]
    private static partial Regex ToolsVersion();

    [GeneratedRegex(@"\bswiftLanguage(?:Modes|Versions)\s*:\s*\[(?<modes>[^\]]*)\]")]
    private static partial Regex LanguageModes();

    [GeneratedRegex("""\.(?:v|version\(\s*")(?<major>\d)""")]
    private static partial Regex LanguageMode();

    /// <summary>The program a file is in, when a package above it has a target that holds the file; or null.</summary>
    public static SwiftProgram.Layout? Holding(string file)
    {
        if (ManifestAbove(file) is not { } manifest) return null;

        var package = Path.GetDirectoryName(manifest)!;
        var text = WithoutComments(SwiftProgram.TextOf(manifest));
        var targets = TargetsIn(text, package);
        if (targets.Find(target => IsUnder(file, target.Folder)) is not { } own) return null;

        var modules = new List<Target>();
        Add(own, targets, modules);
        modules.Remove(own);

        var files = SwiftProgram.SwiftFilesIn(own.Folder);
        return new SwiftProgram.Layout([file, .. files.Where(other => !SwiftProgram.IsSame(other, file))], package, ModuleName(own.Name),
            [.. modules.Select(module => new SwiftProgram.Module(ModuleName(module.Name), SwiftProgram.SwiftFilesIn(module.Folder)))],
            [.. modules.Append(own).SelectMany(target => target.Products).Distinct(StringComparer.Ordinal)],
            manifest, ModeIn(SwiftProgram.TextOf(manifest)));
    }

    /// <summary>A target after those it needs, each once.</summary>
    private static void Add(Target target, List<Target> all, List<Target> ordered)
    {
        if (ordered.Contains(target)) return;
        foreach (var needed in all.Where(each => each != target && target.Needs.Contains(each.Name) && !each.Needs.Contains(target.Name))) Add(needed, all, ordered);
        if (!ordered.Contains(target)) ordered.Add(target);
    }

    private static string? ManifestAbove(string file)
    {
        var looking = Path.GetDirectoryName(file);
        for (var level = 0; looking is not null && level <= FoldersLookedUp; level++, looking = Path.GetDirectoryName(looking))
        {
            var manifest = Path.Combine(looking, "Package.swift");
            if (File.Exists(manifest)) return SwiftProgram.IsSame(manifest, file) ? null : manifest;
        }

        return null;
    }

    private static List<Target> TargetsIn(string manifest, string package)
    {
        var starts = TargetStart().Matches(manifest).Where(start => Quoted().Match(manifest, start.Index + start.Length) is { Success: true } name && name.Index == start.Index + start.Length).ToList();

        return starts.ConvertAll(start =>
        {
            var name = Quoted().Match(manifest, start.Index + start.Length).Groups["text"].Value;
            var said = Inside(manifest, manifest.IndexOf('(', start.Index), '(', ')');
            var needs = Dependencies().Match(said) is { Success: true } listed ? Inside(said, listed.Index + listed.Length - 1, '[', ']') : "";
            var products = Product().Matches(needs).Select(product => product.Groups["name"].Value).ToList();
            var others = Quoted().Matches(Product().Replace(needs, "")).Select(each => each.Groups["text"].Value).ToList();

            return new Target(name, FolderOf(name, GivenPath().Match(said) is { Success: true } given ? given.Groups["path"].Value : null, package, starts.Count), others, products);
        });
    }

    /// <summary>The folder a target's files are in: the one it names, its own in Sources, or - a package's only target - Sources itself.</summary>
    private static string FolderOf(string name, string? given, string package, int targets)
    {
        if (given is not null) return Path.GetFullPath(Path.Combine(package, given));

        var own = SourceFolders.Select(sources => Path.Combine(package, sources, name)).FirstOrDefault(Directory.Exists);
        var shared = targets == 1 ? SourceFolders.Select(sources => Path.Combine(package, sources)).FirstOrDefault(Directory.Exists) : null;
        return own ?? shared ?? Path.Combine(package, SourceFolders[0], name);
    }

    /// <summary>The text between a bracket and the one that closes it, whatever texts in quotes hold.</summary>
    private static string Inside(string text, int open, char opens, char closes)
    {
        if (open < 0) return "";

        var depth = 0;
        var isInText = false;
        for (var at = open; at < text.Length; at++)
        {
            if (text[at] == '"') isInText = !isInText;
            else if (!isInText && text[at] == opens) depth++;
            else if (!isInText && text[at] == closes && --depth == 0) return text[(open + 1)..at];
        }

        return text[(open + 1)..];
    }

    private static string WithoutComments(string text)
    {
        string? open = null;
        return string.Join("\n", text.Replace("\r\n", "\n").Split('\n').Select(line =>
        {
            var startsInside = open is not null;
            LocalFixes.SwiftText.Mask(line, ref open);
            return startsInside ? "" : LocalFixes.SwiftText.CommentStart(line) is { } comment ? line[..comment] : line;
        }));
    }

    /// <summary>
    /// The Swift a package's targets are written in: what it lists - the newest of them swiftc has a mode for - or, from tools version 6, Swift 6.
    /// </summary>
    private static string? ModeIn(string manifest)
    {
        if (LanguageModes().Match(WithoutComments(manifest)) is { Success: true } listed)
        {
            var modes = LanguageMode().Matches(listed.Groups["modes"].Value).Select(mode => mode.Groups["major"].Value).Where(mode => mode is "5" or "6").Order().ToList();
            return modes.Count == 0 ? null : modes[^1];
        }

        return ToolsVersion().Match(manifest) is { Success: true } version && int.Parse(version.Groups["major"].Value) >= 6 ? "6" : null;
    }

    /// <summary>A target's name as code imports it: my-app is my_app.</summary>
    private static string ModuleName(string target)
    {
        var name = string.Concat(target.Select(letter => char.IsLetterOrDigit(letter) || letter == '_' ? letter : '_'));
        return name.Length == 0 || char.IsDigit(name[0]) ? "_" + name : name;
    }

    private static bool IsUnder(string file, string folder) => file.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
