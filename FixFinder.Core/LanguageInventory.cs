using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using FixFinder.Core.PreciseFixes.Rules;

namespace FixFinder.Core;

/// <summary>
/// The hundred languages Axiom is being built to check as deeply as each other, and how far each has got. The list is fixed -
/// the TIOBE Index's of December 2026 - so that it cannot change to suit what is done; the order is Axiom's own. A dialect is
/// a language of its own here: that OCaml is read says nothing of Caml, nor JavaScript of JScript.
/// </summary>
public static class LanguageInventory
{
    /// <summary>Where the list of languages came from.</summary>
    public const string Source = "TIOBE Index, December 2026";

    /// <summary>One of the hundred.</summary>
    /// <param name="Number">Its place in the order they are being built in, from 1.</param>
    /// <param name="Tier">The group of the order it is in, from 1, the first to be built.</param>
    /// <param name="ReadAs">The language as Axiom reads it, or null when it reads none of it.</param>
    public sealed record Target(int Number, int Tier, string Name, CodeLanguage? ReadAs);

    private static readonly IReadOnlyList<IReadOnlyList<string>> NamesByTier =
    [
        ["Java", "Python", "JavaScript", "TypeScript", "C", "C++", "C#", "Go", "Rust", "PHP", "Kotlin", "Swift", "SQL", "Bash", "PowerShell"],
        ["Ruby", "Dart", "Scala", "Objective-C", "Lua", "R", "MATLAB", "Julia", "Perl", "Solidity", "COBOL", "Fortran", "Assembly", "Ada", "Haskell",
            "Elixir", "Erlang", "F#", "OCaml", "Groovy"],
        ["ABAP", "PL/SQL", "Transact-SQL", "Visual Basic", "Delphi/Object Pascal", "SAS", "Zig", "WebAssembly", "OpenCL", "SystemVerilog", "VHDL",
            "Clojure", "Common Lisp", "Lisp", "Prolog", "XSLT", "XQuery", "Tcl", "Apex", "Hack", "C++/CLI", "D", "Wolfram", "MQL5", "Structured Text"],
        ["Ladder Logic", "Simulink", "LabVIEW", "RPG", "X++", "OpenEdge ABL", "PL/I", "(Visual) FoxPro", "Classic Visual Basic", "VBScript",
            "MS-DOS batch", "JScript", "JScript.NET", "ActionScript", "JavaFX Script", "AppleScript", "Z shell", "Bourne shell", "C shell", "Caml"],
        ["ML", "Q", "S", "CLIPS", "GML", "Inform", "Io", "Logo", "Modula-2", "BBC BASIC", "FreeBASIC", "BlitzMax", "thinBasic", "Xojo", "xBase",
            "Cangjie", "Ch", "cT", "Programming Without Coding Technology", "Scratch"],
    ];

    /// <summary>The hundred, in the order they are being built in.</summary>
    public static IReadOnlyList<Target> Targets { get; } =
    [
        .. NamesByTier
            .SelectMany((names, tier) => names.Select(name => (Name: name, Tier: tier + 1)))
            .Select((entry, index) => new Target(index + 1, entry.Tier, entry.Name,
                CodeLanguage.All.FirstOrDefault(language => !language.IsAny && language.Name == entry.Name))),
    ];

    /// <summary>Those of the hundred Axiom reads.</summary>
    public static IReadOnlyList<Target> Read { get; } = [.. Targets.Where(target => target.ReadAs is not null)];

    /// <summary>What `axiom --languages` says of the hundred: how many are read, how many have every value followed, and which are not read.</summary>
    public static IReadOnlyList<string> Said()
    {
        var followed = LanguageCapabilities.Rows()
            .Where(row => row.CellUnder(LanguageCapabilities.OwnForm) != LanguageCapabilities.NotCovered)
            .Select(row => row.Language).ToHashSet(StringComparer.Ordinal);
        var lines = new List<string>
        {
            $"Axiom is being built to check {Targets.Count} languages as deeply as each other - those of the {Source}. It reads {Read.Count} of them today, " +
            $"and follows every value through {Read.Count(target => followed.Contains(target.Name))}. It reads none of these yet:",
        };
        lines.AddRange(Targets.Where(target => target.ReadAs is null).GroupBy(target => target.Tier)
            .Select(tier => $"  Group {tier.Key}: {string.Join(", ", tier.Select(target => target.Name))}."));
        return lines;
    }

    /// <summary>
    /// The hundred as JSON, for a program to read: each language with how many of Axiom's rules and checks read it, and what
    /// each step does for it - "yes", "no", or the kinds of file it covers. Nothing here says a language is finished: that is
    /// for its tests to show.
    /// </summary>
    public static string AsJson()
    {
        var rows = LanguageCapabilities.Rows().ToDictionary(row => row.Language, StringComparer.Ordinal);
        var rules = FixRuleRegistry.Catalogue
            .SelectMany(entry => entry.Metadata.Languages.Select(language => (language, entry.Kind)))
            .CountBy(rule => rule)
            .ToDictionary();

        var languages = new JsonArray();
        foreach (var target in Targets)
        {
            var steps = new JsonObject();
            foreach (var column in LanguageCapabilities.Columns)
                steps[column.Heading] = target.ReadAs is null ? LanguageCapabilities.NotCovered : rows[target.Name].CellUnder(column.Heading);

            languages.Add(new JsonObject
            {
                ["number"] = target.Number,
                ["group"] = target.Tier,
                ["name"] = target.Name,
                ["read"] = target.ReadAs is not null,
                ["fixRules"] = rules.GetValueOrDefault((target.Name, FixRuleRegistry.ErrorRule)),
                ["logicChecks"] = rules.GetValueOrDefault((target.Name, FixRuleRegistry.LogicCheck)),
                ["steps"] = steps,
            });
        }

        return new JsonObject { ["source"] = Source, ["read"] = Read.Count, ["languages"] = languages }
            .ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }
}
