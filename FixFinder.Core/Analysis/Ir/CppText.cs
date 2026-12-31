namespace FixFinder.Core.Analysis.Ir;

/// <summary>What C's and C++'s text does that other languages' does not.</summary>
public static class CppText
{
    /// <summary>Whether a text has a 0 after its last letter that may be read: word[word.size()] is '\0' in C++, and "ab"[2] in C.</summary>
    public static bool EndsInAZero(SourceLanguage language) => language is SourceLanguage.C or SourceLanguage.Cpp;

    /// <summary>The methods of C++'s std::string that leave it as it is. The others - push_back, append, erase - change it where it stands.</summary>
    public static IReadOnlySet<string> OnlyReads { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "size", "length", "capacity", "max_size", "empty", "c_str", "data", "at", "front", "back", "begin", "end", "cbegin", "cend",
        "rbegin", "rend", "crbegin", "crend", "substr", "copy", "compare", "starts_with", "ends_with", "contains", "find", "rfind",
        "find_first_of", "find_last_of", "find_first_not_of", "find_last_not_of",
    };
}
