using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Web;

/// <summary>
/// One block written at the top level of a Vue single-file component - its template, a script or a style - with the line of
/// its tag, where its content starts and ends in the file's text, and what its tag says of it: the language its content is
/// written in (lang="ts", lang="scss"), whether a script is the component's setup, and whether a style is scoped.
/// </summary>
public sealed record VueBlock(string Kind, int TagLine, int ContentStart, int ContentEnd, string? Lang, bool IsSetup, bool IsScoped, bool LoadsAnotherFile);

/// <summary>
/// A Vue single-file component (.vue) as Vue's own compiler splits it: its blocks, each read in the language it is written in
/// with every line where it was - the template as HTML, a script as JavaScript or TypeScript, a style as CSS or SCSS. Read
/// once for each file.
/// </summary>
public static partial class VueFile
{
    public static bool IsVue(string path) => Path.GetExtension(path).Equals(".vue", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a file is a Vue component's template, as <see cref="TemplateOf"/> makes one to be read: Card.vue.html.</summary>
    public static bool IsTemplateOfAComponent(string path) => path.EndsWith(".vue.html", StringComparison.OrdinalIgnoreCase);

    private static readonly ConditionalWeakTable<SourceFile, IReadOnlyList<VueBlock>> BlocksBefore = new();

    /// <summary>The component's top-level blocks, in the order written - none for a file that is not a .vue file.</summary>
    public static IReadOnlyList<VueBlock> BlocksOf(SourceFile source) =>
        IsVue(source.Path) ? BlocksBefore.GetValue(source, read => Blocks(string.Join("\n", read.Lines))) : [];

    public static VueBlock? Template(SourceFile source) => BlocksOf(source).FirstOrDefault(block => block.Kind == "template");

    [GeneratedRegex(@"\G<(?<name>[A-Za-z][\w-]*)(?<attributes>(?:\s+[^\s=>/""']+(?:\s*=\s*(?:""[^""]*""|'[^']*'|[^\s>]+))?)*)\s*(?<selfClosing>/?)>", RegexOptions.Singleline)]
    private static partial Regex OpeningTag();

    [GeneratedRegex(@"(?<name>[^\s=>/""']+)(?:\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s>]+)))?")]
    private static partial Regex TagAttribute();

    [GeneratedRegex(@"<template\b[^>]*?(?<selfClosing>/?)>|</template\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex TemplateTag();

    /// <summary>
    /// The blocks of a component's text, as Vue's compiler finds them: a tag at the top level opens one, and its own end tag
    /// ends it - for a template, the one that ends it after every template inside it has ended; a comment at the top level is
    /// passed over, and so is a block of another kind, such as &lt;i18n&gt;.
    /// </summary>
    private static IReadOnlyList<VueBlock> Blocks(string text)
    {
        var blocks = new List<VueBlock>();
        var at = 0;
        while (at < text.Length)
        {
            var opening = text.IndexOf('<', at);
            if (opening < 0) break;

            if (string.CompareOrdinal(text, opening, "<!--", 0, 4) == 0)
            {
                var commentEnd = text.IndexOf("-->", opening + 4, StringComparison.Ordinal);
                at = commentEnd < 0 ? text.Length : commentEnd + 3;
                continue;
            }

            var tag = OpeningTag().Match(text, opening);
            if (!tag.Success)
            {
                at = opening + 1;
                continue;
            }

            var name = tag.Groups["name"].Value.ToLowerInvariant();
            var contentStart = tag.Index + tag.Length;
            var attributes = TagAttribute().Matches(tag.Groups["attributes"].Value)
                .ToDictionary(attribute => attribute.Groups["name"].Value.ToLowerInvariant(), attribute => attribute.Groups["value"].Success ? attribute.Groups["value"].Value : "",
                    StringComparer.Ordinal);
            var contentEnd = tag.Groups["selfClosing"].Value == "/" ? contentStart
                : name == "template" ? EndOfTemplate(text, contentStart)
                : EndTag(text, contentStart, name);

            if (name is "template" or "script" or "style")
            {
                blocks.Add(new VueBlock(name, LineAt(text, tag.Index), contentStart, contentEnd,
                    attributes.GetValueOrDefault("lang")?.Trim().ToLowerInvariant(), attributes.ContainsKey("setup"), attributes.ContainsKey("scoped"),
                    attributes.ContainsKey("src")));
            }

            var afterEnd = text.IndexOf('>', contentEnd);
            at = contentEnd >= text.Length || afterEnd < 0 ? text.Length : afterEnd + 1;
        }

        return blocks;
    }

    /// <summary>Where the end tag of a block that holds no blocks of its own starts - the file's end when there is none.</summary>
    private static int EndTag(string text, int from, string name)
    {
        var end = text.IndexOf("</" + name, from, StringComparison.OrdinalIgnoreCase);
        return end < 0 ? text.Length : end;
    }

    /// <summary>Where the &lt;/template&gt; that ends the top-level template starts: the first one with no template inside it left open.</summary>
    private static int EndOfTemplate(string text, int from)
    {
        var depth = 0;
        foreach (Match tag in TemplateTag().Matches(text, from))
        {
            if (tag.Value.StartsWith("</", StringComparison.Ordinal))
            {
                if (depth == 0) return tag.Index;
                depth--;
            }
            else if (tag.Groups["selfClosing"].Value != "/")
            {
                depth++;
            }
        }

        return text.Length;
    }

    private static int LineAt(string text, int offset)
    {
        var line = 1;
        for (var at = 0; at < offset && at < text.Length; at++)
            if (text[at] == '\n') line++;
        return line;
    }

    /// <summary>
    /// The file's lines with all but the block's content blanked - its own tags too - so each line of it is where it was, and
    /// every other line is empty or spaces.
    /// </summary>
    public static IReadOnlyList<string> LinesOf(SourceFile source, VueBlock block)
    {
        var text = string.Join("\n", source.Lines).ToCharArray();
        for (var at = 0; at < text.Length; at++)
            if (text[at] != '\n' && (at < block.ContentStart || at >= block.ContentEnd)) text[at] = ' ';

        return new string(text).Split('\n').Select(line => line.TrimEnd()).ToList();
    }

    /// <summary>
    /// The component's template as a page of its own to be read - Card.vue.html - every line where it was, and read as a Vue
    /// template: none when it has no template, or one loaded from another file.
    /// </summary>
    public static SourceFile? TemplateOf(SourceFile source) =>
        Template(source) is { LoadsAnotherFile: false } template ? TemplatesBefore.GetValue(source, read => Derived(read, template, ".html")) : null;

    /// <summary>Each component's template, made once - so its page is read once, however many checks read it.</summary>
    private static readonly ConditionalWeakTable<SourceFile, SourceFile> TemplatesBefore = new();

    /// <summary>The page a component's template is, read as a Vue template - none when it has no template of its own.</summary>
    public static HtmlPage? PageOf(SourceFile source) => TemplateOf(source) is { } template ? WebSources.PageOf(template) : null;

    /// <summary>
    /// Each script of the component as a file of its own to be read - Card.vue.js, or Card.vue.ts for lang="ts" - every line
    /// where it was; a script in a language other than JavaScript and TypeScript, or loaded from another file, is not.
    /// </summary>
    public static IEnumerable<(VueBlock Block, SourceFile Script)> ScriptsOf(SourceFile source) =>
        BlocksOf(source)
            .Where(block => block is { Kind: "script", LoadsAnotherFile: false } && block.Lang is null or "" or "js" or "ts" or "javascript" or "typescript")
            .Select(block => (block, Derived(source, block, block.Lang is "ts" or "typescript" ? ".ts" : ".js")));

    /// <summary>Each style of the component as a stylesheet of its own - Card.vue.css, or Card.vue.scss for lang="scss" - every line where it was.</summary>
    public static IEnumerable<(VueBlock Block, SourceFile Style)> StylesOf(SourceFile source) =>
        BlocksOf(source)
            .Where(block => block is { Kind: "style", LoadsAnotherFile: false } && block.Lang is null or "" or "css" or "scss")
            .Select(block => (block, Derived(source, block, block.Lang == "scss" ? ".scss" : ".css")));

    /// <summary>
    /// A check's finding in one of a component's blocks, said of the component itself: its change made to the .vue file when
    /// every line it touches is written the same there, and none when a line it touches is shared with a block's own tag.
    /// </summary>
    public static Logic.LogicFinding AsWritten(Logic.LogicFinding finding, SourceFile source, SourceFile block)
    {
        if (finding.Fix is not { } fix) return finding;
        var touched = Enumerable.Range(fix.StartLine, Math.Max(fix.RemoveCount, 0));
        var writtenTheSame = touched.All(line => source.Line(line) is { } written && written == block.Line(line));
        return finding with { Fix = writtenTheSame ? fix with { File = source.Path } : null };
    }

    private static SourceFile Derived(SourceFile source, VueBlock block, string ending) => new()
    {
        Path = source.Path + ending,
        Lines = LinesOf(source, block),
        LineEnding = source.LineEnding,
        EndsWithNewline = source.EndsWithNewline,
        HasByteOrderMark = source.HasByteOrderMark,
    };
}
