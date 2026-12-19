using System.Text.RegularExpressions;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>JavaScript's and TypeScript's copy: each value passed through a function after the program's last line, which is there before any line runs.</summary>
internal sealed partial class JavaScriptGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } = new(["null", "undefined"], ReturnAloneGives: "undefined");

    /// <summary>function* and *name( ), which give their values bit by bit.</summary>
    [GeneratedRegex(@"function\s*\*|^\s*(?:(?:static|async)\s+)*\*")]
    private static partial Regex Generator();

    protected override bool CanBeChanged(string header, BraceFunction function, BraceCode code) => !Generator().IsMatch(header);

    protected override (string Before, string After) Passing(GivesNothing function) =>
        ($"fixFinderGave({function.Id}, \"{function.Function.Name}\", {function.Missing}, (", "))");

    /// <summary>Node.js writes a call as "at name (file:line:column)", or "at file:line:column" from the file's top level.</summary>
    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code) =>
    [
        AtTheEnd(code,
            "; function fixFinderGave(id, name, nothing, value) { const already = (globalThis.fixFinderAlready ??= new Set());" +
            " if (value === null || value === undefined || already.has(id)) return value; already.add(id);" +
            " const calls = String(new Error().stack).split(\"\\n\").map((call) => call.trim()).filter((call) => call.startsWith(\"at \"));" +
            " const at = calls.findIndex((call, index) => index > 0 && call.split(\" (\")[0].split(/[ .]/).includes(name));" +
            " const place = (call) => /\\(?([^()]*):(\\d+):\\d+\\)?$/.exec(call ?? \"\"); const ours = place(calls[at]), theirs = place(calls[at + 1]);" +
            " const file = (found) => found[1].replace(/^at (?:async )?/, \"\");" +
            " const line = at < 0 || !calls[at + 1] ? -1 : theirs && ours && file(theirs) === file(ours) ? theirs[2] : 0;" +
            $" console.error(\"{Gave}\" + id + \" \" + line + \" \" + {Dialect.Shown("", "value")});" +
            $" return globalThis.process.env.{AskedBy} === String(id) ? nothing : value; }}"),
    ];
}

/// <summary>PHP's copy: each value passed through a function after the program's last line, which PHP knows before any line runs.</summary>
internal sealed partial class PhpGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } = new(["null"], ReturnAloneGives: "null");

    protected override (string Before, string After) Passing(GivesNothing function) => ($"fixFinderGave({function.Id}, (", "))");

    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code)
    {
        var atTheEnd = AtTheEnd(code, "");
        var closed = lines[atTheEnd.Line - 1].TrimEnd().EndsWith("?>", StringComparison.Ordinal);

        yield return atTheEnd with
        {
            Text = (closed ? " <?php " : " ") +
                   "function fixFinderGave($function, $value) { static $already = [];" +
                   " if ($value === null || isset($already[$function])) return $value; $already[$function] = true;" +
                   " $calls = debug_backtrace(DEBUG_BACKTRACE_IGNORE_ARGS, 2);" +
                   " $line = count($calls) < 2 ? -1 : (isset($calls[1]['line']) && $calls[1]['file'] === $calls[0]['file'] ? $calls[1]['line'] : 0);" +
                   $" fwrite(STDERR, '{Gave}' . $function . ' ' . $line . ' ' . str_replace(\"\\n\", ' ', {Dialect.Shown("", "$value")}) . \"\\n\");" +
                   $" return getenv('{AskedBy}') === (string) $function ? null : $value; }}",
        };
    }
}

/// <summary>Dart's copy: each value passed through a function after the program's last line; dart:io, which reads what the run is asked for, is imported first.</summary>
internal sealed partial class DartGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } = new(["null"], ReturnAloneGives: "null");

    /// <summary>async* and sync*, which give their values bit by bit.</summary>
    [GeneratedRegex(@"\b(?:async|sync)\*")]
    private static partial Regex Generator();

    [GeneratedRegex(@"^\s*(?:library|part)\b")]
    private static partial Regex HasToBeFirst();

    protected override bool CanBeChanged(string header, BraceFunction function, BraceCode code) =>
        !Generator().IsMatch(header) && !code.Masked.Any(line => HasToBeFirst().IsMatch(line));

    protected override (string Before, string After) Passing(GivesNothing function) => ($"fixFinderGave({function.Id}, '{function.Function.Name}', null, (", "))");

    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code) =>
    [
        AtTheStart(code, "import 'dart:io' as fixFinderIo; "),
        AtTheEnd(code,
            " final fixFinderAlready = <int>{};" +
            " T fixFinderGave<T>(int id, String name, T nothing, T value) { if (value == null || value is Future || !fixFinderAlready.add(id)) return value;" +
            " final calls = StackTrace.current.toString().split('\\n').map((call) => RegExp(r'^#\\d+\\s+(.*?)\\s+\\((.*?):(\\d+)(?::\\d+)?\\)$').firstMatch(call)).toList();" +
            " final at = calls.indexWhere((call) => call != null && (call.group(1) == name || call.group(1)!.endsWith('.$name')));" +
            " final caller = at >= 0 && at + 1 < calls.length ? calls[at + 1] : null;" +
            " final line = caller == null ? -1 : caller.group(2) == calls[at]!.group(2) ? caller.group(3) : 0;" +
            $" final String shown = {Dialect.Shown("", "value")};" +
            $" print('{Gave}$id $line ${{shown.replaceAll('\\n', ' ')}}');" +
            $" return fixFinderIo.Platform.environment['{AskedBy}'] == '$id' ? nothing : value; }}"),
    ];
}

/// <summary>
/// Lua's copy: each value passed through a global function put before the program's first line. A value given back by a
/// call of another function may be more than one, and is then given on as it is.
/// </summary>
internal sealed partial class LuaGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } = new(["nil"], ReturnAloneGives: "nil", EndsTheValue: BlockGoesOn(), NotOneValue: AFunction());

    [GeneratedRegex(@"\b(?:end|else|elseif|until)\b")]
    private static partial Regex BlockGoesOn();

    /// <summary>A function written where it is given back, which ends at an end of its own.</summary>
    [GeneratedRegex(@"\bfunction\b")]
    private static partial Regex AFunction();

    protected override (string Before, string After) Passing(GivesNothing function) => ($"fixFinderGave({function.Id}, ", ")");

    /// <summary>
    /// Lua forgets a function whose last act is to return what another gives it - a tail call - so the call under Axiom's is
    /// then the line the program's function was called from; from inside a for, whose iterator has to be closed first, it does not.
    /// </summary>
    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code) =>
    [
        AtTheStart(code, Dialect.BeforeTheFirstLine +
            " fixFinderAlready = {}; function fixFinderGave(id, ...) local value = ...;" +
            " if select(\"#\", ...) ~= 1 or value == nil or fixFinderAlready[id] then return ... end; fixFinderAlready[id] = true;" +
            " local this = debug.getinfo(1, \"St\"); local caller = debug.getinfo(this.istailcall and 2 or 3, \"Sl\");" +
            " local line = not caller and -1 or caller.short_src == this.short_src and caller.currentline or 0;" +
            $" io.stderr:write(\"{Gave}\" .. id .. \" \" .. line .. \" \" .. fixFinderShow(value) .. \"\\n\");" +
            $" if os.getenv(\"{AskedBy}\") == tostring(id) then return nil end; return value end; "),
    ];
}

/// <summary>Ruby's copy: each value passed through a method put before the program's first line of code; a method gives back its last line.</summary>
internal sealed partial class RubyGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } =
        new(["nil"], ReturnAloneGives: "nil", EndsTheValue: Modifier(), LastLineGivesBack: true, ValueAlone: NameAlone(), NotOneValue: ABlock());

    /// <summary>return member if found: the if decides whether the return runs, and is no part of what it gives.</summary>
    [GeneratedRegex(@"(?<=\s)(?:if|unless|while|until|rescue)\b")]
    private static partial Regex Modifier();

    [GeneratedRegex(@"^(?!(?:end|else|ensure|begin|next|break|redo|retry|yield|super|raise)$)[a-z_@$][\w@]*$")]
    private static partial Regex NameAlone();

    /// <summary>A block that ends on a later line, in a language whose blocks end with a word.</summary>
    [GeneratedRegex(@"^\s*(?:case|if|unless|begin|while|until|for|def)\b|\bdo\b|<<|^%")]
    private static partial Regex ABlock();

    /// <summary>return if x then a else b end gives back a or b; it is not a return alone that an if decides.</summary>
    protected override bool CanBeChanged(string header, BraceFunction function, BraceCode code) =>
        !Enumerable.Range(function.Header, function.End - function.Header).Any(line => ReturnOfAnIf().IsMatch(code.Masked[line - 1]));

    [GeneratedRegex(@"\breturn\s+(?:if|unless|case|begin)\b.*\b(?:then|end)\b")]
    private static partial Regex ReturnOfAnIf();

    protected override (string Before, string After) Passing(GivesNothing function) => ($"fixfinder_gave({function.Id}, \"{function.Function.Name}\", (", "))");

    /// <summary>The first line of code, past any comment written between =begin and =end.</summary>
    private static int FirstLineOfCode(BraceCode code)
    {
        var inAComment = false;

        for (var line = 1; line <= code.Masked.Count; line++)
        {
            var text = code.Masked[line - 1];
            if (text.StartsWith("=begin", StringComparison.Ordinal)) inAComment = true;
            else if (text.StartsWith("=end", StringComparison.Ordinal)) inAComment = false;
            else if (!inAComment && text.Trim().Length > 0) return line;
        }

        return 1;
    }

    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code) =>
    [
        new LineChange(FirstLineOfCode(code), 0, 0,
            "$fixfinder_already = {}; def fixfinder_gave(id, name, value); return value if value.nil? || $fixfinder_already[id]; $fixfinder_already[id] = true;" +
            " calls = caller_locations(1); at = calls.index { |call| call.base_label == name && !call.label.start_with?(\"block\") };" +
            " called = at && calls[at + 1]; line = called.nil? ? -1 : called.path == calls[0].path ? called.lineno : 0;" +
            $" $stderr.puts(\"{Gave}#{{id}} #{{line}} \" + {Dialect.Shown("", "value")}.gsub(\"\\n\", \" \"));" +
            $" ENV[\"{AskedBy}\"] == id.to_s ? nil : value; end; "),
    ];
}

/// <summary>
/// Perl's copy: each single value passed through a sub after the program's last line of code, which Perl knows before any line
/// runs. A list, and what gives a list where one is asked for, is not read: what it gives depends on how it was called.
/// </summary>
internal sealed partial class PerlGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } =
        new(["undef"], ReturnAloneGives: "undef", EndsTheValue: Modifier(), LastLineGivesBack: true, ValueAlone: ScalarAlone(), NotOneValue: AList());

    [GeneratedRegex(@"(?<=\s)(?:if|unless|for|foreach|while|until)\b")]
    private static partial Regex Modifier();

    [GeneratedRegex(@"^\$[A-Za-z_]\w*$")]
    private static partial Regex ScalarAlone();

    [GeneratedRegex(@"^\s*(?:[@%(*&]|(?:map|grep|sort|reverse|keys|values|split|localtime|gmtime|wantarray|caller|each|unpack|do|eval|qw)\b)")]
    private static partial Regex AList();

    protected override (string Before, string After) Passing(GivesNothing function)
    {
        var alone = function.Places.First(place => place.Missing is not null).Value is null;
        return ($"main::fixfinder_gave({function.Id}, {(alone ? 1 : 0)}, ", ")");
    }

    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code) =>
    [
        AtTheEnd(code,
            "; sub main::fixfinder_gave { no strict; no warnings; my ($id, $alone, @values) = @_; return wantarray ? @values : $values[-1] if @values != 1;" +
            " my $value = $values[0]; return $value if !defined $value || $main::fixfinder_already{$id}++;" +
            " my @call = caller(1); my $here = (caller(0))[1]; my $line = !@call ? -1 : $call[1] eq $here ? $call[2] : 0;" +
            $" my $shown = {Dialect.Shown("", "$value")}; $shown =~ s/\\n/ /g;" +
            $" print STDERR '{Gave}' . $id . ' ' . $line . ' ' . $shown . \"\\n\";" +
            $" return $value if ($ENV{{{AskedBy}}} // '') ne $id; return if $alone; return undef; }}"),
    ];
}

/// <summary>
/// PowerShell's copy: a function gives back everything it writes and does not keep, so the whole function is run by one of
/// Axiom's own put in its place after it, which gives on what it gave.
/// </summary>
internal sealed partial class PowerShellGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } = new(["$null"], ReturnAloneGives: "$null", LastLineGivesBack: true, ValueAlone: VariableAlone());

    [GeneratedRegex(@"^\$[A-Za-z_]\w*$")]
    private static partial Regex VariableAlone();

    /// <summary>A function that reads what is piped into it, which a call with its arguments alone would not give it.</summary>
    [GeneratedRegex(@"\$_\b|\$input\b|\bValueFromPipeline|^\s*(?:begin|process|end)\s*\{", RegexOptions.IgnoreCase)]
    private static partial Regex ReadsWhatIsPiped();

    protected override bool CanBeChanged(string header, BraceFunction function, BraceCode code) =>
        !Enumerable.Range(function.Header, function.End - function.Header + 1).Any(line => ReadsWhatIsPiped().IsMatch(code.Masked[line - 1]));

    protected override (string Before, string After) Passing(GivesNothing function) => ("", "");

    protected override IEnumerable<LineChange> ChangesTo(GivesNothing function, IReadOnlyList<string> lines, BraceCode code)
    {
        var (id, name) = (function.Id, function.Function.Name);

        yield return new LineChange(function.Function.End, code.Masked[function.Function.End - 1].TrimEnd().Length, 0,
            $"; ${{function:fixFinderReal{id}}} = ${{function:{name}}}; function {name} {{ $fixFinderValue = fixFinderReal{id} @args;" +
            $" if ($null -eq $fixFinderValue -or $global:fixFinderAlready{id}) {{ return $fixFinderValue }}; $global:fixFinderAlready{id} = $true;" +
            " $fixFinderLine = $(if ($MyInvocation.ScriptName -eq $PSCommandPath) { $MyInvocation.ScriptLineNumber } else { 0 });" +
            $" [Console]::Error.WriteLine('{Gave}{id} ' + $fixFinderLine + ' ' + ({Dialect.Shown("", "$fixFinderValue")}));" +
            $" if ($env:{AskedBy} -eq '{id}') {{ return $null }}; return $fixFinderValue }}");
    }

    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code) => [];
}
