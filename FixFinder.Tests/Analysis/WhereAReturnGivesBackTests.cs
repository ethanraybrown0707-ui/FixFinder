using FixFinder.Core.Analysis.Dynamic;

namespace FixFinder.Tests;

/// <summary>
/// Which of a function's returns a copy of the program prints at, when it follows a missing value back: only those that give
/// back from the function itself. A return in a function written inside it - the function given to forEach, a lambda - gives
/// back from that function; a return after other code on its line, or in a block that cannot be told apart from a function's
/// body, is not printed; and while a function has one of those, a call that printed no return is not said to have reached
/// the function's end.
/// </summary>
public class WhereAReturnGivesBackTests
{
    private static (BraceCode Code, BraceFunction Function) Read(string file, string program, string function)
    {
        var dialect = BraceBranches.DialectFor(file)!;
        var lines = program.Split('\n');
        var code = new BraceCode(dialect, lines, dialect.Blanked(lines));
        return (code, code.Unique[function]);
    }

    [Theory]
    [InlineData("members.js", "function findMember(members, wanted) {\n  for (const member of members) {\n    if (member.name === wanted) {\n      return member;\n    }\n  }\n  return null;\n}\n", "findMember", "4,7")]
    [InlineData("members.js", "function findMember(members, wanted) {\n  let index = 0;\n  while (index < members.length) {\n    if (members[index].name === wanted &&\n        members[index].active) {\n      return members[index];\n    }\n    index++;\n  }\n}\n", "findMember", "6")]
    [InlineData("members.js", "function findMember(members, wanted)\n{\n  for (const member of members)\n  {\n    if (member.name === wanted)\n    {\n      return member;\n    }\n  }\n}\n", "findMember", "7")]
    [InlineData("members.js", "function parse(text) {\n  try {\n    return JSON.parse(text);\n  } catch (error) {\n    return null;\n  } finally {\n    done();\n  }\n}\n", "parse", "3,5")]
    [InlineData("members.js", "function label(kind) {\n  switch (kind) {\n    case 1: {\n      return \"one\";\n    }\n    default:\n      return null;\n  }\n}\n", "label", "4,7")]
    [InlineData("Members.java", "    static Member find(List<Member> members, int id) {\n        for (Member member : members) {\n            if (member.id == id) {\n                return member;\n            }\n        }\n        return null;\n    }\n", "find", "4,7")]
    [InlineData("members.go", "func find(members []*Member, id int) *Member {\n\tfor _, member := range members {\n\t\tif member.ID == id {\n\t\t\treturn member\n\t\t}\n\t}\n\treturn nil\n}\n", "find", "4,7")]
    public void AReturnInTheFunctionsOwnBlocksIsPrinted(string file, string program, string function, string printed)
    {
        var (code, read) = Read(file, program, function);

        Assert.Equal(printed.Split(',').Select(int.Parse), code.Returns(read));
        Assert.False(code.ReturnsWhereNothingIsPrinted(read));
        Assert.Empty(code.ReturnsOfFunctionsWithin(read));
    }

    [Theory]
    [InlineData("members.js", "function findMember(members, wanted) {\n  members.forEach((member) => {\n    if (member.name === wanted) {\n      return member;\n    }\n  });\n}\n", "findMember", 4, 2)]
    [InlineData("members.js", "function findMember(members, wanted) {\n  members.forEach(function (member) {\n    if (member.name === wanted) {\n      return member;\n    }\n  });\n}\n", "findMember", 4, 2)]
    [InlineData("members.js", "function findMember(members, wanted) {\n  members.forEach(member =>\n  {\n    return member;\n  });\n}\n", "findMember", 4, 3)]
    [InlineData("Members.java", "    static Member find(List<Member> members, int id) {\n        members.forEach(member -> {\n            if (member.id == id) {\n                return;\n            }\n        });\n        return null;\n    }\n", "find", 4, 2)]
    [InlineData("Members.cs", "    static Member Find(List<Member> members, int id)\n    {\n        members.ForEach(member =>\n        {\n            return;\n        });\n        return null;\n    }\n", "Find", 5, 4)]
    [InlineData("members.go", "func find(members []*Member, id int) *Member {\n\tvisit := func(member *Member) {\n\t\treturn\n\t}\n\tvisit(members[0])\n\treturn nil\n}\n", "find", 3, 2)]
    [InlineData("members.php", "<?php\nfunction findMember(array $members, string $wanted) {\n    array_walk($members, function ($member) use ($wanted) {\n        return $member;\n    });\n}\n", "findMember", 4, 3)]
    [InlineData("members.dart", "Member? find(List<Member> members, int id) {\n  members.forEach((member) {\n    return;\n  });\n  return null;\n}\n", "find", 3, 2)]
    [InlineData("members.lua", "local function sortedNames(members)\n  table.sort(members, function(a, b)\n    return a.name < b.name\n  end)\nend\n", "sortedNames", 3, 2)]
    [InlineData("members.rb", "def find_member(members, wanted)\n  matches = lambda do |member|\n    return member.name == wanted\n  end\n  members.find { |member| matches.call(member) }\nend\n", "find_member", 3, 2)]
    public void AReturnInAFunctionWrittenInsideItGivesBackFromThatFunction(string file, string program, string function, int returnLine, int openedOn)
    {
        var (code, read) = Read(file, program, function);

        Assert.DoesNotContain(returnLine, code.Returns(read));
        Assert.Equal([(returnLine, openedOn)], code.ReturnsOfFunctionsWithin(read));
        Assert.False(code.ReturnsWhereNothingIsPrinted(read));
    }

    [Theory]
    [InlineData("members.php", "<?php\nfunction findMember(array $members, string $wanted) {\n    if (count($members) == 0) { error_log(\"none\"); return null; }\n    foreach ($members as $member) {\n        if ($member->name === $wanted) {\n            return $member;\n        }\n    }\n    return new Member(\"nobody\");\n}\n", "findMember", "6,9")]
    [InlineData("members.js", "function findMember(members, wanted) {\n  if (members.length === 0) { console.log(\"none\"); return null; }\n  return members.find((member) => member.name === wanted);\n}\n", "findMember", "3")]
    [InlineData("members.rs", "fn find(members: &[Member], id: u32) -> Option<&Member> {\n    if members.is_empty() {\n        return None;\n    }\n    let check = |member: &&Member| {\n        return member.id == id;\n    };\n    members.iter().find(check)\n}\n", "find", "3")]
    [InlineData("members.c", "struct member *find(struct member *members, int count, int id) {\n    if (count == 0) { puts(\"none\"); return NULL; }\n    return &members[0];\n}\n", "find", "3")]
    public void AReturnTheCopyDoesNotPrintAtStopsTheFunctionBeingSaidToHaveReachedItsEnd(string file, string program, string function, string printed)
    {
        var (code, read) = Read(file, program, function);

        Assert.Equal(printed.Split(',').Select(int.Parse), code.Returns(read));
        Assert.True(code.ReturnsWhereNothingIsPrinted(read));
    }

    /// <summary>A return straight after its if, on the same line, is the line's one statement, and the copy prints at it as at any other.</summary>
    [Theory]
    [InlineData("members.php", "<?php\nfunction findMember(array $members) {\n    if (count($members) == 0) { return null; }\n    return $members[0];\n}\n", "findMember", "3,4")]
    [InlineData("members.js", "function findMember(members) {\n  if (members.length === 0) return null;\n  return members[0];\n}\n", "findMember", "2,3")]
    [InlineData("members.c", "struct member *find(struct member *members, int count) {\n    if (count == 0) { return NULL; }\n    return &members[0];\n}\n", "find", "2,3")]
    public void AReturnOnTheLineOfItsIfIsPrintedAt(string file, string program, string function, string printed)
    {
        var (code, read) = Read(file, program, function);

        Assert.Equal(printed.Split(',').Select(int.Parse), code.Returns(read));
        Assert.False(code.ReturnsWhereNothingIsPrinted(read));
    }

    [Theory]
    [InlineData("members.rb", "def find_member(members, wanted)\n  members.each do |member|\n    return member if member.name == wanted\n  end\n  nil\nend\n", "find_member", "3")]
    [InlineData("members.lua", "local function findMember(members, wanted)\n  for _, member in ipairs(members) do\n    if member.name == wanted then\n      return member\n    end\n  end\nend\n", "findMember", "4")]
    public void AReturnInALanguageWhoseBlocksEndWithAWordIsTheFunctions(string file, string program, string function, string printed)
    {
        var (code, read) = Read(file, program, function);

        Assert.Equal(printed.Split(',').Select(int.Parse), code.Returns(read));
        Assert.False(code.ReturnsWhereNothingIsPrinted(read));
    }
}
