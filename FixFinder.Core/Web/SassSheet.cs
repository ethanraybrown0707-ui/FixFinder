using System.Text;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Web;

/// <summary>How a stylesheet loads another: @use, @forward or the older @import.</summary>
public enum SassLoadRule { Use, Forward, Import }

/// <summary>
/// One stylesheet a Sass stylesheet loads: the rule, the address as written, and for @use the namespace its members are
/// reached through - the one written after "as", or else the address's last part without a leading _ or an extension - or
/// that it is loaded "as *", lending its members with no namespace. A @forward with show, hide or as passes on only some of
/// the members, or passes them on renamed. A @use with (...) sets the module's variables it names.
/// </summary>
public sealed record SassLoad(SassLoadRule Rule, string Url, string? Namespace, bool AsStar, bool PassesOnSome, int Line)
{
    /// <summary>The variables a with (...) sets, by name as written, without the $.</summary>
    public IReadOnlyList<string> Configured { get; init; } = [];
}

/// <summary>
/// A variable or mixin a stylesheet defines: its name as written, its line and where it starts, the stretch of the stylesheet
/// it can be seen from - none for one defined at the top, or with !global, which the whole module sees - and, for one a mixin,
/// a function, a loop or an @include gives, what it is: "a parameter of the @function on line 3".
/// </summary>
public sealed record SassDefinition(string Name, int Line, int Offset, int SeenFrom = -1, int SeenTo = -1, string? GivenAs = null)
{
    public bool IsGlobal => SeenFrom < 0;

    /// <summary>Whether it is defined with !default - given its value only when it has none yet - which lets a @use with (...) set it.</summary>
    public bool IsDefault { get; init; }

    /// <summary>The name as Sass compares it: a - and an _ are the same.</summary>
    public string Key => SassSheet.KeyOf(Name);

    public bool IsSeenAt(int offset) => IsGlobal || (offset > SeenFrom && offset < SeenTo);
}

/// <summary>
/// A variable used, or a mixin included: its name, the namespace written before it, its line and where it is, and whether it
/// is in a mixin or a function - its parameters or its body - which runs only when it is called, so sees every variable the
/// module defines at its top, wherever it is defined.
/// </summary>
public sealed record SassReference(string Name, string? Namespace, int Line, int Offset, bool InsideMixinOrFunction)
{
    public string Key => SassSheet.KeyOf(Name);
}

/// <summary>An @extend: the selector it extends, as written, whether it is !optional, its line, and whether it is in a mixin's body.</summary>
public sealed record SassExtend(string Target, bool Optional, int Line, bool InsideMixinOrFunction);

/// <summary>
/// A declaration in a style rule or a mixin: its property - with the property it is nested in put before it, as Sass writes
/// font: { family: serif } out as font-family - its line and the declaration as written.
/// </summary>
public sealed record SassDeclaration(string Property, int Line, string Written);

/// <summary>
/// A stylesheet in Sass's SCSS syntax, read for what one stylesheet needs of another: the variables and mixins it defines
/// and where each can be seen, the ones it uses and includes, its @extends, the class and placeholder names its selectors
/// have - those built with &amp; from the selector around them included - its declarations, and the stylesheets it loads.
/// Comments and the insides of strings are read as nothing, except a #{} inside a string, which Sass reads as code.
/// </summary>
/// <remarks>
/// Each rule here is one Dart Sass 1.109.0 was seen keeping: a variable is used after its definition, unless it is used in a
/// mixin or a function; a variable defined in a block - a rule's, or an @if's at the top - is seen only inside that block; a
/// name's - and _ are the same; $x-$y is the variable $x- and then $y; a: followed by a space or { opens a nested property,
/// and a:hover { a rule.
/// </remarks>
public sealed partial class SassSheet
{
    private readonly List<SassLoad> _loads = [];
    private readonly List<SassDefinition> _variables = [];
    private readonly List<SassDefinition> _mixins = [];
    private readonly List<SassReference> _variablesUsed = [];
    private readonly List<SassReference> _includes = [];
    private readonly List<SassExtend> _extends = [];
    private readonly List<SassDeclaration> _declarations = [];
    private readonly HashSet<string> _selectorNames = new(StringComparer.Ordinal);

    public IReadOnlyList<SassLoad> Loads => _loads;
    public IReadOnlyList<SassDefinition> Variables => _variables;
    public IReadOnlyList<SassDefinition> Mixins => _mixins;
    public IReadOnlyList<SassReference> VariablesUsed => _variablesUsed;
    public IReadOnlyList<SassReference> Includes => _includes;
    public IReadOnlyList<SassExtend> Extends => _extends;
    public IReadOnlyList<SassDeclaration> Declarations => _declarations;

    /// <summary>Each class and placeholder its selectors name - ".button", "%card" - those &amp; builds included.</summary>
    public IReadOnlySet<string> SelectorNames => _selectorNames;

    /// <summary>Whether a selector is built with #{}, so that the names it has cannot be known without compiling it.</summary>
    public bool HasSelectorsBuilt { get; private set; }

    /// <summary>A name as Sass compares it: a - and an _ are the same, so $primary-colour and $primary_colour are one variable.</summary>
    public static string KeyOf(string name) => name.Replace('_', '-');

    /// <summary>
    /// A block: where its { and } are, what is written before the { - a selector, or an at-rule's header - and where that
    /// starts, the block it is in, and whether it is a mixin's or function's body or inside one.
    /// </summary>
    private sealed record Block(int Start, int End, string Header, int HeaderStart, Block? Parent)
    {
        public bool IsMixinOrFunction => Header.StartsWith("@mixin", StringComparison.Ordinal) || Header.StartsWith("@function", StringComparison.Ordinal);

        public bool InMixinOrFunction { get; } =
            Header.StartsWith("@mixin", StringComparison.Ordinal) || Header.StartsWith("@function", StringComparison.Ordinal) || Parent?.InMixinOrFunction == true;

        /// <summary>A nested property's block - font: { or margin: auto { - whose declarations are the property's parts.</summary>
        public string? NestedProperty => NestedPropertyHeader().Match(Header) is { Success: true } nested ? nested.Groups["property"].Value : null;

        /// <summary>What a declaration in this block is a part of: the nested properties around it, joined with -.</summary>
        public string PropertyPrefix => NestedProperty is { } property ? (Parent?.PropertyPrefix ?? "") + property + "-" : "";

        /// <summary>Whether a declaration here sets a property of an element: in a style rule or a mixin, not in @font-face or @page, whose descriptors are not properties.</summary>
        public bool HoldsProperties
        {
            get
            {
                if (NestedProperty is not null) return Parent?.HoldsProperties == true;
                if (!Header.StartsWith('@')) return true;
                if (IsMixinOrFunction) return Header.StartsWith("@mixin", StringComparison.Ordinal);
                return PassedThrough().IsMatch(Header) && Parent?.HoldsProperties == true;
            }
        }
    }

    [GeneratedRegex(@"^(?<property>[a-z][a-z0-9-]*):(?:\s|$)")]
    private static partial Regex NestedPropertyHeader();

    /// <summary>The at-rules a declaration can be in and still be a rule's: conditions, loops and the like.</summary>
    [GeneratedRegex(@"^@(?:media|supports|container|layer|include|if|else|each|for|while|at-root|content)\b")]
    private static partial Regex PassedThrough();

    [GeneratedRegex(@"^\$(?<name>[A-Za-z_][\w-]*)\s*:")]
    private static partial Regex DefinitionStart();

    [GeneratedRegex(@"(?:(?<ns>[A-Za-z_][\w-]*)\.)?\$(?<name>[A-Za-z_][\w-]*)")]
    private static partial Regex VariableWritten();

    [GeneratedRegex(@"^@(?<rule>use|forward)\s+(?<quote>[""'])(?<url>[^""']+)\k<quote>(?<rest>.*)$", RegexOptions.Singleline)]
    private static partial Regex UseOrForward();

    [GeneratedRegex(@"\bas\s+(?<namespace>\*|[A-Za-z_][\w-]*)")]
    private static partial Regex AsNamespace();

    [GeneratedRegex(@"^\s*(?:show|hide|as)\b")]
    private static partial Regex PassesOnSome();

    [GeneratedRegex(@"\$(?<name>[A-Za-z_][\w-]*)\s*:")]
    private static partial Regex ConfiguredName();

    [GeneratedRegex(@"^@import\s+(?<rest>.+)$", RegexOptions.Singleline)]
    private static partial Regex ImportRule();

    [GeneratedRegex(@"(?<quote>[""'])(?<url>[^""']+)\k<quote>")]
    private static partial Regex QuotedAddress();

    [GeneratedRegex(@"^@include\s+(?:(?<ns>[A-Za-z_][\w-]*)\.)?(?<name>[A-Za-z_][\w-]*)")]
    private static partial Regex IncludeRule();

    [GeneratedRegex(@"^@mixin\s+(?<name>[A-Za-z_][\w-]*)")]
    private static partial Regex MixinRule();

    [GeneratedRegex(@"^@extend\s+(?<target>[^!;{}]+?)\s*(?<optional>!optional)?\s*$")]
    private static partial Regex ExtendRule();

    [GeneratedRegex(@"^(?<property>-?[A-Za-z][A-Za-z0-9-]*)\s*:(?!:)")]
    private static partial Regex DeclarationStart();

    [GeneratedRegex(@"[.%](?<name>-?[A-Za-z_][\w-]*)")]
    private static partial Regex SelectorName();

    [GeneratedRegex(@"&(?<suffix>[\w-]+)")]
    private static partial Regex ParentSuffix();

    [GeneratedRegex(@"[(,]\s*\$(?<name>[A-Za-z_][\w-]*)")]
    private static partial Regex Parameter();

    /// <summary>Reads a stylesheet written in SCSS.</summary>
    public static SassSheet Read(string text)
    {
        var sheet = new SassSheet();
        var code = CodeOnly(text);
        var lineStarts = LineStarts(text);
        int LineOf(int offset)
        {
            var found = Array.BinarySearch(lineStarts, offset);
            return found >= 0 ? found + 1 : ~found;
        }

        var (blocks, innermost) = Blocks(code);
        Block? Innermost(int offset) => offset >= 0 && offset < innermost.Length && innermost[offset] >= 0 ? blocks[innermost[offset]] : null;

        // A mixin's or function's parameters are its as much as its body is: a default is worked out when it is called.
        var mixinHeaders = blocks.Where(block => block.IsMixinOrFunction).Select(block => (From: block.HeaderStart, To: block.Start)).ToList();
        bool InsideMixinOrFunction(int offset) =>
            Innermost(offset) is { InMixinOrFunction: true } || mixinHeaders.Any(header => offset >= header.From && offset < header.To);

        var notUses = new HashSet<int>();
        var namesOfBlocks = new Dictionary<Block, IReadOnlyList<string>?>();
        foreach (var (statement, start, endedBy) in Statements(code))
        {
            var written = text.Substring(start, statement.Length);
            var inBlock = Innermost(start);

            if (DefinitionStart().Match(statement) is { Success: true } defined)
            {
                var global = inBlock is null || statement.Contains("!global", StringComparison.Ordinal);
                var isDefault = statement.Contains("!default", StringComparison.Ordinal);
                sheet._variables.Add(global
                    ? new SassDefinition(defined.Groups["name"].Value, LineOf(start), start) { IsDefault = isDefault }
                    : new SassDefinition(defined.Groups["name"].Value, LineOf(start), start, inBlock!.Start, inBlock.End) { IsDefault = isDefault });
                notUses.Add(start);
            }
            else if (UseOrForward().Match(written.Trim()) is { Success: true } loaded)
            {
                var url = loaded.Groups["url"].Value;
                var rest = loaded.Groups["rest"].Value;
                var withAt = rest.IndexOf("with", StringComparison.Ordinal);
                var beforeWith = withAt >= 0 ? rest[..withAt] : rest;
                var named = AsNamespace().Match(beforeWith);
                var rule = loaded.Groups["rule"].Value == "use" ? SassLoadRule.Use : SassLoadRule.Forward;
                var asStar = rule == SassLoadRule.Use && named.Success && named.Groups["namespace"].Value == "*";
                var space = rule == SassLoadRule.Forward || asStar ? null : named.Success ? named.Groups["namespace"].Value : DefaultNamespace(url);
                var passesOnSome = rule == SassLoadRule.Forward && PassesOnSome().IsMatch(beforeWith);
                var namesSet = withAt >= 0 ? ConfiguredName().Matches(rest[withAt..]).Select(name => name.Groups["name"].Value).ToList() : [];
                sheet._loads.Add(new SassLoad(rule, url, space, asStar, passesOnSome, LineOf(start)) { Configured = namesSet });

                // A with (...) gives the module's own variables values by name; those names are not used here.
                foreach (Match configured in VariableWritten().Matches(statement)) notUses.Add(start + configured.Index);
            }
            else if (ImportRule().Match(written.Trim()) is { Success: true } imported)
            {
                foreach (Match address in QuotedAddress().Matches(imported.Groups["rest"].Value))
                    if (IsSassImport(address.Groups["url"].Value))
                        sheet._loads.Add(new SassLoad(SassLoadRule.Import, address.Groups["url"].Value, null, false, false, LineOf(start)));
            }
            else if (IncludeRule().Match(statement) is { Success: true } included)
            {
                sheet._includes.Add(new SassReference(included.Groups["name"].Value, included.Groups["ns"].Success ? included.Groups["ns"].Value : null,
                    LineOf(start), start, InsideMixinOrFunction(start)));
            }
            else if (ExtendRule().Match(statement) is { Success: true } extended)
            {
                sheet._extends.Add(new SassExtend(extended.Groups["target"].Value.Trim(), extended.Groups["optional"].Success, LineOf(start), InsideMixinOrFunction(start)));
            }
            else if (endedBy != '{' && inBlock is { HoldsProperties: true } && DeclarationStart().Match(statement) is { Success: true } declared)
            {
                var whole = written.Trim();
                sheet._declarations.Add(new SassDeclaration(inBlock.PropertyPrefix + declared.Groups["property"].Value, LineOf(start), whole));
            }
        }

        foreach (var block in blocks)
        {
            var header = block.Header;
            if (MixinRule().Match(header) is { Success: true } mixin)
            {
                // A mixin is seen by the whole module when it is defined at the top, and else only in the block it is in.
                var around = block.Parent;
                sheet._mixins.Add(around is null
                    ? new SassDefinition(mixin.Groups["name"].Value, LineOf(block.HeaderStart), block.HeaderStart)
                    : new SassDefinition(mixin.Groups["name"].Value, LineOf(block.HeaderStart), block.HeaderStart, around.Start, around.End));
                DefineParameters(sheet, block, $"a parameter of the @mixin on line {LineOf(block.HeaderStart)}", LineOf, notUses);
            }
            else if (header.StartsWith("@function", StringComparison.Ordinal))
            {
                DefineParameters(sheet, block, $"a parameter of the @function on line {LineOf(block.HeaderStart)}", LineOf, notUses);
            }
            else if (header.StartsWith("@each", StringComparison.Ordinal) || header.StartsWith("@for", StringComparison.Ordinal))
            {
                // The loop's own variables - before "in", or before "from" - are defined for its block.
                var stop = header.StartsWith("@each", StringComparison.Ordinal) ? Regex.Match(header, @"\sin\s") : Regex.Match(header, @"\sfrom\s");
                var named = stop.Success ? header[..stop.Index] : header;
                var loop = header.StartsWith("@each", StringComparison.Ordinal) ? "@each" : "@for";
                foreach (Match loopVariable in VariableWritten().Matches(named))
                {
                    var at = block.HeaderStart + loopVariable.Index;
                    sheet._variables.Add(new SassDefinition(loopVariable.Groups["name"].Value, LineOf(at), at, block.Start, block.End,
                        $"a variable of the {loop} loop on line {LineOf(block.HeaderStart)}"));
                    notUses.Add(at);
                }
            }
            else if (header.StartsWith("@include", StringComparison.Ordinal) && Regex.Match(header, @"\busing\s*\((?<parameters>[^)]*)\)") is { Success: true } usingArguments)
            {
                foreach (Match given in VariableWritten().Matches(usingArguments.Groups["parameters"].Value))
                {
                    var at = block.HeaderStart + usingArguments.Groups["parameters"].Index + given.Index;
                    sheet._variables.Add(new SassDefinition(given.Groups["name"].Value, LineOf(at), at, block.Start, block.End,
                        $"what the @include on line {LineOf(block.HeaderStart)} is given by its mixin's @content"));
                    notUses.Add(at);
                }
            }
            else if (header.StartsWith("@at-root", StringComparison.Ordinal) || !header.StartsWith('@') && block.NestedProperty is null)
            {
                if (header.Contains("#{", StringComparison.Ordinal)) sheet.HasSelectorsBuilt = true;
                if (SelectorNamesOf(block, namesOfBlocks) is { } names) sheet._selectorNames.UnionWith(names);
                else sheet.HasSelectorsBuilt = true;
            }
        }

        // Every $name left - in a value, a condition or an argument - is a use, unless it names a keyword argument: $size: 10px inside a call's ( ).
        foreach (Match used in VariableWritten().Matches(code))
        {
            var at = used.Index + (used.Groups["ns"].Success ? used.Groups["ns"].Length + 1 : 0);
            if (notUses.Contains(at) || notUses.Contains(used.Index)) continue;
            if (IsKeywordArgument(code, used.Index + used.Length, at)) continue;
            sheet._variablesUsed.Add(new SassReference(used.Groups["name"].Value, used.Groups["ns"].Success ? used.Groups["ns"].Value : null,
                LineOf(at), at, InsideMixinOrFunction(at)));
        }

        return sheet;
    }

    /// <summary>A mixin's or function's parameters - each $name at the start of one, before a default - seen in its parameters after it, and in its body.</summary>
    private static void DefineParameters(SassSheet sheet, Block block, string givenAs, Func<int, int> lineOf, HashSet<int> notUses)
    {
        var header = block.Header;
        var open = header.IndexOf('(');
        if (open < 0) return;
        foreach (Match parameter in Parameter().Matches(header[open..]))
        {
            var at = block.HeaderStart + open + parameter.Groups["name"].Index - 1;
            sheet._variables.Add(new SassDefinition(parameter.Groups["name"].Value, lineOf(at), at, at, block.End, givenAs));
            notUses.Add(at);
        }
    }

    /// <summary>Whether $name: here is a keyword argument - inside a call's or a map's ( ), followed by a colon.</summary>
    private static bool IsKeywordArgument(string code, int after, int at)
    {
        var next = after;
        while (next < code.Length && code[next] is ' ' or '\t' or '\r' or '\n') next++;
        if (next >= code.Length || code[next] != ':') return false;

        var depth = 0;
        for (var back = at - 1; back >= 0; back--)
        {
            switch (code[back])
            {
                case ')': depth++; break;
                case '(' when depth == 0: return true;
                case '(': depth--; break;
                case ';' or '{' or '}': return false;
            }
        }

        return false;
    }

    /// <summary>The most class and placeholder names one selector block is taken to have - past it, its names are taken as not known.</summary>
    private const int MostNamesInABlock = 200;

    /// <summary>
    /// The class and placeholder names a selector block has: those written, and those its &amp;-suffixes build from the selector
    /// around it - each block's worked out once - or null when there are more than the most taken, as text that is no Sass,
    /// with &amp; and . all through it, could make without end.
    /// </summary>
    private static IReadOnlyList<string>? SelectorNamesOf(Block block, Dictionary<Block, IReadOnlyList<string>?> namesOfBlocks)
    {
        if (namesOfBlocks.TryGetValue(block, out var known)) return known;

        var header = block.Header.StartsWith("@at-root", StringComparison.Ordinal) ? block.Header["@at-root".Length..] : block.Header;
        var written = header.Contains("#{", StringComparison.Ordinal) ? "" : header;
        var names = SelectorName().Matches(written).Select(name => name.Value).ToList();

        var suffixes = ParentSuffix().Matches(written);
        if (suffixes.Count > 0)
        {
            var parent = block.Parent;
            while (parent is not null && parent.Header.StartsWith('@') && !parent.Header.StartsWith("@at-root", StringComparison.Ordinal)) parent = parent.Parent;
            if (parent is not null)
            {
                if (SelectorNamesOf(parent, namesOfBlocks) is not { } parentNames) return namesOfBlocks[block] = null;
                foreach (Match suffix in suffixes)
                {
                    if (names.Count + parentNames.Count > MostNamesInABlock) return namesOfBlocks[block] = null;
                    names.AddRange(parentNames.Select(parentName => parentName + suffix.Groups["suffix"].Value));
                }
            }
        }

        return namesOfBlocks[block] = names.Count > MostNamesInABlock ? null : names;
    }

    /// <summary>The namespace @use gives a module when none is written: its address's last part, without a leading _ or an extension.</summary>
    internal static string DefaultNamespace(string url)
    {
        var last = url.Split('/', '\\')[^1];
        if (last.StartsWith("sass:", StringComparison.Ordinal)) last = last["sass:".Length..];
        var dot = last.IndexOf('.');
        if (dot > 0) last = last[..dot];
        return last.TrimStart('_');
    }

    /// <summary>Whether an @import loads a Sass stylesheet - not a plain CSS import, which Sass leaves for the browser: one ending in .css, one with a scheme, or one starting //.</summary>
    private static bool IsSassImport(string url) =>
        !url.EndsWith(".css", StringComparison.OrdinalIgnoreCase) && !url.Contains("://", StringComparison.Ordinal) && !url.StartsWith("//", StringComparison.Ordinal);

    /// <summary>
    /// The text with every comment and the inside of every string made spaces - newlines kept, so every offset and line stays
    /// where it was - except a #{} in a string, which is code. An unquoted url( ... ) is made spaces too, as its // is no comment.
    /// </summary>
    private static string CodeOnly(string text)
    {
        var code = new StringBuilder(text);
        void Blank(int from, int to)
        {
            for (var at = from; at < to && at < code.Length; at++)
                if (code[at] is not ('\n' or '\r')) code[at] = ' ';
        }

        for (var at = 0; at < text.Length;)
        {
            if (text[at] == '/' && at + 1 < text.Length && text[at + 1] == '*')
            {
                var end = text.IndexOf("*/", at + 2, StringComparison.Ordinal);
                end = end < 0 ? text.Length : end + 2;
                Blank(at, end);
                at = end;
            }
            else if (text[at] == '/' && at + 1 < text.Length && text[at + 1] == '/')
            {
                var end = text.IndexOf('\n', at);
                end = end < 0 ? text.Length : end;
                Blank(at, end);
                at = end;
            }
            else if (at + 4 <= text.Length && string.Compare(text, at, "url(", 0, 4, StringComparison.OrdinalIgnoreCase) == 0 &&
                     (at == 0 || !char.IsLetterOrDigit(text[at - 1]) && text[at - 1] != '-'))
            {
                var inside = at + 4;
                while (inside < text.Length && char.IsWhiteSpace(text[inside])) inside++;
                if (inside < text.Length && text[inside] is '"' or '\'')
                {
                    at += 4;
                    continue;
                }

                var end = text.IndexOf(')', inside);
                end = end < 0 ? text.Length : end;
                Blank(at + 4, end);
                at = end;
            }
            else if (text[at] is '"' or '\'')
            {
                var quote = text[at];
                var inside = at + 1;
                while (inside < text.Length && text[inside] != quote && text[inside] != '\n')
                {
                    if (text[inside] == '\\')
                    {
                        Blank(inside, inside + 2);
                        inside += 2;
                        continue;
                    }

                    if (text[inside] == '#' && inside + 1 < text.Length && text[inside + 1] == '{')
                    {
                        var close = MatchingBrace(text, inside + 1);
                        inside = close < 0 ? text.Length : close + 1;
                        continue;
                    }

                    Blank(inside, inside + 1);
                    inside++;
                }

                at = inside + 1;
            }
            else
            {
                at++;
            }
        }

        return code.ToString();
    }

    private static int MatchingBrace(string text, int open)
    {
        var depth = 0;
        for (var at = open; at < text.Length; at++)
        {
            if (text[at] == '{') depth++;
            else if (text[at] == '}' && --depth == 0) return at;
        }

        return -1;
    }

    /// <summary>
    /// The blocks, in the order they open, each with what is written before its { and the block it is in - a #{} is no block -
    /// and for each offset of the code, the block it is innermost in, or -1 for none.
    /// </summary>
    private static (List<Block> Blocks, int[] Innermost) Blocks(string code)
    {
        var opened = new List<(int Start, string Header, int HeaderStart, int Parent, int End)>();
        var open = new Stack<int>();
        var innermost = new int[code.Length];
        var statementStart = 0;
        var interpolation = 0;

        for (var at = 0; at < code.Length; at++)
        {
            innermost[at] = open.Count > 0 ? open.Peek() : -1;
            var character = code[at];
            if (character == '#' && at + 1 < code.Length && code[at + 1] == '{')
            {
                interpolation++;
                at++;
                innermost[at] = innermost[at - 1];
                continue;
            }

            if (character == '}' && interpolation > 0)
            {
                interpolation--;
                continue;
            }

            if (interpolation > 0) continue;

            if (character == '{')
            {
                var header = code[statementStart..at];
                var headerStart = statementStart + (header.Length - header.TrimStart().Length);
                opened.Add((at, header.Trim(), headerStart, open.Count > 0 ? open.Peek() : -1, code.Length));
                open.Push(opened.Count - 1);
                statementStart = at + 1;
            }
            else if (character == '}')
            {
                if (open.Count > 0)
                {
                    var closed = open.Pop();
                    opened[closed] = opened[closed] with { End = at };
                }

                statementStart = at + 1;
            }
            else if (character == ';')
            {
                statementStart = at + 1;
            }
        }

        // A block opens after the block it is in, so each parent is made before its children.
        var blocks = new List<Block>(opened.Count);
        foreach (var (start, header, headerStart, parent, end) in opened)
            blocks.Add(new Block(start, end, header, headerStart, parent >= 0 ? blocks[parent] : null));
        return (blocks, innermost);
    }

    /// <summary>
    /// Each statement and block header, trimmed, with where it starts and what ended it - a ;, a { or a }, or nothing at the
    /// end of the text: the text between one ;, { or } and the next, outside a #{}.
    /// </summary>
    private static IEnumerable<(string Statement, int Start, char EndedBy)> Statements(string code)
    {
        var statementStart = 0;
        var interpolation = 0;
        for (var at = 0; at <= code.Length; at++)
        {
            var endedBy = '\0';
            if (at < code.Length)
            {
                var character = code[at];
                if (character == '#' && at + 1 < code.Length && code[at + 1] == '{')
                {
                    interpolation++;
                    at++;
                    continue;
                }

                if (character == '}' && interpolation > 0)
                {
                    interpolation--;
                    continue;
                }

                if (interpolation > 0 || character is not (';' or '{' or '}')) continue;
                endedBy = character;
            }

            var piece = code[statementStart..Math.Min(at, code.Length)];
            var trimmed = piece.Trim();
            if (trimmed.Length > 0) yield return (trimmed, statementStart + (piece.Length - piece.TrimStart().Length), endedBy);
            statementStart = at + 1;
        }
    }

    private static int[] LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (var at = 0; at < text.Length; at++)
            if (text[at] == '\n') starts.Add(at + 1);
        return [.. starts];
    }
}
