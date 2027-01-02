namespace FixFinder.Core.Analysis.Frontends;

/// <summary>What an #if asks, answered as the compiler on this computer answers it: for Windows, and for the modules Swift brings there.</summary>
internal static class SwiftWaysAsked
{
    /// <summary>The modules Swift 6 for Windows comes with.</summary>
    private static readonly HashSet<string> Modules = new(StringComparer.Ordinal)
    {
        "Swift", "Foundation", "FoundationEssentials", "FoundationInternationalization", "FoundationNetworking", "FoundationXML", "Dispatch", "WinSDK", "ucrt", "CRT",
        "Synchronization", "RegexBuilder", "Observation", "Distributed", "Cxx", "CxxStdlib", "_Concurrency", "_StringProcessing", "_Differentiation", "Builtin",
    };

    /// <summary>What the compiler knows of and does only where it is asked to: #if hasFeature(StrictConcurrency).</summary>
    private static readonly HashSet<string> OnlyWhenAskedFor = new(StringComparer.Ordinal)
    {
        "StrictConcurrency", "ExistentialAny", "ConciseMagicFile", "BareSlashRegexLiterals", "ForwardTrailingClosures", "ImportObjcForwardDeclarations",
        "DisableOutwardActorInference", "DeprecateApplicationMain", "IsolatedDefaultValues", "GlobalConcurrency", "InferSendableFromCaptures", "ImplicitOpenExistentials",
        "RegionBasedIsolation", "DynamicActorIsolation", "NonfrozenEnumExhaustivity", "GlobalActorIsolatedTypesUsability", "MemberImportVisibility",
        "InternalImportsByDefault", "NonisolatedNonsendingByDefault", "InferIsolatedConformances", "Embedded",
    };

    private static readonly (int, int) ReadsSwift = (6, 4);

    /// <summary>Swift reads a file by version 5's rules unless it is told otherwise, and says so when it is asked.</summary>
    private static readonly (int, int) ByTheRulesOf = (5, 10);

    public static bool Holds(IReadOnlyList<SwiftToken> tokens, int from, int to)
    {
        var at = from;

        bool Either()
        {
            var holds = Both();
            while (at < to && tokens[at].Text == "||")
            {
                at++;
                holds |= Both();
            }

            return holds;
        }

        bool Both()
        {
            var holds = One();
            while (at < to && tokens[at].Text == "&&")
            {
                at++;
                holds &= One();
            }

            return holds;
        }

        bool One()
        {
            if (at >= to) return false;

            var token = tokens[at++];
            if (token.Text == "!") return !One();
            if (token.Text == "(")
            {
                var holds = Either();
                at++;
                return holds;
            }

            if (at >= to || tokens[at].Text != "(") return token.Text == "true" || token.Text.StartsWith('$') && !OnlyWhenAskedFor.Contains(token.Text[1..]);

            var (start, open) = (++at, 1);
            while (at < to && open > 0)
            {
                open += tokens[at].Text switch { "(" => 1, ")" => -1, _ => 0 };
                at++;
            }

            var asked = tokens.Skip(start).Take(at - 1 - start).Select(each => each.Text).ToList();
            return asked.Count > 0 && Answer(token.Text, asked);
        }

        return Either();
    }

    private static bool Answer(string what, List<string> asked) => what switch
    {
        "os" or "platform" => asked[0] == "Windows",
        "arch" => asked[0] == "x86_64",
        "_pointerBitWidth" => asked[^1] == "64",
        "_endian" => asked[0] == "little",
        "_runtime" => asked[0] == "_Native",
        "canImport" => Modules.Contains(asked[0]),
        "swift" or "_compiler_version" => IsNoOlder(what == "swift" ? ByTheRulesOf : ReadsSwift, asked),
        "compiler" => IsNoOlder(ReadsSwift, asked),
        "hasFeature" => !OnlyWhenAskedFor.Contains(asked[0]),
        "hasAttribute" => true,
        _ => false,
    };

    private static bool IsNoOlder((int Major, int Minor) has, List<string> asked)
    {
        if (asked.Count < 2) return false;
        var parts = string.Concat(asked.Skip(1)).Split('.');
        if (!int.TryParse(parts[0], out var major)) return false;
        var minor = parts.Length > 1 && int.TryParse(parts[1], out var said) ? said : 0;
        var order = (has.Major, has.Minor).CompareTo((major, minor));
        return asked[0] switch { ">=" => order >= 0, "<" => order < 0, ">" => order > 0, "<=" => order <= 0, _ => false };
    }
}
