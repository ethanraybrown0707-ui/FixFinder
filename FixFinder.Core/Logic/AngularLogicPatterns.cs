using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Web;

namespace FixFinder.Core.Logic;

/// <summary>
/// The mistakes in an Angular component that Angular's compiler reports: a template or stylesheet its decorator names that is
/// not there; two structural directives - *ngIf and *ngFor - on one element; an @for block with no track; *ngFor written with
/// in, not of; and a name its template uses that the component's class does not have. Read from the files as saved - the
/// component's TypeScript, and the template its templateUrl names - never compiled or run.
/// </summary>
public static partial class AngularLogicPatterns
{
    private static readonly IReadOnlySet<string> TypeScriptFiles = CodePattern.Files(".ts");
    private static readonly IReadOnlySet<string> PageFiles = CodePattern.Files(".html", ".htm");

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        new WebPattern("angular-file-not-there", TypeScriptFiles, FilesNotThere, Severity.Error, Confidence.Certain),
        new WebPattern("angular-two-structural-directives", PageFiles, TwoStructuralDirectives, Severity.Error, Confidence.Certain),
        new WebPattern("angular-for-without-track", PageFiles, ForBlocksWithoutTrack, Severity.Error, Confidence.Certain),
        new WebPattern("angular-ngfor-in", PageFiles, NgForWithIn, Severity.Error, Confidence.Certain),
        new WebPattern("angular-name-not-in-component", PageFiles, NamesNotInTheComponent, Severity.Error, Confidence.Certain),
    ];

    /// <summary>The page, when it is an Angular component's template.</summary>
    private static HtmlPage? Template(SourceFile source) => WebSources.PageOf(source) is { Syntax: TemplateSyntax.Angular } page ? page : null;

    /// <summary>A file a component's templateUrl, styleUrl or styleUrls names, from the folder of its own file, that is not there.</summary>
    private static IEnumerable<LogicFinding> FilesNotThere(string id, SourceFile source)
    {
        foreach (var component in AngularComponents.In(source))
        {
            foreach (var resource in component.Resources)
            {
                if (AngularComponents.FileNamed(resource, source.Path) is not { } file || File.Exists(file)) continue;

                var kind = resource.IsTemplate ? "template" : "stylesheet";
                yield return new LogicFinding(id, resource.Line,
                    $"`{resource.Address}`, the {kind} `{component.ClassName}` names on line {resource.Line}, is not there - Angular finds it from the folder " +
                    $"of `{Path.GetFileName(source.Path)}`, and its compiler stops, unable to find the {kind} file, so the app is not built", null);
            }
        }
    }

    /// <summary>Two attributes written with * on one element: Angular makes a template of the element for one, and allows only one.</summary>
    private static IEnumerable<LogicFinding> TwoStructuralDirectives(string id, SourceFile source)
    {
        if (Template(source) is not { } page) yield break;

        foreach (var element in page.Elements)
        {
            var structural = element.Attributes.Where(attribute => attribute.Name.StartsWith('*')).ToList();
            if (structural.Count < 2) continue;

            yield return new LogicFinding(id, structural[1].Line,
                $"`{OriginalName(source, structural[0])}` and `{OriginalName(source, structural[1])}` are both on this `<{element.Name}>`, and Angular allows one " +
                "directive written with * on an element - its compiler reports \"Can't have multiple template bindings on one element. Use only one attribute " +
                "prefixed with *\". Put one of them on an `<ng-container>` around the element", null);
        }
    }

    /// <summary>An attribute's name as the template writes it - *ngIf - where the page keeps it in lower case.</summary>
    private static string OriginalName(SourceFile source, HtmlAttribute attribute)
    {
        var line = source.Line(attribute.Line) ?? "";
        var at = line.IndexOf(attribute.Name, StringComparison.OrdinalIgnoreCase);
        return at >= 0 ? line.Substring(at, attribute.Name.Length) : attribute.Name;
    }

    [GeneratedRegex(@"(?<![\w@])@for\s*\(")]
    private static partial Regex ForBlock();

    [GeneratedRegex(@"\btrack\b")]
    private static partial Regex Track();

    /// <summary>An @for block - Angular 17's loop - with no track expression, which Angular requires of every one.</summary>
    private static IEnumerable<LogicFinding> ForBlocksWithoutTrack(string id, SourceFile source)
    {
        if (Template(source) is null) yield break;

        var text = string.Join("\n", source.Lines);
        foreach (Match block in ForBlock().Matches(text))
        {
            var open = block.Index + block.Length - 1;
            var close = AngularComponents.Matching(text, open);
            if (close < 0 || Track().IsMatch(text[(open + 1)..close])) continue;

            var line = AngularComponents.LineAt(text, block.Index);
            var expression = Regex.Replace(text[(open + 1)..close], @"\s+", " ").Trim();
            yield return new LogicFinding(id, line,
                $"`@for ({expression})` has no track expression - Angular's compiler reports \"@for loop must have a \"track\" expression\" and the template " +
                "is not built. Track tells Angular which item is which from one change of the list to the next: write `track` and what tells the items " +
                "apart, such as `; track item.id`", null);
        }
    }

    [GeneratedRegex(@"^\s*let\s+(?<item>[A-Za-z_$][\w$]*)\s+in\s+")]
    private static partial Regex NgForIn();

    /// <summary>*ngFor written let item in items, where Angular's is let item of items.</summary>
    private static IEnumerable<LogicFinding> NgForWithIn(string id, SourceFile source)
    {
        if (Template(source) is not { } page) yield break;

        foreach (var element in page.Elements)
        {
            if (element.Attributes.FirstOrDefault(attribute => attribute.Name == "*ngfor") is not { Value: { } loop } ngFor || NgForIn().Match(loop) is not { Success: true } written) continue;

            yield return new LogicFinding(id, ngFor.Line,
                $"`*ngFor=\"{loop.Trim()}\"` uses `in`, and Angular's *ngFor goes through a list with `of`: `let {written.Groups["item"].Value} of ...` - with `in` it " +
                $"looks for an input named ngForIn, and its compiler reports \"Can't bind to 'ngForIn' since it isn't a known property of '{element.Name}'\"", null);
        }
    }

    [GeneratedRegex(@"^\s*!*\s*(?<name>[A-Za-z_$][\w$]*)")]
    private static partial Regex LeadingName();

    [GeneratedRegex(@"\{\{(?<expression>.*?)\}\}")]
    private static partial Regex Interpolation();

    [GeneratedRegex(@"\blet\s+(?<name>[A-Za-z_$][\w$]*)|\bas\s+(?<name>[A-Za-z_$][\w$]*)|@for\s*\(\s*(?<name>[A-Za-z_$][\w$]*)\s+of\b|@let\s+(?<name>[A-Za-z_$][\w$]*)|[;,]\s*(?<name>[A-Za-z_$][\w$]*)\s*=\s*\$")]
    private static partial Regex TemplateVariable();

    /// <summary>Names a template expression can use that are not the component's: JavaScript's own values, and Angular's $event and $any.</summary>
    private static readonly HashSet<string> OwnNames = new(StringComparer.Ordinal) { "true", "false", "null", "undefined", "this", "typeof", "void", "in", "new" };

    /// <summary>
    /// A name the template uses - first in an event's handler, a property's binding, a structural directive or a {{ }} - that
    /// the component's class does not have, when its class extends no other: Angular's compiler, checking the template's types,
    /// reports it; without that check an event's handler stops with a TypeError and a value shows nothing.
    /// </summary>
    private static IEnumerable<LogicFinding> NamesNotInTheComponent(string id, SourceFile source)
    {
        if (Template(source) is not { } page) yield break;
        if (AngularComponents.UsingTemplate(source.Path) is not { ExtendsAnother: false } component) yield break;

        var text = string.Join("\n", source.Lines);
        var templateNames = TemplateVariable().Matches(text).Select(match => match.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
        foreach (var element in page.Elements)
        {
            foreach (var attribute in element.Attributes)
            {
                if (attribute.Name.StartsWith('#')) templateNames.Add(OriginalName(source, attribute)[1..]);
                else if (attribute.Name.StartsWith("ref-", StringComparison.Ordinal)) templateNames.Add(OriginalName(source, attribute)["ref-".Length..]);
                else if (attribute.Name.StartsWith("let-", StringComparison.Ordinal)) templateNames.Add(OriginalName(source, attribute)["let-".Length..]);
            }
        }

        var said = new HashSet<(string, int)>();
        foreach (var (expression, line, written) in Expressions(source, page, text))
        {
            if (LeadingName().Match(expression) is not { Success: true } leading) continue;
            var name = leading.Groups["name"].Value;
            if (name.StartsWith('$') || OwnNames.Contains(name) || templateNames.Contains(name) || component.Members.Contains(name)) continue;
            if (!said.Add((name, line))) continue;

            yield return new LogicFinding(id, line,
                $"`{written}` uses `{name}`, and `{component.ClassName}`, the component this template belongs to, has no member named `{name}` - Angular's " +
                $"compiler, checking the template's types as a new project does, reports \"Property '{name}' does not exist on type '{component.ClassName}'.\"; " +
                "without that check an event's handler stops with a TypeError, and a value shows nothing", null);
        }
    }

    /// <summary>Each expression the template gives Angular to work out, with its line and how it is written: handlers, bindings, structural directives and {{ }}.</summary>
    private static IEnumerable<(string Expression, int Line, string Written)> Expressions(SourceFile source, HtmlPage page, string text)
    {
        foreach (var element in page.Elements)
        {
            foreach (var attribute in element.Attributes.Where(attribute => attribute.Value is { Length: > 0 }))
            {
                var isExpression = attribute.Listens is not null || attribute.Bound is not null ||
                                   attribute.Name.StartsWith("[(", StringComparison.Ordinal) || attribute.Name is "*ngif" or "*ngswitchcase";
                if (!isExpression) continue;
                yield return (attribute.Value!, attribute.Line, $"{OriginalName(source, attribute)}=\"{attribute.Value!.Trim()}\"");
            }
        }

        foreach (Match interpolation in Interpolation().Matches(text))
            yield return (interpolation.Groups["expression"].Value, AngularComponents.LineAt(text, interpolation.Index), interpolation.Value.Trim());
    }
}
