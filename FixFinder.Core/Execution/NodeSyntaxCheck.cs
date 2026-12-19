using System.Text.RegularExpressions;

namespace FixFinder.Core.Execution;

/// <summary>
/// How node is asked whether a JavaScript file is written as JavaScript can be. Node.js takes a .js file for an ES module by
/// reading it - when no package.json above it says which its .js files are, and an import or an export is written in it - and
/// node --check does not: Node.js 24.19 passes such a file whatever else is in it, const total = (; too, and exits 0. A copy
/// checked in a folder of its own has no package.json above it either. So the code is given to node on its standard input,
/// told which it is - a module, or CommonJS - as Node.js takes the file it is, and the [stdin] Node.js names in an error is put
/// back as the file.
/// </summary>
public static partial class NodeSyntaxCheck
{
    private const string StandardInputName = "[stdin]";

    /// <summary>
    /// What node is started with to check code, <paramref name="code"/>: as the kind Node.js takes <paramref name="originalFile"/>
    /// for - the file the code is, or a copy is of.
    /// </summary>
    public static TargetSpec SpecFor(string node, string originalFile, string code, string workingDirectory, TimeSpan timeout) => new()
    {
        ExecutablePath = node, Arguments = $"--input-type={KindOf(originalFile, code)} --check", StandardInput = code,
        WorkingDirectory = workingDirectory, Timeout = timeout,
    };

    /// <summary>
    /// What Node.js takes a file for, module or commonjs: a .mjs file is a module and a .cjs file CommonJS; a .js file is what
    /// the nearest package.json above it says, or else a module when an import or an export is written in it.
    /// </summary>
    public static string KindOf(string file, string code) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".mjs" => "module",
        ".cjs" => "commonjs",
        _ => PackageTypeOf(file) ?? (ModuleSyntax().IsMatch(code) ? "module" : "commonjs"),
    };

    /// <summary>The lines node printed, with an error in code it read on its standard input said of the file the code is.</summary>
    public static IReadOnlyList<CapturedLine> AsSaidOf(IReadOnlyList<CapturedLine> lines, string file) =>
        [.. lines.Select(line => line.Text.StartsWith(StandardInputName + ":", StringComparison.Ordinal)
            ? line with { Text = file + line.Text[StandardInputName.Length..] }
            : line)];

    /// <summary>What the nearest package.json above the file says its .js files are - module or commonjs - or null when it says neither, or there is none.</summary>
    private static string? PackageTypeOf(string file)
    {
        for (var folder = Path.GetDirectoryName(Path.GetFullPath(file)); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            var package = Path.Combine(folder, "package.json");
            if (!File.Exists(package)) continue;
            try
            {
                return PackageType().Match(File.ReadAllText(package)) is { Success: true } said ? said.Groups["type"].Value : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        return null;
    }

    [GeneratedRegex(@"""type""\s*:\s*""(?<type>module|commonjs)""")]
    private static partial Regex PackageType();

    /// <summary>import x from, import { x }, import * as, import "x", export ... at a line's start, or import.meta - but not import(), which CommonJS has too.</summary>
    [GeneratedRegex(@"(?m)^[ \t]*(?:import[ \t]*[\w{*""']|export\b)|\bimport\.meta\b")]
    private static partial Regex ModuleSyntax();
}
