using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Web;

/// <summary>A file an Angular component's decorator names - its template or a stylesheet - as written, with its line.</summary>
public sealed record AngularResource(string Address, int Line, bool IsTemplate);

/// <summary>
/// An Angular component as its file declares it: the class's name and line, the selector its decorator gives it and that line,
/// the template and stylesheets it names, the names of the class's own members, and whether the class extends another - whose
/// members it has too, and which are not read here.
/// </summary>
public sealed record AngularComponent(
    string File, string ClassName, int Line, string? Selector, int SelectorLine, IReadOnlyList<AngularResource> Resources,
    IReadOnlySet<string> Members, bool ExtendsAnother);

/// <summary>
/// Angular's components, read from the TypeScript that declares them - @Component({ ... }) followed by its class - and the
/// templates they name: what the Angular checks need to know of each, read once for each file.
/// </summary>
public static partial class AngularComponents
{
    private static readonly ConditionalWeakTable<SourceFile, IReadOnlyList<AngularComponent>> ReadBefore = new();

    /// <summary>Every component a TypeScript file declares; none for any other file.</summary>
    public static IReadOnlyList<AngularComponent> In(SourceFile source) =>
        Path.GetExtension(source.Path).Equals(".ts", StringComparison.OrdinalIgnoreCase) && source.Lines.Any(line => line.Contains("@Component"))
            ? ReadBefore.GetValue(source, Reading)
            : [];

    [GeneratedRegex(@"@Component\s*\(\s*\{")]
    private static partial Regex ComponentDecorator();

    [GeneratedRegex(@"\bselector\s*:\s*(['""`])(?<selector>[^'""`]*)\1")]
    private static partial Regex Selector();

    [GeneratedRegex(@"\btemplateUrl\s*:\s*(['""`])(?<address>[^'""`]+)\1")]
    private static partial Regex TemplateUrl();

    [GeneratedRegex(@"\bstyleUrl\s*:\s*(['""`])(?<address>[^'""`]+)\1")]
    private static partial Regex StyleUrl();

    [GeneratedRegex(@"\bstyleUrls\s*:\s*\[(?<addresses>[^\]]*)\]")]
    private static partial Regex StyleUrls();

    [GeneratedRegex(@"(['""`])(?<address>[^'""`]+)\1")]
    private static partial Regex QuotedAddress();

    [GeneratedRegex(@"\G[\s)]*(?:export\s+)?(?:default\s+)?(?:abstract\s+)?class\s+(?<name>[A-Za-z_$][\w$]*)(?<generics>\s*<[^{]*?>)?(?<extends>\s+extends\b)?[^{]*\{")]
    private static partial Regex ClassAfterDecorator();

    /// <summary>
    /// A member written directly in a class's body: a field, a method, a getter or a setter, after any decorators and words
    /// such as private or readonly - name = ..., name: Type, name(...), name?: ..., get name().
    /// </summary>
    [GeneratedRegex(@"(?:^|[;{}\n])\s*(?:@[\w.]+\s*(?:\([^)]*\))?\s*)*(?:(?:public|private|protected|readonly|static|override|async|declare|abstract|accessor|get|set)\s+)*(?<name>[A-Za-z_$#][\w$]*)\s*[?!]?\s*[(=:;<]")]
    private static partial Regex ClassMember();

    /// <summary>A constructor's parameter that is a member too: constructor(private api: Api).</summary>
    [GeneratedRegex(@"(?:public|private|protected|readonly)\s+(?:readonly\s+)?(?<name>[A-Za-z_$][\w$]*)\s*[?]?\s*:")]
    private static partial Regex ParameterMember();

    private static IReadOnlyList<AngularComponent> Reading(SourceFile source)
    {
        var original = string.Join("\n", source.Lines);
        var masked = string.Join("\n", CodeText.MaskAll(source.Lines, Syntax.CLike, Backticks.TemplateStrings));
        var components = new List<AngularComponent>();

        foreach (Match decorator in ComponentDecorator().Matches(masked))
        {
            var metadataOpen = decorator.Index + decorator.Length - 1;
            var metadataClose = Matching(masked, metadataOpen);
            if (metadataClose < 0) continue;

            var metadata = original[metadataOpen..metadataClose];
            var resources = new List<AngularResource>();
            if (TemplateUrl().Match(metadata) is { Success: true } template)
                resources.Add(new AngularResource(template.Groups["address"].Value, LineAt(original, metadataOpen + template.Groups["address"].Index), true));
            if (StyleUrl().Match(metadata) is { Success: true } style)
                resources.Add(new AngularResource(style.Groups["address"].Value, LineAt(original, metadataOpen + style.Groups["address"].Index), false));
            if (StyleUrls().Match(metadata) is { Success: true } styles)
            {
                foreach (Match address in QuotedAddress().Matches(styles.Groups["addresses"].Value))
                    resources.Add(new AngularResource(address.Groups["address"].Value,
                        LineAt(original, metadataOpen + styles.Groups["addresses"].Index + address.Groups["address"].Index), false));
            }

            var selector = Selector().Match(metadata);
            var classTag = ClassAfterDecorator().Match(masked, metadataClose + 1);
            if (!classTag.Success) continue;

            var bodyOpen = classTag.Index + classTag.Length - 1;
            var bodyClose = Matching(masked, bodyOpen);
            var members = MembersOf(masked, bodyOpen, bodyClose < 0 ? masked.Length : bodyClose);

            components.Add(new AngularComponent(source.Path, classTag.Groups["name"].Value, LineAt(original, classTag.Groups["name"].Index),
                selector.Success ? selector.Groups["selector"].Value.Trim() : null,
                selector.Success ? LineAt(original, metadataOpen + selector.Groups["selector"].Index) : 0,
                resources, members, classTag.Groups["extends"].Success));
        }

        return components;
    }

    /// <summary>The names of the members written directly in a class's body, with the constructor's parameters that are members too.</summary>
    private static HashSet<string> MembersOf(string masked, int bodyOpen, int bodyClose)
    {
        // The class's body with everything inside its members' brackets blanked, the brackets themselves kept: what is left is
        // its members' own declarations - save() { }, total = signal( ).
        var ownLevel = masked[(bodyOpen + 1)..bodyClose].ToCharArray();
        var depth = 0;
        for (var at = 0; at < ownLevel.Length; at++)
        {
            var character = ownLevel[at];
            if (character is '{' or '(' or '[')
            {
                if (depth > 0) ownLevel[at] = ' ';
                depth++;
            }
            else if (character is '}' or ')' or ']')
            {
                depth--;
                if (depth > 0) ownLevel[at] = ' ';
            }
            else if (depth > 0 && character != '\n')
            {
                ownLevel[at] = ' ';
            }
        }

        var members = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match member in ClassMember().Matches(new string(ownLevel)))
            if (member.Groups["name"].Value is not ("constructor" or "if" or "for" or "while" or "switch" or "return")) members.Add(member.Groups["name"].Value);

        var constructor = Regex.Match(masked[(bodyOpen + 1)..bodyClose], @"\bconstructor\s*\(");
        if (constructor.Success)
        {
            var open = bodyOpen + 1 + constructor.Index + constructor.Length - 1;
            var close = Matching(masked, open);
            if (close > open)
                foreach (Match parameter in ParameterMember().Matches(masked[open..close])) members.Add(parameter.Groups["name"].Value);
        }

        return members;
    }

    /// <summary>Where the bracket matching the one at <paramref name="open"/> is, or -1 when the text ends first.</summary>
    internal static int Matching(string text, int open)
    {
        var depth = 0;
        for (var at = open; at < text.Length; at++)
        {
            if (text[at] is '{' or '(' or '[') depth++;
            else if (text[at] is '}' or ')' or ']' && --depth == 0) return at;
        }

        return -1;
    }

    internal static int LineAt(string text, int offset)
    {
        var line = 1;
        for (var at = 0; at < offset && at < text.Length; at++)
            if (text[at] == '\n') line++;
        return line;
    }

    /// <summary>The file a component's templateUrl or styleUrls names, as Angular finds it: from the folder of the component's own file.</summary>
    public static string? FileNamed(AngularResource resource, string componentFile)
    {
        var address = resource.Address.Trim();
        if (address.Length == 0 || address.StartsWith('/') || address.Contains("://", StringComparison.Ordinal) || address.IndexOfAny(['{', '$']) >= 0) return null;

        try
        {
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(componentFile)!, address.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// The component whose templateUrl names this page - looked for in the TypeScript files of the page's own folder, where
    /// Angular's tools put a component's files together - or null when none does.
    /// </summary>
    public static AngularComponent? UsingTemplate(string templateFile)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(templateFile));
        if (folder is null || !Directory.Exists(folder)) return null;

        foreach (var file in Directory.EnumerateFiles(folder, "*.ts").Where(file => !file.EndsWith(".spec.ts", StringComparison.OrdinalIgnoreCase)).Take(200))
        {
            if (SourceFile.Read(file) is not { } read) continue;
            foreach (var component in In(read))
            {
                if (component.Resources.Any(resource => resource.IsTemplate &&
                        string.Equals(FileNamed(resource, file), Path.GetFullPath(templateFile), StringComparison.OrdinalIgnoreCase)))
                    return component;
            }
        }

        return null;
    }

    /// <summary>What only an Angular template writes: *ngIf and its kind, [value]="...", (click)="...", [(ngModel)], routerLink, or a block such as @if (...) {.</summary>
    [GeneratedRegex(@"(?:^|\s)(?:\[\(?[\w.-]+\)?\]|\([\w.@-]+\))\s*=\s*[""']|\*ng[A-Z]\w*\s*=|\[\(ngModel\)\]|\[ng(?:Class|Style)\]|\brouterLink\b|(?:^|\s)@(?:if|for|switch|defer)\s*\(|<ng-(?:container|template|content)\b")]
    private static partial Regex AngularSyntax();

    /// <summary>
    /// Whether a page is an Angular component's template: its name ends .component.html, as Angular's tools name one, it
    /// writes what only an Angular template does, or the component beside it in a file of the same name has it as its template.
    /// </summary>
    public static bool IsTemplate(SourceFile page) =>
        page.Path.EndsWith(".component.html", StringComparison.OrdinalIgnoreCase) || page.Lines.Any(line => AngularSyntax().IsMatch(line)) ||
        File.Exists(Path.ChangeExtension(page.Path, ".ts")) && UsingTemplate(page.Path) is not null;
}
