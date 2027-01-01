using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>Which files a Kotlin program is built from, and the class Java is given to run.</summary>
public class KotlinProgramTests : IDisposable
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
    public void AFileOfAProjectIsBuiltWithTheProjectsSourcesAndNotItsTests()
    {
        var main = Write(Path.Combine("marks", "src", "main", "kotlin", "app", "Main.kt"), "package app\n\nfun main() = println(Student(\"Ada\").name)\n");
        var student = Write(Path.Combine("marks", "src", "main", "kotlin", "app", "Student.kt"), "package app\n\nclass Student(val name: String)\n");
        Write(Path.Combine("marks", "src", "test", "kotlin", "MainTest.kt"), "class MainTest\n");

        var layout = KotlinProgram.Of(main);

        Assert.Equal([main, student], layout.Files);
        Assert.Equal("app.MainKt", layout.MainClass);
        Assert.Equal(Path.Combine(_temp.Path, "marks"), layout.Project);
        Assert.Null(layout.JavaFolder);
    }

    [Fact]
    public void TheJavaOfAProjectIsBuiltWithItsKotlin()
    {
        var main = Write(Path.Combine("marks", "src", "main", "kotlin", "app", "Main.kt"), "package app\n\nfun main() = println(Helper.twice(2))\n");
        Write(Path.Combine("marks", "src", "main", "java", "app", "Helper.java"), "package app;\n\npublic class Helper {\n    public static int twice(int n) { return n * 2; }\n}\n");

        Assert.Equal(Path.Combine(_temp.Path, "marks", "src", "main", "java"), KotlinProgram.Of(main).JavaFolder);
    }

    [Fact]
    public void AFileAnywhereElseIsBuiltWithTheFilesBesideItThatItsCodeUses()
    {
        var grades = Write(Path.Combine("week3", "Grades.kt"), "fun main() = println(Student(\"Ada\", 70).passed())\n");
        var student = Write(Path.Combine("week3", "Student.kt"), "data class Student(val name: String, val mark: Int) {\n    fun passed() = passes(mark)\n}\n");
        var rules = Write(Path.Combine("week3", "Rules.kt"), "fun passes(mark: Int): Boolean = mark >= 40\n");
        Write(Path.Combine("week3", "Unrelated.kt"), "fun main() = println(2)\n\nfun unrelated() = 3\n");

        Assert.Equal([grades, student, rules], KotlinProgram.Of(grades).Files);
    }

    [Fact]
    public void AnotherExerciseThatDefinesTheSameNameIsAnotherProgram()
    {
        var first = Write(Path.Combine("exercises", "First.kt"), "class Shop\n\nfun main() = println(twice(2))\n");
        Write(Path.Combine("exercises", "Second.kt"), "class Shop\n\nfun twice(n: Int) = n + n\n");
        var helper = Write(Path.Combine("exercises", "Third.kt"), "fun twice(n: Int) = n * 2\n");

        Assert.Equal([first, helper], KotlinProgram.Of(first).Files);
    }

    /// <summary>A name asked of a value - names.find { } - is the value's own, and not the function of that name in another file.</summary>
    [Fact]
    public void ANameAskedOfAValueDoesNotBringInAFileUnlessThatFileAddsItToAType()
    {
        var main = Write(Path.Combine("asked", "Main.kt"), "fun main() {\n    println(listOf(1).find { it > 0 })\n    println(\"a\".shout())\n}\n");
        Write(Path.Combine("asked", "Search.kt"), "fun find(wanted: Int) = wanted\n");
        var added = Write(Path.Combine("asked", "Text.kt"), "fun String.shout() = uppercase()\n");

        Assert.Equal([main, added], KotlinProgram.Of(main).Files);
    }

    /// <summary>A package brought in by a name of its own, by every name it has, and by another name.</summary>
    [Theory]
    [InlineData("import tools.twice")]
    [InlineData("import tools.*")]
    [InlineData("import tools.twice as twice")]
    public void AFileOfAnotherPackageIsBroughtInByItsImport(string import)
    {
        var main = Write(Path.Combine("src", "Main.kt"), $"{import}\n\nfun main() = println(twice(2))\n");
        var tools = Write(Path.Combine("src", "tools", "Tools.kt"), "package tools\n\nfun twice(n: Int) = n * 2\n");
        Write(Path.Combine("src", "other", "Other.kt"), "package other\n\nfun twice(n: Int) = n + n\n");

        Assert.Equal([main, tools], KotlinProgram.Of(main).Files);
    }

    [Theory]
    [InlineData("marks.kt", "fun main() = println(1)\n", "MarksKt")]
    [InlineData("my-app.kt", "fun main() = println(1)\n", "My_appKt")]
    [InlineData("1task.kt", "fun main() = println(1)\n", "_1taskKt")]
    [InlineData("marks.kt", "package school.marks\n\nfun main(args: Array<String>) = println(1)\n", "school.marks.MarksKt")]
    [InlineData("marks.kt", "@file:JvmName(\"Marks\")\n\nfun main() = println(1)\n", "Marks")]
    [InlineData("marks.kt", "object Start {\n    @JvmStatic fun main(args: Array<String>) = println(1)\n}\n", "Start")]
    [InlineData("marks.kt", "class Start {\n    companion object {\n        @JvmStatic fun main(args: Array<String>) = println(1)\n    }\n}\n", "Start")]
    [InlineData("marks.kt", "class Before\n\nobject Start {\n    fun other() { }\n\n    @JvmStatic fun main(args: Array<String>) = println(1)\n}\n", "Start")]
    public void TheClassRunIsTheOneKotlinPutsMainIn(string file, string code, string expected) =>
        Assert.Equal(expected, KotlinProgram.Of(Write(file, code)).MainClass);
}
