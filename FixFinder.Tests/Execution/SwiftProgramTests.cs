using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>Which files a Swift program is built from, alone, beside others, and in a package.</summary>
public class SwiftProgramTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Write(string relative, string text)
    {
        var path = Path.Combine(_temp.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void AFileIsBuiltWithTheFilesBesideItThatItsCodeUses()
    {
        var main = Write(Path.Combine("week3", "main.swift"), "print(Student(mark: 70).passed())\n");
        var student = Write(Path.Combine("week3", "Student.swift"), "struct Student {\n    let mark: Int\n\n    func passed() -> Bool { passes(mark) }\n}\n");
        var rules = Write(Path.Combine("week3", "Rules.swift"), "func passes(_ mark: Int) -> Bool { mark >= 40 }\n");
        Write(Path.Combine("week3", "Unrelated.swift"), "func unrelated() -> Int { 3 }\n");

        Assert.Equal([main, student, rules], SwiftProgram.Of(main).Files);
    }

    /// <summary>A file that starts nothing is run by the main.swift that uses it, and is still the first file of its program.</summary>
    [Fact]
    public void AFileThatStartsNothingIsRunByTheMainThatUsesIt()
    {
        var main = Write(Path.Combine("week3", "main.swift"), "print(passes(70))\n");
        var rules = Write(Path.Combine("week3", "Rules.swift"), "func passes(_ mark: Int) -> Bool { mark >= 40 }\n");

        Assert.Equal([rules, main], SwiftProgram.Of(rules).Files);
    }

    [Fact]
    public void AnotherExerciseIsAnotherProgram()
    {
        var first = Write(Path.Combine("exercises", "first.swift"), "struct Shop { }\n\nprint(twice(2))\n");
        Write(Path.Combine("exercises", "second.swift"), "func twice(_ n: Int) -> Int { n + n }\n\nprint(twice(3))\n");
        Write(Path.Combine("exercises", "third.swift"), "struct Shop { }\n\nfunc twice(_ n: Int) -> Int { n }\n");
        var helper = Write(Path.Combine("exercises", "twice.swift"), "func twice(_ n: Int) -> Int { n * 2 }\n");

        Assert.Equal([first, helper], SwiftProgram.Of(first).Files);
    }

    /// <summary>A name only its own file sees does not bring that file in, and neither does a part of a value that happens to have a function's name.</summary>
    [Fact]
    public void APrivateNameAndAPartOfAValueBringNoFileIn()
    {
        var main = Write(Path.Combine("asked", "main.swift"), "print([1].count, \"a\".shout())\n");
        Write(Path.Combine("asked", "Count.swift"), "func count() -> Int { 1 }\n");
        Write(Path.Combine("asked", "Hidden.swift"), "private func print(_ text: String) { }\n");
        var added = Write(Path.Combine("asked", "Text.swift"), "extension String {\n    func shout() -> String { uppercased() }\n}\n");

        Assert.Equal([main, added], SwiftProgram.Of(main).Files);
    }

    private const string Package =
        """
        // swift-tools-version: 6.0
        import PackageDescription

        let package = Package(
            name: "Marks",
            dependencies: [.package(url: "https://github.com/apple/swift-argument-parser", from: "1.5.0")],
            targets: [
                .target(name: "Rules"),
                .target(name: "Grades", dependencies: ["Rules"]),
                .executableTarget(name: "marks-tool", dependencies: ["Grades", .product(name: "ArgumentParser", package: "swift-argument-parser")]),
                .testTarget(name: "GradesTests", dependencies: ["Grades"]),
            ],
            swiftLanguageModes: [.v5]
        )
        """;

    [Fact]
    public void AFileOfAPackageIsBuiltWithItsTargetAndTheTargetsThatNeeds()
    {
        Write(Path.Combine("Marks", "Package.swift"), Package);
        var main = Write(Path.Combine("Marks", "Sources", "marks-tool", "main.swift"), "import Grades\n\nprint(grade(70), shown)\n");
        var shown = Write(Path.Combine("Marks", "Sources", "marks-tool", "Shown.swift"), "let shown = true\n");
        var grades = Write(Path.Combine("Marks", "Sources", "Grades", "Grades.swift"), "import Rules\n\npublic func grade(_ mark: Int) -> String { passes(mark) ? \"pass\" : \"fail\" }\n");
        var rules = Write(Path.Combine("Marks", "Sources", "Rules", "Rules.swift"), "public func passes(_ mark: Int) -> Bool { mark >= 40 }\n");
        Write(Path.Combine("Marks", "Tests", "GradesTests", "GradesTests.swift"), "import Testing\n");

        var layout = SwiftProgram.Of(main);

        Assert.Equal([main, shown], layout.Files);
        Assert.Equal((Path.Combine(_temp.Path, "Marks"), "marks_tool", "5"), (layout.Folder, layout.Name, layout.LanguageMode));
        Assert.Equal(["Rules", "Grades"], layout.Modules.Select(module => module.Name));
        Assert.Equal([rules, grades], layout.Modules.SelectMany(module => module.Files));
        Assert.Contains(layout.Outside, outside => outside.Contains("ArgumentParser", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("@main\nstruct Start {\n    static func main() { print(1) }\n}\n", true)]
    [InlineData("print(1)\n", false)]
    [InlineData("// @main is not used here\nprint(1)\n", false)]
    public void AFileAloneThatStartsAtATypeIsToldApartFromAScript(string code, bool startsAtAType) =>
        Assert.Equal(startsAtAType, SwiftProgram.Of(Write("Start.swift", code)).StartsAtATypeAlone);
}
