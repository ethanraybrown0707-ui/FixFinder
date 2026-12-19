using FixFinder.Core.Analysis.Dynamic;

namespace FixFinder.Tests;

/// <summary>
/// The lines a copy of the program cannot simply print after: the one statement of an if, else, for or while written without
/// braces, which gets braces around it and the print so the print runs only when it does; and a line giving a variable a
/// value somewhere else than a line of its own - after which nothing is printed, so which line last set it is not said.
/// </summary>
public class UnprintedSetTests
{
    private static BraceDialect DialectOf(string file) => BraceBranches.DialectFor(file)!;

    private static int? LoneStatementStart(string file, string code, int line)
    {
        var dialect = DialectOf(file);
        var lines = code.Split('\n');
        return BraceCode.LoneStatementStart(dialect, dialect.Blanked(lines), line);
    }

    [Theory]
    [InlineData("if (found)\n    best = member;\n", 2, 4)]
    [InlineData("for (const member of members)\n    if (member.age > 100)\n        best = member;\n", 3, 8)]
    [InlineData("if (member.age > 100 &&\n        member.name !== \"\")\n    best = member;\n", 3, 4)]
    [InlineData("if (other) {\n} else if (found)\n    best = member;\n", 3, 4)]
    [InlineData("if (found) {\n} else\n    best = member;\n", 3, 4)]
    [InlineData("if (found) best = other;\nelse best = member;\n", 2, 5)]
    [InlineData("if (found) {\n    best = other;\n} else best = member;\n", 3, 7)]
    [InlineData("do\n    best = next();\nwhile (best != null);\n", 2, 4)]
    [InlineData("while (queue.length > 0)\n    best = queue.pop();\n", 2, 4)]
    public void TheOneStatementOfAnIfElseForOrWhileWithoutBracesIsFound(string code, int line, int statementStart) =>
        Assert.Equal(statementStart, LoneStatementStart("members.js", code, line));

    [Theory]
    [InlineData("members.js", "if (found) {\n    best = member;\n}\n", 2)]
    [InlineData("members.js", "let best = null;\nbest = member;\n", 2)]
    [InlineData("members.js", "const total = add(first,\n    second)\nbest = member\n", 3)]
    [InlineData("members.js", "if (found)\n{\n    best = member;\n}\n", 3)]
    [InlineData("members.js", "} else {\n    best = member;\n", 2)]
    [InlineData("members.rb", "if found\n  best = member\nend\n", 2)]
    public void AStatementOfItsOwnIsNotOne(string file, string code, int line) =>
        Assert.Null(LoneStatementStart(file, code, line));

    [Fact]
    public void ThePrintAfterSuchAStatementGoesInsideBracesWithItAndBeforeItsComment()
    {
        var dialect = DialectOf("members.js");
        string[] lines = ["for (const member of members)", "    if (member.age > 100)", "        best = member; // the oldest"];
        var marks = new BraceMissingValue.Marks(dialect, lines, dialect.Blanked(lines));

        marks.After(3, "say(best);", dialect.StatementsEndInSemicolons);

        Assert.Equal("        { best = member; say(best); } // the oldest", marks.Lines[2]);
    }

    [Fact]
    public void AnElseWithItsStatementOnItsLineKeepsTheElseOutsideTheBraces()
    {
        var dialect = DialectOf("Program.cs");
        string[] lines = ["        if (newest) chosen = Find(members);", "        else chosen = members[0];"];
        var marks = new BraceMissingValue.Marks(dialect, lines, dialect.Blanked(lines));

        marks.After(2, "Say(1);", dialect.StatementsEndInSemicolons);
        marks.After(2, "Say(2);", dialect.StatementsEndInSemicolons);

        Assert.Equal("        else { { chosen = members[0]; Say(1); } Say(2); }", marks.Lines[1]);
    }

    [Fact]
    public void AStatementOfItsOwnHasThePrintPutAfterItAsBefore()
    {
        var dialect = DialectOf("members.js");
        string[] lines = ["if (found) {", "    best = member;", "}"];
        var marks = new BraceMissingValue.Marks(dialect, lines, dialect.Blanked(lines));

        marks.After(2, "say(best);", dialect.StatementsEndInSemicolons);

        Assert.Equal("    best = member; say(best);", marks.Lines[1]);
    }

    [Theory]
    [InlineData("pick.js", "function pick(members) {\n  let chosen = null;\n  if (members.length > 0) chosen = members[0];\n  return chosen;\n}\n", "chosen", true)]
    [InlineData("pick.js", "function pick(reader) {\n  let line = null;\n  while ((line = reader.next()) !== null) {\n  }\n  return line;\n}\n", "line", true)]
    [InlineData("pick.js", "function show(member = null) {\n  return member.name;\n}\n", "member", true)]
    [InlineData("pick.js", "function pick(members) {\n  let chosen = null;\n  chosen ??= members[0];\n  return chosen;\n}\n", "chosen", true)]
    [InlineData("pick.js", "function pick(members) {\n  let chosen = null;\n  chosen = members[0];\n  return chosen;\n}\n", "chosen", false)]
    [InlineData("pick.js", "function show(member) {\n  if (member == null || member === other) {\n  }\n  return member.name;\n}\n", "member", false)]
    [InlineData("Pick.cs", "class Picker {\n  Member Pick(Dictionary<int, Member> members) {\n    members.TryGetValue(2, out var chosen);\n    return chosen;\n  }\n}\n", "chosen", true)]
    [InlineData("pick.go", "func pick(data []byte) *Member {\n\tvar chosen *Member\n\tjson.Unmarshal(data, &chosen)\n\treturn chosen\n}\n", "chosen", true)]
    [InlineData("pick.go", "func pick(members map[int]*Member) *Member {\n\tvar chosen *Member\n\tchosen, found := members[2]\n\tfmt.Println(found)\n\treturn chosen\n}\n", "found", true)]
    [InlineData("pick.go", "func pick(members []*Member) *Member {\n\tvar chosen *Member\n\tfmt.Println(&chosen.Name)\n\treturn chosen\n}\n", "chosen", false)]
    [InlineData("fill.go", "func fill(best *Member, members []*Member) {\n\tif len(members) > 0 {\n\t\t*best = *members[0]\n\t}\n}\n", "best", false)]
    [InlineData("fill.go", "func fill(best *Member, members []*Member) {\n\tif len(members) > 0 { *best = *members[0] }\n}\n", "best", false)]
    [InlineData("fill.go", "func fill(members []*Member) int {\n\tvar best, total *int = nil, nil\n\tif len(members) > 0 { total = count(members) }\n\treturn *total\n}\n", "total", true)]
    [InlineData("pick.pl", "sub oldest {\n    my $best = undef;\n    foreach my $member (@_) {\n        $best = $member if $member->{age} > 100;\n    }\n    return $best;\n}\n", "$best", true)]
    [InlineData("names.c", "int main(void) {\n    char *comma = strchr(line, ',');\n    *comma = '\\0';\n    return 0;\n}\n", "comma", false)]
    [InlineData("names.c", "int main(void) {\n    char *comma = strchr(line, ',');\n    if (comma != NULL) *comma = '\\0';\n    return 0;\n}\n", "comma", false)]
    [InlineData("names.c", "int main(void) {\n    char *comma = strchr(line, ',');\n    if (comma == NULL) return 1;\n    else *comma = ' ';\n    return 0;\n}\n", "comma", false)]
    [InlineData("names.c", "int main(void) {\n    int *first = NULL, *second = NULL;\n    return *second;\n}\n", "second", true)]
    [InlineData("members.c", "int oldest(struct member *members, int count) {\n    struct member *found = NULL;\n    if (count > 0) found = &members[0];\n    return found->age;\n}\n", "found", true)]
    [InlineData("members.c", "int oldest(FILE *file) {\n    struct member *found = NULL;\n    read_member(file, &found);\n    return found->age;\n}\n", "found", true)]
    [InlineData("members.c", "int oldest(FILE *file) {\n    struct member *found = first(file);\n    scanf(\"%d\", &found->age);\n    return found->age;\n}\n", "found", false)]
    public void ALineGivingTheNameAValueThatTheCopyCannotPrintAfterIsFound(string file, string code, string name, bool found)
    {
        var dialect = DialectOf(file);
        var lines = code.Split('\n');
        var read = new BraceCode(dialect, lines, dialect.Blanked(lines));

        Assert.Equal(found, read.SetWhereNothingIsPrinted(name, read.FunctionAround(2)));
    }
}
