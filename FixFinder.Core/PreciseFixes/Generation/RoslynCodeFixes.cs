using System.Reflection;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Context;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;

namespace FixFinder.Core.PreciseFixes.Generation;

/// <summary>
/// The fixes Roslyn - the C# compiler - offers for a compile error of a C# program, the ones Visual Studio shows under its
/// light bulb: `Conosle` changed to `Console`, the missing `using System.Collections.Generic;` put at the top, an explicit
/// `(int)` cast where a double is given to an int. Each is asked of Roslyn's own code fix for the error, on the program's
/// own files, and comes as the exact change Roslyn makes, put on lines.
/// </summary>
/// <remarks>
/// Only Roslyn's fixes that change the code the error is about - <see cref="Precise"/> - and never one that writes new code
/// of its own: a field, method or class made up for a name that does not exist, an interface's methods each throwing
/// NotImplementedException, a parameter added to a method its callers do not pass, or a method renamed to end in Async.
/// The program's files are read as Axiom read them; the .NET reference assemblies are the installed SDK's.
/// </remarks>
public static class RoslynCodeFixes
{
    /// <summary>
    /// Roslyn's code fixes used, by their class names: the only ones that change what the error is about without writing new
    /// members, a new file, or a changed signature.
    /// </summary>
    public static readonly IReadOnlySet<string> Precise = new HashSet<string>(StringComparer.Ordinal)
    {
        "CSharpSpellCheckCodeFixProvider",
        "CSharpAddImportCodeFixProvider",
        "CSharpFullyQualifyCodeFixProvider",
        "CSharpAddExplicitCastCodeFixProvider",
        "CSharpAliasAmbiguousTypeCodeFixProvider",
        "CSharpMakeTypePartialCodeFixProvider",
        "CSharpOrderModifiersCodeFixProvider",
        "CSharpUseInterpolatedVerbatimStringCodeFixProvider",
        "CSharpTransposeRecordKeywordCodeFixProvider",
        "CSharpAddParenthesesAroundConditionalExpressionInInterpolatedStringCodeFixProvider",
    };

    /// <summary>The most of Roslyn's fixes kept for one error.</summary>
    public const int MostFixes = 3;

    /// <summary>
    /// The global usings an SDK-style project with ImplicitUsings on is given, as Microsoft.NET.Sdk writes them: without them,
    /// Roslyn would not know `List` or `Console` in a program that never writes their usings.
    /// </summary>
    private static readonly string[] ImplicitUsings =
        ["System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks"];

    /// <summary>Roslyn's code fixes, found once in its Features libraries and made with their own constructors.</summary>
    private static readonly Lazy<(IReadOnlyList<CodeFixProvider> Providers, MefHostServices Host)> Loaded = new(() =>
    {
        var features = new[]
        {
            typeof(Microsoft.CodeAnalysis.Completion.CompletionService).Assembly,
            typeof(Microsoft.CodeAnalysis.CSharp.Formatting.CSharpFormattingOptions).Assembly,
            Assembly.Load("Microsoft.CodeAnalysis.CSharp.Features"),
        };

        var providers = new List<CodeFixProvider>();
        foreach (var assembly in features)
        {
            Type?[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException partly) { types = partly.Types; }

            foreach (var type in types)
            {
                if (type is null || type.IsAbstract || !Precise.Contains(type.Name) || !typeof(CodeFixProvider).IsAssignableFrom(type)) continue;
                if (type.GetCustomAttribute<ExportCodeFixProviderAttribute>() is not { } export || !export.Languages.Contains(LanguageNames.CSharp)) continue;
                if (type.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes) is not { } made) continue;
                try { providers.Add((CodeFixProvider)made.Invoke(null)); }
                catch (TargetInvocationException) { }
            }
        }

        return (providers, MefHostServices.Create(MefHostServices.DefaultAssemblies.Concat(features).Distinct()));
    });

    /// <summary>Whether a finding is a C# compile error Roslyn's code fixes are asked about: one with the compiler's own CS code.</summary>
    public static bool Applies(Finding finding) =>
        finding.Line is not null && finding.Error?.ErrorCode is { } code && code.StartsWith("CS", StringComparison.Ordinal) &&
        Path.GetExtension(finding.File).Equals(".cs", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Roslyn's fixes for the finding's error, at most <see cref="MostFixes"/>: the error found again by Roslyn on the same line
    /// with the same code, each of its precise code fixes asked, and each fix's change put on the lines of the files it changes.
    /// None when the error is not one Roslyn finds again there, or the .NET reference assemblies are not installed.
    /// </summary>
    public static async Task<IReadOnlyList<RepairCandidate>> ForAsync(FixContext context, CancellationToken cancellationToken)
    {
        if (!Applies(context.Finding) || context.Request.Line is not { } line) return [];
        var code = context.Finding.Error!.ErrorCode!;
        if (ReferenceAssemblies() is not { Count: > 0 } references) return [];

        var (providers, host) = Loaded.Value;
        var answering = providers.Where(provider => provider.FixableDiagnosticIds.Contains(code)).ToList();
        if (answering.Count == 0) return [];

        using var workspace = new AdhocWorkspace(host);
        var project = workspace.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Default, "program", "program", LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableOptionsOf(context.Source.Path)),
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest), metadataReferences: references));

        // The program's own files, each as Axiom read it, so every change found is to the lines Axiom has.
        var files = new Dictionary<DocumentId, SourceFile>();
        Document? withError = null;
        foreach (var path in new[] { context.Source.Path }.Concat(context.OtherFiles.Where(file => Path.GetExtension(file).Equals(".cs", StringComparison.OrdinalIgnoreCase))))
        {
            var source = string.Equals(path, context.Source.Path, StringComparison.OrdinalIgnoreCase) ? context.Source : SourceFile.Read(path);
            if (source is null) continue;
            var document = workspace.AddDocument(project.Id, Path.GetFileName(path), SourceText.From(string.Join("\n", source.Lines)));
            files[document.Id] = source;
            withError ??= document;
        }

        if (withError is null) return [];
        if (UsesImplicitUsings(context.Source.Path))
            workspace.AddDocument(project.Id, "ImplicitUsings.g.cs", SourceText.From(string.Join("\n", ImplicitUsings.Select(name => $"global using global::{name};"))));

        withError = workspace.CurrentSolution.GetDocument(withError.Id)!;
        if (await withError.Project.GetCompilationAsync(cancellationToken) is not { } compilation) return [];
        var tree = await withError.GetSyntaxTreeAsync(cancellationToken);
        var error = compilation.GetDiagnostics(cancellationToken).FirstOrDefault(diagnostic =>
            diagnostic.Id == code && diagnostic.Location.SourceTree == tree && diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1 == line);
        if (error is null) return [];

        var candidates = new List<RepairCandidate>();
        foreach (var provider in answering)
        {
            var offered = new List<CodeAction>();
            try
            {
                await provider.RegisterCodeFixesAsync(new CodeFixContext(withError, error, (action, _) => offered.Add(action), cancellationToken));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                continue;
            }

            foreach (var action in offered.SelectMany(Leaves))
            {
                if (candidates.Count >= MostFixes) break;
                if (await ChangesOf(action, workspace.CurrentSolution, files, cancellationToken) is not { Count: > 0 } changes) continue;
                candidates.Add(Candidate(provider, action, changes, code, line));
            }
        }

        return [.. candidates.DistinctBy(candidate => candidate.CandidateId)];
    }

    /// <summary>A fix Roslyn offered, as a candidate: its title, the change on lines, and that Roslyn offered it.</summary>
    private static RepairCandidate Candidate(CodeFixProvider provider, CodeAction action, IReadOnlyList<LocalFix> changes, string code, int line)
    {
        var title = action.Title.TrimEnd('.');
        var ruleId = "roslyn-" + provider.GetType().Name.Replace("CSharp", "").Replace("CodeFixProvider", "");
        var explanation = $"Roslyn, the C# compiler, offers this fix for {code} on line {line}: \"{title}\" - the same fix Visual Studio shows for it.";
        return new RepairCandidate(ruleId, CandidateGenerator.CompilerSuggestion, [.. changes.Select(change => change with { RuleId = ruleId, Title = title, Explanation = explanation })],
            title, explanation, ["Roslyn chose it from what the program's files declare and the .NET libraries: what the code is meant to do is not known to it."])
        {
            CameFrom = new FixOrigin { SourceName = "Roslyn", Title = provider.GetType().Name, IsTheLanguagesOwn = true },
        };
    }

    /// <summary>The fixes inside a fix that is a menu of them - "using System.Collections.Generic;" under "Add using" - or the fix itself.</summary>
    private static IEnumerable<CodeAction> Leaves(CodeAction action) =>
        action.NestedActions.IsDefaultOrEmpty ? [action] : action.NestedActions.SelectMany(Leaves);

    /// <summary>
    /// The change a fix makes, put on the lines of each of the program's files it changes; null when it does anything else - makes
    /// a new file, changes the project, or changes a file that is not the program's.
    /// </summary>
    private static async Task<IReadOnlyList<LocalFix>?> ChangesOf(CodeAction action, Solution before, IReadOnlyDictionary<DocumentId, SourceFile> files, CancellationToken cancellationToken)
    {
        IReadOnlyList<CodeActionOperation> operations;
        try
        {
            operations = await action.GetOperationsAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }

        if (operations.Count != 1 || operations[0] is not ApplyChangesOperation applied) return null;
        var after = applied.ChangedSolution;
        var solutionChanges = after.GetChanges(before);
        var projectChanges = solutionChanges.GetProjectChanges().ToList();
        if (solutionChanges.GetAddedProjects().Any() || projectChanges.Any(change => change.GetAddedDocuments().Any() || change.GetRemovedDocuments().Any() ||
                                                                                      change.GetAddedMetadataReferences().Any() || change.GetRemovedMetadataReferences().Any()))
            return null;

        var changes = new List<LocalFix>();
        foreach (var documentId in projectChanges.SelectMany(change => change.GetChangedDocuments()))
        {
            if (!files.TryGetValue(documentId, out var source) || after.GetDocument(documentId) is not { } changedDocument) return null;
            var changedText = await changedDocument.GetTextAsync(cancellationToken);
            var newLines = changedText.ToString().Split('\n').Select(written => written.TrimEnd('\r')).ToList();
            if (LinesChanged(source, newLines) is { } change) changes.Add(change);
        }

        return changes;
    }

    /// <summary>
    /// The lines a file's new text changes, as one change: from the first line that differs to the last, the lines alike before
    /// and after left out. Null when nothing differs.
    /// </summary>
    internal static LocalFix? LinesChanged(SourceFile source, IReadOnlyList<string> newLines)
    {
        var oldLines = source.Lines;
        var alikeBefore = 0;
        while (alikeBefore < oldLines.Count && alikeBefore < newLines.Count && oldLines[alikeBefore] == newLines[alikeBefore]) alikeBefore++;
        if (alikeBefore == oldLines.Count && alikeBefore == newLines.Count) return null;

        var alikeAfter = 0;
        while (alikeAfter < oldLines.Count - alikeBefore && alikeAfter < newLines.Count - alikeBefore &&
               oldLines[oldLines.Count - 1 - alikeAfter] == newLines[newLines.Count - 1 - alikeAfter]) alikeAfter++;

        return new LocalFix
        {
            RuleId = "roslyn",
            Title = "",
            Explanation = "",
            File = source.Path,
            StartLine = alikeBefore + 1,
            RemoveCount = oldLines.Count - alikeBefore - alikeAfter,
            NewLines = [.. newLines.Skip(alikeBefore).Take(newLines.Count - alikeBefore - alikeAfter)],
        };
    }

    /// <summary>
    /// The .NET reference assemblies of the newest Microsoft.NETCore.App.Ref the installed SDK has - what `dotnet build` compiles
    /// against - or, without an SDK, the libraries of the .NET Axiom runs on. Empty when neither is found.
    /// </summary>
    private static IReadOnlyList<MetadataReference> ReferenceAssemblies() => References.Value;

    private static readonly Lazy<IReadOnlyList<MetadataReference>> References = new(() =>
    {
        var dlls = new List<string>();
        if (DotnetSdks.Dotnet is { } dotnet && Path.GetDirectoryName(Path.GetFullPath(dotnet)) is { } dotnetFolder &&
            Path.Combine(dotnetFolder, "packs", "Microsoft.NETCore.App.Ref") is var packs && Directory.Exists(packs))
        {
            var newest = Directory.EnumerateDirectories(packs)
                .Select(folder => (Folder: folder, Version: Version.TryParse(Path.GetFileName(folder).Split('-')[0], out var version) ? version : null))
                .Where(found => found.Version is not null)
                .OrderByDescending(found => found.Version)
                .Select(found => Path.Combine(found.Folder, "ref"))
                .FirstOrDefault(Directory.Exists);
            if (newest is not null && Directory.EnumerateDirectories(newest).OrderByDescending(folder => folder, StringComparer.Ordinal).FirstOrDefault() is { } framework)
                dlls.AddRange(Directory.EnumerateFiles(framework, "*.dll"));
        }

        if (dlls.Count == 0)
            dlls.AddRange(((AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string) ?? "")
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Where(library => library.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)));

        var references = new List<MetadataReference>();
        foreach (var dll in dlls)
        {
            try { references.Add(MetadataReference.CreateFromFile(dll)); }
            catch (Exception ex) when (ex is IOException or BadImageFormatException or UnauthorizedAccessException) { }
        }

        return references;
    });

    /// <summary>Whether the program's project turns ImplicitUsings on, as `dotnet new console` does.</summary>
    private static bool UsesImplicitUsings(string file) =>
        ProgramLayout.CSharpProject(file) is { } project && ProjectSetting(project, "ImplicitUsings") is "enable" or "true";

    /// <summary>The nullable checks the program's project turns on, as Roslyn needs them to give the same errors.</summary>
    private static NullableContextOptions NullableOptionsOf(string file) =>
        ProgramLayout.CSharpProject(file) is { } project && ProjectSetting(project, "Nullable") is "enable" ? NullableContextOptions.Enable : NullableContextOptions.Disable;

    /// <summary>A setting a .csproj writes, like &lt;ImplicitUsings&gt;enable&lt;/ImplicitUsings&gt;, in lower case; null when it is not there or cannot be read.</summary>
    private static string? ProjectSetting(string project, string name)
    {
        try
        {
            var text = File.ReadAllText(project);
            var match = System.Text.RegularExpressions.Regex.Match(text, $@"<{name}>\s*(?<value>[^<]+?)\s*</{name}>");
            return match.Success ? match.Groups["value"].Value.ToLowerInvariant() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
