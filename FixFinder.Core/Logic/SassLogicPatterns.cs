using System.Runtime.CompilerServices;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Web;

namespace FixFinder.Core.Logic;

/// <summary>
/// Mistakes in a Sass stylesheet written in SCSS, read without compiling it: what stops Sass compiling it - a variable or a
/// mixin used where none is seen, an @extend of a selector no stylesheet it loads has, a stylesheet loaded that is not there -
/// and a property CSS does not have, which Sass writes out as it is and a browser skips.
/// </summary>
/// <remarks>
/// What stops Sass is what Dart Sass 1.109.0 was seen stopping at, with the message it was seen giving. A name is said not to
/// be defined only when every stylesheet it could come from was read: one loaded from a package, or not found beside the one
/// loading it, could hold anything, so a name it might give is not said to be missing. A stylesheet another near it brings
/// in with @import sees that one's variables and mixins too, which are not known from it alone, so its names are not
/// checked; a partial - a file named with a _ first, which Sass compiles only through a stylesheet that loads it - is checked
/// only when one near it loads it with @use or @forward, and none with @import.
/// </remarks>
public static class SassLogicPatterns
{
    private static readonly IReadOnlySet<string> SassFiles = CodePattern.Files(".scss");

    private static WebPattern Pattern(string id, Func<string, SourceFile, IEnumerable<LogicFinding>> find, Severity severity, Confidence confidence = Confidence.Certain) =>
        new(id, SassFiles, find, severity, confidence);

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        Pattern("scss-variable-not-defined", VariableNotDefined, Severity.Error),
        Pattern("scss-mixin-not-defined", MixinNotDefined, Severity.Error),
        Pattern("scss-extend-not-found", ExtendNotFound, Severity.Error),
        Pattern("scss-load-not-found", LoadNotFound, Severity.Error, Confidence.Likely),
        Pattern("scss-load-ambiguous", LoadAmbiguous, Severity.Error),
        Pattern("scss-configured-not-default", ConfiguredNotDefault, Severity.Error),
        Pattern("scss-unknown-property", UnknownProperty, Severity.Error),
    ];

    /// <summary>
    /// A stylesheet as the checks read it: its sheet, the stylesheets it loads and what each is, whether its names are its own
    /// to check, and the variables and mixins it sees with no namespace from what it loads.
    /// </summary>
    private sealed class SassRead
    {
        public required string File { get; init; }
        public required SassSheet Sheet { get; init; }
        public required SassModules Modules { get; init; }
        public required IReadOnlyList<SassLoaded> Loads { get; init; }
        public required Lazy<bool> ChecksNames { get; init; }
        public required Lazy<SassMembers> SeenWithoutNamespace { get; init; }

        /// <summary>The variables and the mixins the stylesheet defines, by the name Sass compares them by.</summary>
        public required ILookup<string, SassDefinition> VariablesByName { get; init; }
        public required ILookup<string, SassDefinition> MixinsByName { get; init; }
    }

    private static readonly ConditionalWeakTable<SourceFile, SassRead> Reads = new();

    private static SassRead ReadOf(SourceFile source) => Reads.GetValue(source, read =>
    {
        var file = Path.GetFullPath(read.Path);
        var sheet = SassSheet.Read(string.Join("\n", read.Lines));
        var modules = new SassModules(file, sheet);
        var loads = sheet.Loads.Select(load => SassModules.Resolve(load, file)).ToList();

        return new SassRead
        {
            File = file,
            Sheet = sheet,
            Modules = modules,
            Loads = loads,
            ChecksNames = new Lazy<bool>(() => NamesAreItsOwn(file, modules)),
            SeenWithoutNamespace = new Lazy<SassMembers>(() => WithoutNamespace(loads, modules)),
            VariablesByName = sheet.Variables.ToLookup(variable => variable.Key),
            MixinsByName = sheet.Mixins.ToLookup(mixin => mixin.Key),
        };
    });

    /// <summary>
    /// Whether every variable and mixin the stylesheet uses must come from it or what it loads: not when one near it brings it
    /// in with @import, which lets it see that one's too; and for a partial, only when one near it loads it with @use or
    /// @forward, as a module, which sees nothing of the stylesheet loading it.
    /// </summary>
    private static bool NamesAreItsOwn(string file, SassModules modules)
    {
        var loaders = modules.LoadersNear(file).ToList();
        if (loaders.Any(loader => loader.Rule == SassLoadRule.Import)) return false;
        return !Path.GetFileName(file).StartsWith('_') || loaders.Count > 0;
    }

    /// <summary>
    /// The variables and mixins a stylesheet sees with no namespace from what it loads: those of each module it uses "as *",
    /// and each stylesheet it brings in with @import. What a @forward passes on is not seen in the stylesheet forwarding it.
    /// </summary>
    private static SassMembers WithoutNamespace(IReadOnlyList<SassLoaded> loads, SassModules modules)
    {
        var variables = new HashSet<string>();
        var mixins = new HashSet<string>();
        var complete = true;

        foreach (var loaded in loads)
        {
            var lends = loaded.Load.Rule == SassLoadRule.Import || loaded.Load is { Rule: SassLoadRule.Use, AsStar: true };
            if (!lends) continue;
            if (loaded.Found != SassLoadFound.File)
            {
                complete = false;
                continue;
            }

            var members = loaded.Load.Rule == SassLoadRule.Import ? modules.Imported(loaded.File!) : modules.Exported(loaded.File!);
            variables.UnionWith(members.Variables);
            mixins.UnionWith(members.Mixins);
            complete &= members.Complete;
        }

        return new SassMembers(variables, mixins, complete);
    }

    /// <summary>Whether a definition is seen where a name is used: in its block, and before it - or anywhere, for one at the top used in a mixin or a function, which runs only when called.</summary>
    private static bool Sees(SassReference used, SassDefinition defined) =>
        defined.IsSeenAt(used.Offset) && (defined.Offset < used.Offset || (used.InsideMixinOrFunction && defined.IsGlobal));

    /// <summary>The file a stylesheet loads, named as the stylesheet loading it would say it: its path from that one's folder.</summary>
    private static string Named(string file, string from) =>
        Path.GetRelativePath(Path.GetDirectoryName(from)!, file).Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>Who names a namespace: each module this stylesheet uses with one, as "`colors` (@use on line 1)".</summary>
    private static string NamespacesGiven(SassRead read)
    {
        var given = read.Loads.Where(loaded => loaded.Load is { Rule: SassLoadRule.Use, Namespace: not null })
            .Select(loaded => $"`{loaded.Load.Namespace}` is the namespace of @use \"{loaded.Load.Url}\" on line {loaded.Load.Line}").ToList();
        return given.Count switch
        {
            0 => "",
            1 => " - " + given[0],
            _ => " - " + string.Join("; ", given.Take(3)),
        };
    }

    /// <summary>
    /// The module a namespace names, as one of the ways a name in it is read: no module by that name, which stops Sass; one
    /// whose members cannot be known here; or one whose members are known.
    /// </summary>
    private static (SassLoaded? Module, bool NoneNamed) ModuleNamed(SassRead read, string space)
    {
        var module = read.Loads.FirstOrDefault(loaded => loaded.Load.Rule == SassLoadRule.Use && loaded.Load.Namespace == space);
        return (module, module is null);
    }

    /// <summary>
    /// What Sass does at a name it does not see: stops - though in a mixin or a function only when the line is run, which
    /// Dart Sass was seen doing, compiling a stylesheet whose mixin was never included, or whose function never reached it.
    /// </summary>
    private static string Stops(SassReference used, bool isMixin)
    {
        var message = isMixin ? "Undefined mixin." : "Undefined variable.";
        return used.InsideMixinOrFunction
            ? $"so whenever this line runs - when the mixin it is in is included, or the function it is in is called and reaches it - Sass stops at it with \"{message}\" and does not compile the stylesheet"
            : $"so Sass stops at it with \"{message}\" and does not compile the stylesheet";
    }

    /// <summary>
    /// A variable used where none of its name is seen - misspelled, defined only below where it is used, defined in another
    /// block, or not one of the variables of the module its namespace names - at which Sass stops.
    /// </summary>
    private static IEnumerable<LogicFinding> VariableNotDefined(string id, SourceFile source)
    {
        var read = ReadOf(source);
        if (read.Sheet.VariablesUsed.Count == 0 || !read.ChecksNames.Value) yield break;

        foreach (var used in read.Sheet.VariablesUsed)
        {
            if (used.Namespace is { } space)
            {
                if (NamespacedProblem(read, used, space, isMixin: false) is { } namespaced) yield return new LogicFinding(id, used.Line, namespaced, null);
                continue;
            }

            var ownOfName = read.VariablesByName[used.Key].ToList();
            if (ownOfName.Any(defined => Sees(used, defined))) continue;

            var seen = read.SeenWithoutNamespace.Value;
            if (seen.Variables.Contains(used.Key) || !seen.Complete) continue;

            yield return new LogicFinding(id, used.Line, NotSeenMessage(read, used, ownOfName, isMixin: false), null);
        }
    }

    /// <summary>A mixin included where none of its name is seen - misspelled, defined only below the @include, or not one of the mixins of the module its namespace names - at which Sass stops.</summary>
    private static IEnumerable<LogicFinding> MixinNotDefined(string id, SourceFile source)
    {
        var read = ReadOf(source);
        if (read.Sheet.Includes.Count == 0 || !read.ChecksNames.Value) yield break;

        foreach (var included in read.Sheet.Includes)
        {
            if (included.Namespace is { } space)
            {
                if (NamespacedProblem(read, included, space, isMixin: true) is { } namespaced) yield return new LogicFinding(id, included.Line, namespaced, null);
                continue;
            }

            var ownOfName = read.MixinsByName[included.Key].ToList();
            if (ownOfName.Any(defined => Sees(included, defined))) continue;

            var seen = read.SeenWithoutNamespace.Value;
            if (seen.Mixins.Contains(included.Key) || !seen.Complete) continue;

            yield return new LogicFinding(id, included.Line, NotSeenMessage(read, included, ownOfName, isMixin: true), null);
        }
    }

    /// <summary>What is wrong with a name written with a namespace - colors.$primary, colors.card - or null when nothing is, or what its module gives cannot be known here.</summary>
    private static string? NamespacedProblem(SassRead read, SassReference used, string space, bool isMixin)
    {
        var written = isMixin ? $"{space}.{used.Name}" : $"{space}.${used.Name}";
        var (module, noneNamed) = ModuleNamed(read, space);
        if (noneNamed)
            return $"`{written}` names a module `{space}`, and no @use in this stylesheet gives one that name{NamespacesGiven(read)} - " +
                   $"so Sass stops at it with \"There is no module with namespace \"{space}\".\" and does not compile the stylesheet";

        if (module!.Found != SassLoadFound.File || SassModules.IsPrivate(used.Name)) return null;

        var members = read.Modules.Exported(module.File!);
        var names = isMixin ? members.Mixins : members.Variables;
        if (names.Contains(used.Key) || !members.Complete) return null;

        var nearest = CssLogicPatterns.Nearest(used.Key, names);
        var what = isMixin ? "mixins" : "variables";
        var has = nearest is null
            ? $"{Named(module.File!, read.File)} has no {(isMixin ? "mixin" : "variable")} of that name it lets other stylesheets use"
            : $"{Named(module.File!, read.File)} has `{(isMixin ? nearest : "$" + nearest)}`";
        return $"`{written}` is not one of the {what} `{space}` gives - {has} - {Stops(used, isMixin)}";
    }

    /// <summary>Why a name written with no namespace is not seen where it is used, and the name nearest it that is.</summary>
    private static string NotSeenMessage(SassRead read, SassReference used, IReadOnlyList<SassDefinition> ownOfName, bool isMixin)
    {
        var written = isMixin ? $"@include {used.Name}" : $"${used.Name}";
        var stops = Stops(used, isMixin);
        var definedBelow = ownOfName.FirstOrDefault(defined => defined.IsSeenAt(used.Offset) && defined.Offset > used.Offset);
        if (definedBelow is not null)
        {
            return isMixin
                ? $"`{written}` comes before `@mixin {definedBelow.Name}`, on line {definedBelow.Line} - Sass reads a stylesheet from the top, {stops}"
                : $"`{written}` is used before it is defined, on line {definedBelow.Line} - Sass reads a stylesheet from the top, {stops}";
        }

        var inAnotherBlock = ownOfName.FirstOrDefault(defined => !defined.IsSeenAt(used.Offset));
        if (inAnotherBlock is { GivenAs: { } givenAs })
            return $"`{written}` is {givenAs}, and is seen only there - {stops}";
        if (inAnotherBlock is not null)
        {
            return $"`{(isMixin ? used.Name : written)}` is defined on line {inAnotherBlock.Line}, inside a block, and only that block sees it - " +
                   $"a {(isMixin ? "mixin" : "variable")} defined at the top of the stylesheet is seen everywhere below it - {stops}";
        }

        var definitions = isMixin ? read.Sheet.Mixins : read.Sheet.Variables;
        var seenHere = definitions.Where(defined => Sees(used, defined)).GroupBy(defined => defined.Key).ToDictionary(group => group.Key, group => group.First());
        var seenFromLoads = isMixin ? read.SeenWithoutNamespace.Value.Mixins : read.SeenWithoutNamespace.Value.Variables;
        var nearest = CssLogicPatterns.Nearest(used.Key, seenHere.Keys.Concat(seenFromLoads).Distinct());

        var loadsAny = read.Loads.Any(loaded => loaded.Load.Rule == SassLoadRule.Import || loaded.Load.AsStar);
        var where = loadsAny ? " in this stylesheet or any it loads" : " in this stylesheet";
        var near = nearest is null ? ""
            : seenHere.TryGetValue(nearest, out var nearestHere) ? $" - `{(isMixin ? nearestHere.Name : "$" + nearestHere.Name)}` is, on line {nearestHere.Line}"
            : $" - `{(isMixin ? nearest : "$" + nearest)}` is, in a stylesheet it loads";

        var hyphenRead = "";
        if (!isMixin && used.Name.EndsWith('-') && used.Name.TrimEnd('-') is { Length: > 0 } before &&
            (seenHere.ContainsKey(SassSheet.KeyOf(before)) || seenFromLoads.Contains(SassSheet.KeyOf(before))))
            hyphenRead = $" Sass reads a - written straight after a name as part of it, so `${before}-` is taken as one name: put a space before a - that takes away.";

        return $"`{written}` is not {(isMixin ? "a mixin" : "a variable")} defined{where}{near} - {stops}." + hyphenRead;
    }

    /// <summary>An @extend of a class or placeholder that no selector in the stylesheet, or in any it loads, has - at which Sass stops, unless the @extend is !optional.</summary>
    private static IEnumerable<LogicFinding> ExtendNotFound(string id, SourceFile source)
    {
        var read = ReadOf(source);
        var extends = read.Sheet.Extends.Where(extend => !extend.Optional && !extend.InsideMixinOrFunction && IsOneName(extend.Target)).ToList();
        if (extends.Count == 0 || !read.ChecksNames.Value) yield break;

        var (names, complete) = read.Modules.SelectorsUpstream(read.File);
        if (!complete) yield break;

        var where = read.Loads.Count > 0 ? "in this stylesheet or any it loads" : "in this stylesheet";
        foreach (var extend in extends.Where(extend => !names.Contains(extend.Target)))
        {
            var nearest = CssLogicPatterns.Nearest(extend.Target, names.Where(name => name[0] == extend.Target[0]));
            yield return new LogicFinding(id, extend.Line,
                $"`@extend {extend.Target}` finds no `{extend.Target}` {where}{(nearest is null ? "" : $" - `{nearest}` is there")} - so Sass stops at it with " +
                "\"The target selector was not found.\" and does not compile the stylesheet", null);
        }
    }

    /// <summary>Whether an @extend names one class or placeholder - .button, %card - the only kind looked for.</summary>
    private static bool IsOneName(string target) =>
        target.Length > 1 && target[0] is '.' or '%' && target.Skip(1).All(character => char.IsLetterOrDigit(character) || character is '-' or '_') &&
        (char.IsLetter(target[1]) || target[1] is '_' or '-');

    /// <summary>
    /// A @use, @forward or @import of a stylesheet that is not beside the one loading it, under any name Sass tries - at which
    /// Sass stops, unless its compiler is given a load path holding it.
    /// </summary>
    private static IEnumerable<LogicFinding> LoadNotFound(string id, SourceFile source)
    {
        var read = ReadOf(source);
        foreach (var loaded in read.Loads.Where(loaded => loaded.Found == SassLoadFound.NotFound))
        {
            var url = loaded.Load.Url;
            var relative = url.StartsWith("./", StringComparison.Ordinal) || url.StartsWith("../", StringComparison.Ordinal);
            if (!relative && (SassModules.PackagesNear(read.File) || SassModules.NamesAPackage(url, read.File))) continue;

            var candidates = SassModules.Candidates(url, read.File);
            if (candidates.Count == 0) continue;
            var tried = candidates.Where(candidate => candidate.EndsWith(".scss", StringComparison.OrdinalIgnoreCase)).Select(candidate => $"`{Named(candidate, read.File)}`").ToList();
            var triedSaid = tried.Count <= 2 ? string.Join(" and ", tried) : string.Join(", ", tried.Take(tried.Count - 1)) + " and " + tried[^1];

            var rule = loaded.Load.Rule.ToString().ToLowerInvariant();
            var nearest = NearestStylesheet(candidates[0], read.File);
            yield return new LogicFinding(id, loaded.Load.Line,
                $"`@{rule} \"{url}\"` names no stylesheet beside this one - Sass looks for {triedSaid}, and the same with .sass and .css, and none is there" +
                (nearest is null ? "" : $" - `{nearest}` is") +
                " - so unless its compiler is given a load path that holds it, Sass stops at it with \"Can't find stylesheet to import.\"", null);
        }
    }

    /// <summary>
    /// A @use, @forward or @import whose address two stylesheets beside it answer to - x.scss and _x.scss, or x.scss and
    /// x.sass - at which Sass stops, as it cannot tell which is meant.
    /// </summary>
    private static IEnumerable<LogicFinding> LoadAmbiguous(string id, SourceFile source)
    {
        var read = ReadOf(source);
        foreach (var loaded in read.Loads.Where(loaded => loaded.Found == SassLoadFound.Ambiguous))
        {
            var choices = loaded.Choices.Select(choice => $"`{Named(choice, read.File)}`").ToList();
            var choicesSaid = string.Join(", ", choices.Take(choices.Count - 1)) + " and " + choices[^1];
            yield return new LogicFinding(id, loaded.Load.Line,
                $"`@{loaded.Load.Rule.ToString().ToLowerInvariant()} \"{loaded.Load.Url}\"` could be {choicesSaid}, all beside this one - so Sass stops at it with " +
                "\"It's not clear which file to import.\" and does not compile the stylesheet", null);
        }
    }

    /// <summary>
    /// A @use with (...) that sets a variable the module does not define at its top with !default - misspelled, not there, or
    /// defined without !default - at which Sass stops.
    /// </summary>
    private static IEnumerable<LogicFinding> ConfiguredNotDefault(string id, SourceFile source)
    {
        var read = ReadOf(source);
        foreach (var loaded in read.Loads.Where(loaded => loaded is { Found: SassLoadFound.File, Load.Configured.Count: > 0 }))
        {
            var (settable, notDefault, complete) = read.Modules.Configurable(loaded.File!);
            if (!complete) continue;

            var module = Named(loaded.File!, read.File);
            foreach (var name in loaded.Load.Configured.Where(name => !SassModules.IsPrivate(name) && !settable.Contains(SassSheet.KeyOf(name))))
            {
                var why = notDefault.TryGetValue(SassSheet.KeyOf(name), out var defined)
                    ? $"{module} defines `${defined.Name}` on line {defined.Line} without !default, so nothing outside it can set it"
                    : CssLogicPatterns.Nearest(SassSheet.KeyOf(name), settable) is { } nearest
                        ? $"{module} does not define `${name}` - `${nearest}` is one it lets be set"
                        : $"{module} defines no `${name}` with !default for it to set";
                yield return new LogicFinding(id, loaded.Load.Line,
                    $"`@use \"{loaded.Load.Url}\" with (...)` sets `${name}`, and {why} - so Sass stops at it with " +
                    "\"This variable was not declared with !default in the @used module.\" and does not compile the stylesheet", null);
            }
        }
    }

    /// <summary>The stylesheet in the folder an address points into whose name - with no _ before it and no extension - is nearest the one written, as an address would name it.</summary>
    private static string? NearestStylesheet(string firstCandidate, string fromFile)
    {
        var folder = Path.GetDirectoryName(firstCandidate);
        if (folder is null || !Directory.Exists(folder)) return null;

        var wanted = Path.GetFileNameWithoutExtension(firstCandidate).TrimStart('_');
        var present = Directory.EnumerateFiles(folder, "*.scss").Take(SassModules.MostSheetsRead)
            .Select(file => Path.GetFileNameWithoutExtension(file).TrimStart('_')).Distinct(StringComparer.Ordinal).ToList();
        if (present.Contains(wanted, StringComparer.OrdinalIgnoreCase)) return null;

        var nearest = CssLogicPatterns.Nearest(wanted, present);
        if (nearest is null) return null;
        var relativeFolder = Path.GetRelativePath(Path.GetDirectoryName(fromFile)!, folder).Replace(Path.DirectorySeparatorChar, '/');
        return relativeFolder == "." ? nearest : $"{relativeFolder}/{nearest}";
    }

    /// <summary>A property CSS does not have - colr, font-sizee from a nested font: { sizee } - which Sass writes into the CSS as it is and a browser skips.</summary>
    private static IEnumerable<LogicFinding> UnknownProperty(string id, SourceFile source)
    {
        var read = ReadOf(source);
        var cssModules = read.File.EndsWith(".module.scss", StringComparison.OrdinalIgnoreCase);

        foreach (var declaration in read.Sheet.Declarations)
        {
            var property = declaration.Property;
            if (property.StartsWith('-') || property.Any(char.IsUpper) || CssVocabulary.Properties.Contains(property)) continue;
            // CSS Modules, which a .module.scss is written for, read composes: themselves - no browser sees it.
            if (cssModules && property == "composes") continue;

            var quoted = declaration.Written.Length <= 60 && !declaration.Written.Contains('\n') && !declaration.Written.Contains("/*") && !declaration.Written.Contains("//")
                ? $"`{declaration.Written}`" : null;
            var nested = !declaration.Written.StartsWith(property, StringComparison.Ordinal);
            var said = nested
                ? $"`{property}` - what {quoted ?? "the declaration"} inside a nested property makes - is not a CSS property"
                : $"`{property}` is not a CSS property";
            var nearest = CssLogicPatterns.Nearest(property, CssVocabulary.Properties);

            yield return new LogicFinding(id, declaration.Line,
                $"{said}, so Sass writes {(nested ? "it" : quoted ?? "it")} into the CSS as it is and browsers skip it" +
                (nearest is null ? "" : $" - the nearest property is `{nearest}`"), null);
        }
    }

    /// <summary>The stylesheets a Sass stylesheet loads that are here, for reading with it.</summary>
    public static IEnumerable<string> LoadedFiles(string file)
    {
        string text;
        try
        {
            if (new FileInfo(file).Length > SassModules.LargestSheet) return [];
            text = System.IO.File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        return SassSheet.Read(text).Loads.Select(load => SassModules.Resolve(load, file))
            .Where(loaded => loaded.Found == SassLoadFound.File && SassModules.IsScss(loaded.File!))
            .Select(loaded => loaded.File!).ToList();
    }
}
