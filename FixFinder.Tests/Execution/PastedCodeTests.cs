using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Covers code pasted in rather than chosen as a file: saved exactly as pasted, as the file its language needs, and
/// checked as any program is - so the lines the report names are the pasted lines.
/// </summary>
public class PastedCodeTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Folder(string relative) => Path.GetFullPath(Path.Combine(_temp.Path, relative));

    [Theory]
    [InlineData("Python", "print('hi')\n", "pasted.py")]
    [InlineData("C", "int main(void) { return 0; }\n", "pasted.c")]
    [InlineData("C++", "int main() { return 0; }\n", "pasted.cpp")]
    [InlineData("C#", "System.Console.WriteLine(1);\n", "pasted.cs")]
    [InlineData("JavaScript", "console.log(1);\n", "pasted.js")]
    [InlineData("Go", "package main\n\nfunc main() {}\n", "pasted.go")]
    [InlineData("Scala", "@main def hello() = println(1)\n", "pasted.scala")]
    [InlineData("OCaml", "let () = print_endline \"hi\"\n", "pasted.ml")]
    [InlineData("Rust", "fn main() {\n    println!(\"hi\");\n}\n", "pasted.rs")]
    [InlineData("Ruby", "puts 'hi'\n", "pasted.rb")]
    [InlineData("PHP", "<?php\necho 'hi';\n", "pasted.php")]
    [InlineData("Lua", "print('hi')\n", "pasted.lua")]
    [InlineData("Perl", "print \"hi\\n\";\n", "pasted.pl")]
    [InlineData("SQL", "SELECT 'hi';\n", "pasted.sql")]
    [InlineData("Dart", "void main() {\n  print('hi');\n}\n", "pasted.dart")]
    [InlineData("Fortran", "program hi\n  print *, 'hi'\nend program hi\n", "pasted.f90")]
    [InlineData("PowerShell", "Write-Output 'hi'\n", "pasted.ps1")]
    [InlineData("Bash", "echo 'hi'\n", "pasted.sh")]
    [InlineData("Kotlin", "fun main() {\n    println(\"hi\")\n}\n", "pasted.kt")]
    [InlineData("Swift", "print(\"hi\")\n", "main.swift")]
    [InlineData("Elixir", "IO.puts(\"hi\")\n", "pasted.exs")]
    [InlineData("Erlang", "-module(hello).\n-export([main/0]).\n\nmain() -> io:format(\"hi~n\").\n", "hello.erl")]
    [InlineData("F#", "printfn \"hi\"\n", "pasted.fsx")]
    [InlineData("TypeScript", "const total: number = 1;\n", "pasted.ts")]
    public void PastedCodeIsSavedUnderTheNameItsLanguageRunsBy(string languageName, string code, string expected) =>
        Assert.Equal(expected, PastedCode.RelativePathFor(code, CodeLanguage.All.Single(language => language.Name == languageName)));

    [Theory]
    // The public class has to be in a file of its name, under the folders of its package.
    [InlineData("package com.example.shop;\n\npublic class Till {\n}\n", @"src\com\example\shop\Till.java")]
    [InlineData("public final class Till {\n    public static void main(String[] args) {}\n}\n", "Till.java")]
    // With no public class, the one with main is the one java runs.
    [InlineData("class Item {\n}\n\nclass Shop {\n    static void main(String[] args) {}\n}\n", "Shop.java")]
    [InlineData("record Point(int x, int y) {\n}\n", "Point.java")]
    [InlineData("void main() {\n    System.out.println(1);\n}\n", "Main.java")]
    public void JavaIsSavedAsItsClassAndUnderItsPackage(string code, string expected) =>
        Assert.Equal(Path.Here(expected), PastedCode.RelativePathFor(code, CodeLanguage.Java));

    [Fact]
    public void PastedCodeIsSavedAsPastedAndNothingPastedBeforeIsLeftBesideIt()
    {
        var folder = Folder("pasted");
        var first = PastedCode.Save("class Old {\n}\n", CodeLanguage.Java, folder);

        // Line endings and all, so a line the report names is the pasted line.
        const string pasted = "public class Till {\r\n    public static void main(String[] args) {\r\n    }\r\n}\r\n";
        var second = PastedCode.Save(pasted, CodeLanguage.Java, folder);

        Assert.Equal(Path.Combine(folder, "Till.java"), second);
        Assert.Equal(pasted, File.ReadAllText(second));
        Assert.False(File.Exists(first));
    }

    [Theory]
    [InlineData("import java.util.Scanner;\n\npublic class A {\n    public static void main(String[] args) {\n        System.out.printf(\"%d\", 1);\n    }\n}\n", "Java")]
    [InlineData("using System;\n\nclass A\n{\n    static void Main()\n    {\n        Console.WriteLine(1);\n    }\n}\n", "C#")]
    [InlineData("def average(values):\n    return sum(values) / len(values)\n\nprint(average([1, 2]))\n", "Python")]
    [InlineData("#include <stdio.h>\n\nint main(void) {\n    printf(\"%d\\n\", 1);\n    return 0;\n}\n", "C")]
    [InlineData("#include <iostream>\n#include <stdio.h>\n\nint main() {\n    std::cout << 1;\n}\n", "C++")]
    // C has no iostream, so C++ it is, though C's marks are the more.
    [InlineData("#include <iostream>\n#include <stdio.h>\n\nint main() {\n    printf(\"%d\\n\", 1);\n}\n", "C++")]
    // Java's System.out.printf is not C's printf.
    [InlineData("System.out.printf(\"%d%n\", total);\n", "Java")]
    [InlineData("const total = [1, 2].reduce((a, b) => a + b);\nconsole.log(total);\n", "JavaScript")]
    [InlineData("package main\n\nimport \"fmt\"\n\nfunc main() {\n    fmt.Println(1)\n}\n", "Go")]
    [InlineData("object Marks {\n  def main(args: Array[String]): Unit = {\n    val scores = List(70, 80)\n    println(scores.sum)\n  }\n}\n", "Scala")]
    [InlineData("@main def hello(): Unit =\n  val name = \"Ada\"\n  println(\"Hello, \" + name)\n", "Scala")]
    [InlineData("let rec factorial n =\n  if n = 0 then 1 else n * factorial (n - 1)\n\nlet () = print_int (factorial 5)\n", "OCaml")]
    [InlineData("let describe mark =\n  match mark with\n  | 1 -> \"one\"\n  | _ -> \"another\";;\n", "OCaml")]
    // Rust's let is JavaScript's too, but fn, println! and let mut are Rust's alone.
    [InlineData("fn main() {\n    let mut total = 0;\n    let marks = vec![70, 80];\n    for mark in &marks {\n        total += mark;\n    }\n    println!(\"{}\", total);\n}\n", "Rust")]
    [InlineData("use std::collections::HashMap;\n\nfn main() {\n    let ages = HashMap::from([(\"Ada\", 36)]);\n    println!(\"{:?}\", ages);\n}\n", "Rust")]
    [InlineData("def total(marks)\n  marks.sum\nend\n\nputs total([70, 80])\n", "Ruby")]
    [InlineData("require_relative \"average\"\n\nmarks.each do |mark|\n  puts \"Mark: #{mark}\"\nend\n", "Ruby")]
    [InlineData("<?php\n$marks = [70, 80];\necho array_sum($marks);\n", "PHP")]
    // A function line is JavaScript's too, but <?php, echo and a $ parameter are PHP's alone.
    [InlineData("<?php\nfunction average($marks) {\n    return array_sum($marks) / count($marks);\n}\necho average([70, 80]);\n", "PHP")]
    // Lua's print is Python's too, and its end is Ruby's, but local, ipairs and .. joining text are Lua's alone.
    [InlineData("local marks = {70, 80}\nfor _, mark in ipairs(marks) do\n  print(mark)\nend\n", "Lua")]
    [InlineData("local function greet(name)\n  return \"Hello, \" .. name\nend\n\nprint(greet(\"Ada\"))\n", "Lua")]
    // A line starting $name = is PHP's too, but use strict, my and sub are Perl's alone.
    [InlineData("use strict;\nuse warnings;\n\nmy @marks = (70, 80);\nmy $total = 0;\n$total += $_ for @marks;\nprint \"$total\\n\";\n", "Perl")]
    [InlineData("sub average {\n    my @marks = @_;\n    return 0 unless @marks;\n    return $marks[0];\n}\nprint average(70), \"\\n\";\n", "Perl")]
    // Dart's print is Python's too, but void main(), a $name inside single quotes and import 'dart:...' are Dart's alone.
    [InlineData("void main() {\n  var name = 'Ada';\n  print('Hello, $name');\n}\n", "Dart")]
    [InlineData("import 'dart:math';\n\nvoid main() {\n  final int biggest = max(3, 4);\n  print(biggest);\n}\n", "Dart")]
    // A line with :: is C++'s too, but program, implicit none and print *, are Fortran's alone.
    [InlineData("program marks\n  implicit none\n  integer :: total\n  total = 10\n  print *, total\nend program marks\n", "Fortran")]
    // A line starting $marks = is PHP's too, but Write-Output, -gt and foreach ($mark in $marks) are PowerShell's alone.
    [InlineData("$marks = 70, 80\nforeach ($mark in $marks) {\n    if ($mark -gt 75) {\n        Write-Output $mark\n    }\n}\n", "PowerShell")]
    // println( is Scala's and Rust's too, and val is Scala's, but fun, listOf and when { are Kotlin's alone.
    [InlineData("fun main() {\n    val marks = listOf(70, 80)\n    for (mark in marks) {\n        println(mark)\n    }\n}\n", "Kotlin")]
    [InlineData("data class Student(val name: String, val mark: Int)\n\nfun grade(student: Student): String = when {\n    student.mark >= 70 -> \"A\"\n    else -> \"B\"\n}\n", "Kotlin")]
    // let and print( are other languages' too, but a label in a heading, guard, and a name in \( ) are Swift's alone.
    [InlineData("func grade(_ mark: Int) -> String {\n    guard mark >= 0 else { return \"none\" }\n    return mark >= 70 ? \"A\" : \"B\"\n}\n\nprint(\"Grade: \\(grade(80))\")\n", "Swift")]
    [InlineData("let marks = [70, 80]\nfor mark in marks {\n    print(\"mark \\(mark)\")\n}\n", "Swift")]
    // echo and a name with a $ are PHP's too, but [ ... ], then and fi, and do and done, are Bash's alone.
    [InlineData("name=\"Ada\"\nif [ \"$name\" = \"Ada\" ]; then\n  echo \"Hello, $name\"\nfi\n", "Bash")]
    [InlineData("#!/bin/bash\ntotal=0\nfor mark in 70 80; do\n  total=$(( total + mark ))\ndone\necho \"$total\"\n", "Bash")]
    // A line marks = [70, 80] is Python's and Ruby's too, but defmodule, IO.puts, |> and fn ... -> are Elixir's alone.
    [InlineData("defmodule Marks do\n  def total(marks), do: Enum.sum(marks)\nend\n\nIO.puts(Marks.total([70, 80]))\n", "Elixir")]
    [InlineData("marks = [70, 80]\n\nmarks\n|> Enum.map(fn mark -> mark + 5 end)\n|> IO.inspect()\n", "Elixir")]
    // end on a line of its own and #{} are Elixir's as much as Ruby's, so IO.puts settles it - and a def with no do, Ruby.
    [InlineData("marks = [70, 80, 0]\nfor mark <- marks do\n  IO.puts(\"Mark: #{mark}\")\nend\n", "Elixir")]
    [InlineData("def total(marks)\n  marks.sum\nend\n", "Ruby")]
    // A function's -> is Elixir's too, but -module, -export, io:format and ~p are Erlang's alone.
    [InlineData("-module(marks).\n-export([main/0]).\n\nmain() ->\n    Marks = [70, 80],\n    io:format(\"~p~n\", [lists:sum(Marks)]).\n", "Erlang")]
    // let and [70; 80] are OCaml's too, but printfn, let mutable and List.sum are F#'s alone.
    [InlineData("let marks = [70; 80; 90]\nlet total = List.sum marks\nprintfn \"%d\" total\n", "F#")]
    [InlineData("let mutable count = 0\nfor mark in [70; 80] do\n    count <- count + 1\nprintfn \"%d\" count\n", "F#")]
    // console.log is JavaScript's too, but a value or a parameter written with its type, and an interface, are TypeScript's alone.
    [InlineData("const marks: number[] = [70, 80];\nfunction average(values: number[]): number {\n  return values.length;\n}\nconsole.log(average(marks));\n", "TypeScript")]
    [InlineData("interface Student {\n  name: string;\n}\nconst ada: Student = { name: \"Ada\" };\nconsole.log(ada.name);\n", "TypeScript")]
    [InlineData("const name: string | null = null;\nconsole.log((name as any).length);\n", "TypeScript")]
    // All JavaScript is TypeScript: one mark of TypeScript's own outweighs any number of JavaScript's.
    [InlineData("interface Student {\n  name: string;\n}\nconst ada = JSON.parse(\"null\") as Student;\nconsole.log(ada.name);\n", "TypeScript")]
    [InlineData("const ages: Record<string, number> = { Ada: 36 };\nconsole.log(ages[\"Bob\"].toFixed(1));\n", "TypeScript")]
    // PHP ends each statement with a semicolon, and PowerShell's need none - nor do they need [int] or $word.Size() to be PHP's.
    [InlineData("$total = 10\n$count = 0\n$total / $count\n", "PowerShell")]
    [InlineData("$mark = [int]\"abc\"\n", "PowerShell")]
    [InlineData("$word = \"abc\"\n$word.Size()\n", "PowerShell")]
    [InlineData("-- The pets there are\ncreate table pets (name text);\ninsert into pets values ('Rex');\nselect name from pets;\n", "SQL")]
    [InlineData("SELECT name\nFROM customers\nORDER BY name;\n", "SQL")]
    // A query inside another language's text does not make the program SQL.
    [InlineData("import sqlite3\n\nshop = sqlite3.connect(\"shop.db\")\nrows = shop.execute(\"\"\"\n    SELECT name FROM customers\n    ORDER BY name\n\"\"\")\nfor row in rows:\n    print(row)\n", "Python")]
    // A page's tags and a stylesheet's rules are written in no other language.
    [InlineData("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n  <title>Marks</title>\n</head>\n<body>\n  <p>70</p>\n</body>\n</html>\n", "HTML")]
    [InlineData("<div class=\"card\">\n  <h2>Marks</h2>\n  <p>70</p>\n</div>\n", "HTML")]
    [InlineData(".card {\n  color: navy;\n  padding: 10px;\n}\n", "CSS")]
    [InlineData("body {\n  margin: 0;\n}\n\n@media (max-width: 600px) {\n  .menu {\n    display: none;\n  }\n}\n", "CSS")]
    public void TheLanguageIsWorkedOutFromWhatOnlyItWrites(string code, string expected) =>
        Assert.Equal(expected, PastedCode.LanguageOf(code)?.Name);

    [Theory]
    [InlineData("hello there")]
    [InlineData("x = 1\ny = 2\n")]
    // As many marks of one language as of another: which it is is the person's to say.
    [InlineData("console.log(1);\nSystem.out.println(1);\n")]
    // let with no semicolon is F#'s and OCaml's as much as JavaScript's, and failwith is both F#'s and OCaml's.
    [InlineData("let mark = 120\nif mark > 100 then failwith \"mark out of range\"\n")]
    public void CodeThatSaysNothingOfItsLanguageIsLeftForThePersonToName(string code) =>
        Assert.Null(PastedCode.LanguageOf(code));

    private async Task<CheckReport> CheckAsync(string file, CodeLanguage language)
    {
        var launch = TargetFactory.FromFile(file);
        Assert.True(launch.Ok, launch.Problem);
        output.WriteLine($"how: {launch.Explanation}");

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = language }.CheckAsync(launch);

        foreach (var finding in report.Findings) output.WriteLine($"[{finding.Kind}] {finding.Location}: {finding.Title}");
        return report;
    }

    [Fact]
    public async Task PastedJavaInAPackageIsBuiltAndItsMistakeNamedOnItsPastedLine()
    {
        if (!LocalFixLiveTests.Available("java")) return;

        var file = PastedCode.Save("""
            package shop;

            public class Till {
                public static void main(String[] args) {
                    int[] prices = {3, 4};
                    System.out.println(prices.length());
                }
            }
            """, CodeLanguage.Java, Folder("pasted-java"));

        var report = await CheckAsync(file, CodeLanguage.Java);

        var wrongLength = Assert.Single(report.Findings, finding => finding.Kind == FindingKind.Syntax);
        Assert.Equal(6, wrongLength.Line);
    }

    [Fact]
    public async Task PastedPythonIsRunAndWhereItStopsIsItsPastedLine()
    {
        if (!LocalFixLiveTests.Available("python")) return;

        var file = PastedCode.Save("marks = []\n\nprint(sum(marks) / len(marks))\n", CodeLanguage.Python, Folder("pasted-python"));

        var report = await CheckAsync(file, CodeLanguage.Python);

        var byZero = Assert.Single(report.Findings, finding => finding.Kind == FindingKind.Runtime);
        Assert.Equal(3, byZero.Line);
        Assert.StartsWith("It crashed: ZeroDivisionError", byZero.Title, StringComparison.Ordinal);
    }
}
