using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Tests;

/// <summary>
/// What following a C program's NULL pointer reads without running anything: whether the crash was one through NULL, which
/// pointer the line read through and what it did with it, how the copy writes each type of value, each function's
/// parameters, what the C library documents as giving back NULL, and the type a declaration with no value gives a name.
/// </summary>
public class CNullOriginTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private SourceFile Program(string code, string fileName = "members.c")
    {
        var path = Path.Combine(_temp.Path, fileName);
        File.WriteAllText(path, code);
        return SourceFile.Read(path)!;
    }

    private static ParsedError Crash(string language, string type, string message) => new()
    {
        LanguageId = language,
        Confidence = 100,
        RawText = message,
        FirstLineSequence = 0,
        ExceptionType = type,
        Message = message,
        Frames = [],
    };

    [Theory]
    [InlineData("gcc", "access-violation", "access violation (0xC0000005) reading address 0x4 (a null pointer)", true)]
    [InlineData("gcc", "access-violation", "access-violation on unknown address 0x000000000004 (a null pointer)", true)]
    [InlineData("gcc", "access-violation", "access violation (0xC0000005) reading address 0x7ff612340000", false)]
    [InlineData("gcc", "int-divide-by-zero", "integer divide by zero (0xC0000094)", false)]
    [InlineData("go", "access-violation", "access violation (0xC0000005) reading address 0x4 (a null pointer)", false)]
    public void OnlyAnAccessViolationInTheFirstPageIsOneThroughNull(string language, string type, string message, bool throughNull) =>
        Assert.Equal(throughNull, CNullOrigin.ReadsThroughNull(Crash(language, type, message)));

    [Theory]
    [InlineData("struct member *found = find(list, 3);\nprintf(\"%d\\n\", found->age);", "found", "reads age from {0}")]
    [InlineData("struct member *found = find(list, 3);\nfound->age = 31;", "found", "sets age on {0}")]
    [InlineData("char *comma = strchr(line, ',');\n*comma = '\\0';", "comma", "writes where {0} points")]
    [InlineData("int *count = find_count(list);\nint total = *count + 1;", "count", "reads what {0} points to")]
    [InlineData("int *marks = load(file);\nprintf(\"%d\\n\", marks[0]);", "marks", "reads an item of {0}")]
    [InlineData("int *marks = load(file);\nmarks[0] = 5;", "marks", "stores an item in {0}")]
    [InlineData("int marks[3] = {1, 2, 3};\nprintf(\"%d\\n\", marks[0]);", null, null)]
    [InlineData("int width = 3, height = 4;\nint area = width * height;", null, null)]
    [InlineData("char *name = find_name(list, 3);\nint length = (int)strlen(name);", null, null)]
    [InlineData("struct member *first = find(list, 1);\nstruct member *second = find(list, 2);\nprintf(\"%d %d\\n\", first->age, second->age);", null, null)]
    public void WhatWasNullIsTheOnePointerTheLineReadsThrough(string body, string? name, string? doing)
    {
        var lines = body.Split('\n');
        var source = Program("int main(void) {\n    " + string.Join("\n    ", lines) + "\n    return 0;\n}\n");

        var read = CNullOrigin.Read(source, 1 + lines.Length);

        Assert.Equal(name, read?.Name);
        Assert.Equal(doing, read?.Doing);
    }

    [Fact]
    public void APointerTheFunctionIsGivenIsOneItCanReadThrough()
    {
        var source = Program("void show_age(struct member *member) {\n    printf(\"Age: %d\\n\", member->age);\n}\n");

        Assert.Equal(("member", "reads age from {0}"), CNullOrigin.Read(source, 2));
    }

    /// <summary>A C++ line is read as C's is, with C++'s types - std::string *, auto, Node* - and a method called through the pointer said as a call.</summary>
    [Theory]
    [InlineData("auto *ada = team.find(\"Ada\");\nstd::printf(\"%d\\n\", ada->age);", "ada", "reads age from {0}")]
    [InlineData("std::string *found = lookup(names, \"Ada\");\nstd::size_t length = found->size();", "found", "calls size on {0}")]
    [InlineData("Node* head = nullptr;\nhead->next = make(2);", "head", "sets next on {0}")]
    [InlineData("const std::vector<int> *marks = load(file);\nint first = (*marks)[0];", "marks", "reads what {0} points to")]
    [InlineData("int total = this->count;", null, null)]
    [InlineData("Member *first = team.find(\"Ada\");\nMember *second = team.find(\"Alan\");\nint ages = first->age + second->age;", null, null)]
    public void WhatWasNullOnACppLineIsTheOnePointerItReadsThrough(string body, string? name, string? doing)
    {
        var lines = body.Split('\n');
        var source = Program("int main() {\n    " + string.Join("\n    ", lines) + "\n    return 0;\n}\n", "members.cpp");

        var read = CNullOrigin.Read(source, 1 + lines.Length);

        Assert.Equal(name, read?.Name);
        Assert.Equal(doing, read?.Doing);
    }

    /// <summary>In C, a member called through the pointer is a pointer to a function, read from the struct.</summary>
    [Fact]
    public void AFunctionPointerCalledThroughACStructIsRead()
    {
        var source = Program("int main(void) {\n    struct shape *drawn = find_shape(shapes, 2);\n    drawn->draw(drawn);\n    return 0;\n}\n");

        Assert.Equal(("drawn", "reads draw from {0}"), CNullOrigin.Read(source, 3));
    }

    /// <summary>
    /// A C++ method written outside its class, Member *Team::find(int id), is the class's - so team.find(3), on an object the
    /// file declares as a Team, is a call to it, as it is to one written inside the class's braces.
    /// </summary>
    [Theory]
    [InlineData("class Team {\npublic:\n    Member *find(int id);\n};\n\nMember *Team::find(int id) {\n    return nullptr;\n}\n", true)]
    [InlineData("class Team {\npublic:\n    Member *find(int id) {\n        return nullptr;\n    }\n};\n", true)]
    [InlineData("class Team {\npublic:\n    Member *find(int id);\n};\n\nMember *Shelf::find(int id) {\n    return nullptr;\n}\n", false)]
    [InlineData("class Team {\npublic:\n    Member *find(int id);\n};\n\nMember *find(int id) {\n    return nullptr;\n}\n", false)]
    public void ACppMethodIsItsClassesWhereverItIsWritten(string classAndMethod, bool isTheClasses)
    {
        string[] lines = (classAndMethod + "\nint main() {\n    Team team;\n    return 0;\n}").Split('\n');
        var code = new BraceCode(CppDialect.Instance, lines, CppDialect.Instance.Blanked(lines));

        Assert.Equal("Team", code.ClassOf("team"));
        Assert.Equal(isTheClasses, code.InClass(code.Unique["find"], "Team"));
    }

    [Theory]
    [InlineData("char *", "axiom_text(name)")]
    [InlineData("const char *", "axiom_text(name)")]
    [InlineData("struct member *", "axiom_address((const void *)(name))")]
    [InlineData("int", "axiom_whole((long long)(name))")]
    [InlineData("long long", "axiom_whole((long long)(name))")]
    [InlineData("unsigned int", "axiom_count((unsigned long long)(name))")]
    [InlineData("size_t", "axiom_count((unsigned long long)(name))")]
    [InlineData("double", "axiom_real((double)(name))")]
    [InlineData("char", "axiom_letter((int)(name))")]
    [InlineData("_Bool", "axiom_truth((int)(name))")]
    public void EachTypeIsWrittenByAxiomsFunctionForIt(string type, string shown)
    {
        Assert.True(CNullOrigin.Dialect.Shows(type));
        Assert.Equal(shown, CNullOrigin.Dialect.Shown(type, "name"));
    }

    [Theory]
    [InlineData("struct member")]
    [InlineData("book_t")]
    [InlineData("union value")]
    public void AStructOrATypeTheFileNamesIsNotShown(string type) =>
        Assert.False(CNullOrigin.Dialect.Shows(type));

    [Theory]
    [InlineData("int sum(const int marks[], int count) {", "const int * marks|int count")]
    [InlineData("void show_age(struct member *member) {", "struct member * member|")]
    [InlineData("int main(void) {", "")]
    [InlineData("static int largest(int count, ...) {", "int count|")]
    public void EachParameterIsReadWithItsTypeAnArrayAsThePointerCPasses(string header, string parameters)
    {
        string[] lines = [header, "    return 0;", "}"];
        var function = Assert.Single(CNullOrigin.Dialect.Functions(CNullOrigin.Dialect.Blanked(lines)));

        Assert.Equal(parameters.Split('|', StringSplitOptions.RemoveEmptyEntries), function.Parameters.Select(parameter => $"{parameter.Type} {parameter.Name}"));
    }

    [Theory]
    [InlineData("strchr(line, ',')", "strchr gives back NULL when the character it looks for is not there.")]
    [InlineData("(char *)malloc(size)", "malloc gives back NULL when the memory asked for cannot be given.")]
    [InlineData("fopen(\"marks.txt\", \"r\")", "fopen gives back NULL when it cannot open the file.")]
    [InlineData("getenv(\"HOME\")", "getenv gives back NULL when there is no environment variable of that name.")]
    [InlineData("fgets(line, sizeof line, file)", "fgets gives back NULL at the end of the file, when nothing more was read, or when reading went wrong.")]
    [InlineData("find_member(members, 2, 3)", null)]
    [InlineData("my_strchr(line, ',')", null)]
    public void ACallTheCLibraryDocumentsAsGivingBackNullSaysWhen(string right, string? said)
    {
        string[] lines = ["int main(void) {", "    return 0;", "}"];
        var code = new BraceCode(CNullOrigin.Dialect, lines, CNullOrigin.Dialect.Blanked(lines));

        Assert.Equal(said, CNullOrigin.Dialect.Library(right, code)?.Said);
    }

    [Theory]
    [InlineData("    struct book *found;", "found", "struct book *")]
    [InlineData("    int index;", "index", "int")]
    [InlineData("    const char *title;", "title", "const char *")]
    [InlineData("    return found;", "found", null)]
    [InlineData("    int index = 0;", "index", null)]
    [InlineData("    int first, second;", "second", null)]
    public void ADeclarationWithNoValueGivesTheNamesType(string line, string name, string? type) =>
        Assert.Equal(type, CNullOrigin.Dialect.DeclaredType(line, name));

    /// <summary>C++'s types are read with their namespaces, templates and * or &amp; - and delete and throw are no types.</summary>
    [Theory]
    [InlineData("    std::string *found;", "found", "std::string *")]
    [InlineData("    Node* head;", "head", "Node*")]
    [InlineData("    const std::map<std::string, int> *counts;", "counts", "const std::map<std::string, int> *")]
    [InlineData("    delete found;", "found", null)]
    [InlineData("    throw error;", "error", null)]
    [InlineData("    return found;", "found", null)]
    public void ACppDeclarationWithNoValueGivesTheNamesType(string line, string name, string? type) =>
        Assert.Equal(type, CppDialect.Instance.DeclaredType(line, name));

    [Theory]
    [InlineData("    std::string *found = lookup(names, \"Ada\");", "found", "lookup(names, \"Ada\")")]
    [InlineData("    auto ada = team.find(\"Ada\");", "ada", "team.find(\"Ada\")")]
    [InlineData("    found = nullptr;", "found", "nullptr")]
    [InlineData("    return found = nullptr;", "found", null)]
    [InlineData("    delete found;", "found", null)]
    public void ACppLineSettingTheNameIsReadWithWhatItGives(string line, string name, string? right) =>
        Assert.Equal(right, CppDialect.Instance.Sets(name).Match(line) is { Success: true } set ? set.Groups["right"].Value : null);

    [Theory]
    [InlineData("std::strchr(line, ',')", "strchr gives back NULL when the character it looks for is not there.")]
    [InlineData("(char *)std::malloc(size)", "malloc gives back NULL when the memory asked for cannot be given.")]
    [InlineData("dynamic_cast<Dog *>(animal)", "dynamic_cast to a pointer gives back nullptr when the object it is given is not of that type.")]
    [InlineData("dynamic_cast<const Dog*>(animal)", "dynamic_cast to a pointer gives back nullptr when the object it is given is not of that type.")]
    [InlineData("static_cast<Dog *>(animal)", null)]
    [InlineData("dynamic_cast<Dog &>(animal)", null)]
    [InlineData("team.find(\"Ada\")", null)]
    public void ACallCppDocumentsAsGivingBackNullSaysWhen(string right, string? said)
    {
        string[] lines = ["int main() {", "    return 0;", "}"];
        var code = new BraceCode(CppDialect.Instance, lines, CppDialect.Instance.Blanked(lines));

        Assert.Equal(said, CppDialect.Instance.Library(right, code)?.Said);
    }
}
