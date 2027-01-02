using System.Text.RegularExpressions;
using FixFinder.Core;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// What a program does when a function of its own that can give back nothing does so, in each language a copy of the program
/// is written in: the copy is built and run, once as the program is and once for each function. Each row is what the runs
/// gave on this computer when these were written; a computer without the language passes it over.
/// </summary>
public partial class WhatIfMissingLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The file, the program, and what was said of each of its functions that can give back nothing.</summary>
    public static TheoryData<string, string, string[]> Programs => new()
    {
        {
            "main.c",
            "#include <stdio.h>\n#include <string.h>\n\nstruct member {\n    const char *name;\n    int age;\n};\n\nstatic struct member *find_member(struct member *team, int count, const char *name)\n{\n    for (int i = 0; i < count; i++)\n        if (strcmp(team[i].name, name) == 0) return &team[i];\n    return NULL;\n}\n\nconst char *grade(int mark)\n{\n    if (mark >= 70) {\n        return \"A\";\n    }\n    return NULL;\n}\n\nint main(void)\n{\n    struct member team[] = { { \"Ada\", 36 }, { \"Alan\", 41 } };\n    struct member *ada = find_member(team, 2, \"Ada\");\n    printf(\"%d\\n\", ada->age);\n    const char *given = grade(75);\n    if (given != NULL) printf(\"%s\\n\", given);\n    return 0;\n}\n",
            [
                "`find_member` gives back NULL on line 13, `return NULL;`. In a copy of the program in which the first of its calls to give back a value, which gave back an address, gave back NULL instead, the program stopped on line 28 with access violation (0xC0000005) reading address 0x8 (a null pointer) - as it is, it runs to its end.",
                "`grade` gives back NULL on line 21, `return NULL;`. In a copy of the program in which the first of its calls to give back a value, which gave back `\"A\"`, gave back NULL instead, the program still ended without an error.",
            ]
        },
        {
            "main.cpp",
            "#include <cstdio>\n#include <cstring>\n\nstruct Member {\n    const char *name;\n    int age;\n};\n\nclass Team {\npublic:\n    Member members[2] = { { \"Ada\", 36 }, { \"Alan\", 41 } };\n    Member *find(const char *name);\n};\n\nMember *Team::find(const char *name)\n{\n    for (int i = 0; i < 2; i++)\n        if (std::strcmp(members[i].name, name) == 0) return &members[i];\n    return nullptr;\n}\n\nconst char *grade(int mark)\n{\n    if (mark >= 70) {\n        return \"A\";\n    }\n    return NULL;\n}\n\nint main()\n{\n    Team team;\n    Member *ada = team.find(\"Ada\");\n    std::printf(\"%d\\n\", ada->age);\n    const char *given = grade(75);\n    if (given != nullptr) std::printf(\"%s\\n\", given);\n    return 0;\n}\n",
            [
                "`find` gives back nullptr on line 19, `return nullptr;`. In a copy of the program in which the first of its calls to give back a value, which gave back an address, gave back nullptr instead, the program stopped on line 34 with access violation (0xC0000005) reading address 0x8 (a null pointer) - as it is, it runs to its end.",
                "`grade` gives back NULL on line 27, `return NULL;`. In a copy of the program in which the first of its calls to give back a value, which gave back `\"A\"`, gave back NULL instead, the program still ended without an error.",
            ]
        },
        {
            "shelf.cpp",
            "#include <cstdio>\n#include <string>\n#include <vector>\n\nclass Shelf {\n    std::vector<std::string> titles{\"Dune\", \"Emma\"};\npublic:\n    std::string *title(int at) {\n        if (at < 0 || at > 1) return nullptr;\n        return &titles[at];\n    }\n};\n\ntemplate <typename T>\nT *first(std::vector<T> &items) {\n    if (items.empty()) return nullptr;\n    return &items[0];\n}\n\nint main()\n{\n    Shelf shelf;\n    std::printf(\"%zu\\n\", shelf.title(0)->size());\n    std::vector<int> marks{40, 55};\n    int *lowest = first(marks);\n    std::printf(\"%d\\n\", lowest != nullptr ? *lowest : -1);\n    return 0;\n}\n",
            [
                "`title` gives back nullptr on line 9, `if (at < 0 || at > 1) return nullptr;`. In a copy of the program in which the first of its calls to give back a value, which gave back an address, gave back nullptr instead, the program stopped on line 23 with access violation (0xC0000005) reading address 0x8 (a null pointer) - as it is, it runs to its end.",
                "`first` gives back nullptr on line 16, `if (items.empty()) return nullptr;`. In a copy of the program in which the first of its calls to give back a value, which gave back an address, gave back nullptr instead, the program still ended without an error.",
            ]
        },
        {
            "Program.cs",
            "using System;\nusing System.Collections.Generic;\n\nvar team = new List<Member> { new(\"Ada\", 36), new(\"Alan\", 41) };\n\nMember? FindMember(List<Member> members, string name)\n{\n    foreach (var member in members)\n    {\n        if (member.Name == name) return member;\n    }\n    return null;\n}\n\nvar ada = FindMember(team, \"Ada\");\nConsole.WriteLine(ada!.Name.ToUpper());\nConsole.WriteLine(Marks.FirstEven(new[] { 3, 4 })!.Value);\nConsole.WriteLine(Marks.Of(\"ada\")?.Length ?? 0);\n\nrecord Member(string Name, int Age);\n\nstatic class Marks\n{\n    public static int? FirstEven(int[] numbers)\n    {\n        foreach (var number in numbers)\n            if (number % 2 == 0) return number;\n        return null;\n    }\n\n    public static string? Of(string name)\n    {\n        if (name == \"\") return null;\n        return \"marks of \" + name; // text\n    }\n}\n",
            [
                "`FindMember` gives back null on line 12, `return null;`. In a copy of the program in which its call on line 15, which gave back `Member { Name = Ada, Age = 36 }`, gave back null instead, the program stopped on line 16 with NullReferenceException: Object reference not set to an instance of an object - as it is, it runs to its end.",
                "`FirstEven` gives back null on line 28, `return null;`. In a copy of the program in which its call on line 17, which gave back `4`, gave back null instead, the program stopped on line 17 with InvalidOperationException: Nullable object must have a value - as it is, it runs to its end.",
                "`Of` gives back null on line 33, `if (name == \"\") return null;`. In a copy of the program in which its call on line 18, which gave back `\"marks of ada\"`, gave back null instead, the program still ended without an error.",
            ]
        },
        {
            "main.dart",
            "class Member {\n  final String name;\n  final int age;\n  Member(this.name, this.age);\n}\n\nMember? findMember(List<Member> team, String name) {\n  for (final member in team) {\n    if (member.name == name) return member;\n  }\n  return null;\n}\n\nint? firstEven(List<int> numbers) {\n  for (final number in numbers) {\n    if (number % 2 == 0) {\n      return number;\n    }\n  }\n  return null;\n}\n\nvoid main() {\n  final team = [Member('Ada', 36), Member('Alan', 41)];\n  final ada = findMember(team, 'Ada');\n  print(ada!.name.toUpperCase());\n  print(firstEven([3, 4]) ?? 'none');\n}\n",
            [
                "`findMember` gives back null on line 11, `return null;`. In a copy of the program in which its call on line 25, which gave back `Instance of 'Member'`, gave back null instead, the program stopped on line 26 with Null check operator used on a null value - as it is, it runs to its end.",
                "`firstEven` gives back null on line 20, `return null;`. In a copy of the program in which its call on line 27, which gave back `4`, gave back null instead, the program still ended without an error.",
            ]
        },
        {
            "main.go",
            "package main\n\nimport (\n\t\"errors\"\n\t\"fmt\"\n)\n\ntype Member struct {\n\tName string\n\tAge  int\n}\n\nfunc findMember(team []*Member, name string) *Member {\n\tfor _, member := range team {\n\t\tif member.Name == name {\n\t\t\treturn member\n\t\t}\n\t}\n\treturn nil\n}\n\nfunc check(age int) error {\n\tif age > 40 {\n\t\treturn errors.New(\"too old\")\n\t}\n\treturn nil\n}\n\nfunc pair(name string) (*Member, error) {\n\treturn nil, nil\n}\n\nfunc main() {\n\tteam := []*Member{{\"Ada\", 36}, {\"Alan\", 41}}\n\tada := findMember(team, \"Ada\")\n\tfmt.Println(ada.Name)\n\tif err := check(41); err != nil {\n\t\tfmt.Println(err)\n\t}\n\t_, _ = pair(\"Ada\")\n}\n",
            [
                "`findMember` gives back nil on line 19, `return nil`. In a copy of the program in which its call on line 35, which gave back `&{Name:\"Ada\" Age:36}`, gave back nil instead, the program stopped on line 36 with runtime error: invalid memory address or nil pointer dereference - as it is, it runs to its end.",
                "`check` gives back nil on line 26, `return nil`. In a copy of the program in which its call on line 37, which gave back `too old`, gave back nil instead, the program still ended without an error.",
            ]
        },
        {
            "Main.java",
            "import java.util.*;\n\npublic class Main {\n    record Member(String name, int age) {}\n\n    static class Book {\n        String title = \"Dune\";\n    }\n\n    // Finds a member by name.\n    static Member findMember(List<Member> team, String name) {\n        for (Member member : team) {\n            if (member.name().equals(name)) return member; // found\n        }\n        return null;\n    }\n\n    static Optional<Integer> firstEven(int[] numbers) {\n        for (int number : numbers) {\n            if (number % 2 == 0) {\n                return Optional.of(number);\n            }\n        }\n        return Optional.empty();\n    }\n\n    static int[] marksOf(String name) {\n        if (name.isEmpty()) return null;\n        return new int[] { 40, 55 };\n    }\n\n    static Book book(boolean there) {\n        return there\n            ? new Book()\n            : null;\n    }\n\n    static Book lent(boolean there) {\n        if (!there) {\n            return null;\n        }\n        return new Book();\n    }\n\n    public static void main(String[] args) {\n        List<Member> team = List.of(new Member(\"Ada\", 36), new Member(\"Alan\", 41));\n        Member ada = findMember(team, \"Ada\");\n        System.out.println(ada.name().toUpperCase());\n        System.out.println(firstEven(new int[] { 3, 4 }).get());\n        System.out.println(marksOf(\"ada\").length);\n        System.out.println(book(true).title);\n        Book lent = lent(true);\n        if (lent != null) System.out.println(lent.title);\n    }\n}\n",
            [
                "`findMember` gives back null on line 15, `return null;`. In a copy of the program in which its call on line 47, which gave back `Member[name=Ada, age=36]`, gave back null instead, the program stopped on line 48 with NullPointerException: Cannot invoke \"Main$Member.name()\" because \"ada\" is null - as it is, it runs to its end.",
                "`firstEven` gives back Optional.empty() on line 24, `return Optional.empty();`. In a copy of the program in which its call on line 49, which gave back `Optional[4]`, gave back Optional.empty() instead, the program stopped on line 49 with NoSuchElementException: No value present - as it is, it runs to its end.",
                "`marksOf` gives back null on line 28, `if (name.isEmpty()) return null;`. In a copy of the program in which its call on line 50, which gave back `[40, 55]`, gave back null instead, the program stopped on line 50 with NullPointerException: Cannot read the array length because the return value of \"Main.marksOf(String)\" is null - as it is, it runs to its end.",
                "`lent` gives back null on line 40, `return null;`. In a copy of the program in which its call on line 52, which gave back an object of `Book`, gave back null instead, the program still ended without an error.",
            ]
        },
        {
            "members.js",
            "const team = [{ name: \"Ada\", age: 36 }, { name: \"Alan\", age: 41 }];\n\nfunction findMember(members, name) {\n  for (const member of members) {\n    if (member.name === name) return member;\n  }\n  return null;\n}\n\nconst firstEven = (numbers) => {\n  for (const number of numbers) {\n    if (number % 2 === 0) {\n      return number\n    }\n  }\n  return\n}\n\nclass Shelf {\n  constructor(books) {\n    this.books = books;\n  }\n\n  find(title) {\n    const found = this.books.filter((book) => {\n      return book.title === title;\n    });\n    if (found.length === 0) return undefined;\n    return {\n      title: found[0].title,\n      pages: found[0].pages,\n    };\n  }\n}\n\nconst ada = findMember(team, \"Ada\");\nconsole.log(ada.name.toUpperCase());\nconsole.log(firstEven([3, 4]) + 1);\nconst shelf = new Shelf([{ title: \"Dune\", pages: 412 }]);\nconsole.log(shelf.find(\"Dune\").pages);\n",
            [
                "`findMember` gives back null on line 7, `return null;`. In a copy of the program in which its call on line 36, which gave back `{\"name\":\"Ada\",\"age\":36}`, gave back null instead, the program stopped on line 37 with TypeError: Cannot read properties of null (reading 'name') - as it is, it runs to its end.",
                "`firstEven` gives back undefined on line 16, `return`. In a copy of the program in which its call on line 38, which gave back `4`, gave back undefined instead, the program still ended without an error.",
                "`find` gives back undefined on line 28, `if (found.length === 0) return undefined;`. In a copy of the program in which its call on line 40, which gave back `{\"title\":\"Dune\",\"pages\":412}`, gave back undefined instead, the program stopped on line 40 with TypeError: Cannot read properties of undefined (reading 'pages') - as it is, it runs to its end.",
            ]
        },
        {
            "main.lua",
            "local Shelf = {}\n\nlocal function find_member(team, name)\n  for _, member in ipairs(team) do\n    if member.name == name then return member end\n  end\n  return nil\nend\n\nfunction Shelf.price(prices, item)\n  if prices[item] then\n    return prices[item]\n  end\n  return nil\nend\n\nlocal team = { { name = \"Ada\", age = 36 }, { name = \"Alan\", age = 41 } }\nlocal ada = find_member(team, \"Ada\")\nprint(ada.name:upper())\nprint(Shelf.price({ plum = 3 }, \"plum\") * 2)\n",
            [
                "`find_member` gives back nil on line 7, `return nil`. In a copy of the program in which its call on line 18, which gave back `{age = 36, name = \"Ada\"}`, gave back nil instead, the program stopped on line 19 with runtime error: attempt to index a nil value (local 'ada') - as it is, it runs to its end.",
                "`price` gives back nil on line 14, `return nil`. In a copy of the program in which its call on line 20, which gave back `3`, gave back nil instead, the program stopped on line 20 with runtime error: attempt to perform arithmetic on a nil value - as it is, it runs to its end.",
            ]
        },
        {
            "main.pl",
            "use strict;\nuse warnings;\n\nsub find_member {\n    my ($team, $name) = @_;\n    foreach my $member (@$team) {\n        return $member if $member->{name} eq $name;\n    }\n    return undef;\n}\n\nsub price_of {\n    my ($prices, $item) = @_;\n    if (exists $prices->{$item}) {\n        return $prices->{$item};\n    }\n    return;\n}\n\nmy $team = [ { name => \"Ada\", age => 36 }, { name => \"Alan\", age => 41 } ];\nmy $ada = find_member($team, \"Ada\");\nprint uc($ada->{name}), \"\\n\";\nmy $price = price_of({ plum => 3 }, \"plum\");\nprint $price * 2, \"\\n\";\n",
            [
                "`find_member` gives back undef on line 9, `return undef;`. In a copy of the program in which its call on line 21, which gave back `{'age' => 36,'name' => 'Ada'}`, gave back undef instead, the program printed a warning on line 22 and carried on to its end: Use of uninitialized value in uc - as it is, it prints none.",
                "`price_of` gives back undef on line 17, `return;`. In a copy of the program in which its call on line 23, which gave back `3`, gave back undef instead, the program printed a warning on line 24 and carried on to its end: Use of uninitialized value $price in multiplication (*) - as it is, it prints none.",
            ]
        },
        {
            "members.php",
            "<?php\nclass Member {\n    public function __construct(public string $name, public int $age) {}\n    public function greeting(): string { return \"Hello \" . $this->name; }\n}\n\nfunction findMember(array $team, string $name): ?Member {\n    foreach ($team as $member) {\n        if ($member->name === $name) return $member;\n    }\n    return null;\n}\n\nfunction priceOf(array $prices, string $item) {\n    if (isset($prices[$item])) {\n        return $prices[$item];\n    }\n    return;\n}\n\n$team = [new Member(\"Ada\", 36), new Member(\"Alan\", 41)];\necho findMember($team, \"Ada\")->greeting(), \"\\n\";\necho priceOf([\"plum\" => 3], \"plum\") * 2, \"\\n\";\n",
            [
                "`findMember` gives back null on line 11, `return null;`. In a copy of the program in which its call on line 22, which gave back `Member {\"name\":\"Ada\",\"age\":36}`, gave back null instead, the program stopped on line 22 with Error: Call to a member function greeting() on null - as it is, it runs to its end.",
                "`priceOf` gives back null on line 18, `return;`. In a copy of the program in which its call on line 23, which gave back `3`, gave back null instead, the program still ended without an error.",
            ]
        },
        {
            "main.ps1",
            "function Find-Member {\n    param($Team, $Name)\n    foreach ($member in $Team) {\n        if ($member.Name -eq $Name) { return $member }\n    }\n    return $null\n}\n\nfunction Get-Price($Prices, $Item) {\n    if ($Prices.ContainsKey($Item)) {\n        return $Prices[$Item]\n    }\n    $null\n}\n\n$team = @([pscustomobject]@{ Name = 'Ada'; Age = 36 }, [pscustomobject]@{ Name = 'Alan'; Age = 41 })\n$ada = Find-Member -Team $team -Name 'Ada'\nWrite-Output $ada.Name.ToUpper()\n$price = Get-Price @{ plum = 3 } 'plum'\nWrite-Output ($price * 2)\n",
            [
                "`Find-Member` gives back $null on line 6, `return $null`. In a copy of the program in which its call on line 17, which gave back `{\"Name\":\"Ada\",\"Age\":36}`, gave back $null instead, the program printed an error on line 18 and carried on to its end: RuntimeException: You cannot call a method on a null-valued expression - as it is, it prints none.",
                "`Get-Price` gives back $null on line 13, `$null`. In a copy of the program in which its call on line 19, which gave back `3`, gave back $null instead, the program still ended without an error.",
            ]
        },
        {
            "team.exs",
            "defmodule Team do\n  def find_member([], _name), do: nil\n  def find_member([member | rest], name) do\n    if member.name == name do\n      member\n    else\n      find_member(rest, name)\n    end\n  end\nend\n\ndefmodule Shelf do\n  def price(prices, item) do\n    case Map.fetch(prices, item) do\n      {:ok, price} -> price\n      :error -> nil\n    end\n  end\nend\n\nteam = [%{name: \"Ada\", age: 36}, %{name: \"Alan\", age: 41}]\nalan = Team.find_member(team, \"Alan\")\nIO.puts(\"Alan is #{alan.age}\")\nprices = %{\"pen\" => 3}\ntotal = Shelf.price(prices, \"pen\") * 2\nIO.puts(\"Total #{total}\")\n",
            [
                // Alan is found by find_member's call to itself, which is its last expression: a tail call, which leaves no frame to say where it was made.
                "`find_member` gives back nil on line 2, `def find_member([], _name), do: nil`. In a copy of the program in which the first of its calls to give back a value, which gave back `%{name: \"Alan\", age: 41}`, gave back nil instead, the program stopped on line 23 with BadMapError: expected a map, got: nil - as it is, it runs to its end.",
                "`price` gives back nil on line 16, `:error -> nil`. In a copy of the program in which its call on line 25, which gave back `3`, gave back nil instead, the program stopped on line 25 with ArithmeticError: bad argument in arithmetic expression: nil * 2 - as it is, it runs to its end.",
            ]
        },
        {
            "main.rb",
            "# frozen_string_literal: true\nMember = Struct.new(:name, :age)\n\ndef find_member(team, name)\n  team.each do |member|\n    return member if member.name == name\n  end\n  nil\nend\n\nclass Shelf\n  def initialize(prices)\n    @prices = prices\n  end\n\n  def price(item)\n    return nil unless @prices.key?(item)\n\n    found = @prices[item]\n    found\n  end\nend\n\nteam = [Member.new(\"Ada\", 36), Member.new(\"Alan\", 41)]\nada = find_member(team, \"Ada\")\nputs ada.name.upcase\nputs Shelf.new({ \"plum\" => 3 }).price(\"plum\") * 2\n",
            [
                "`find_member` gives back nil on line 8, `nil`. In a copy of the program in which its call on line 25, which gave back `#<struct Member name=\"Ada\", age=36>`, gave back nil instead, the program stopped on line 26 with NoMethodError: undefined method `name' for nil - as it is, it runs to its end.",
                "`price` gives back nil on line 17, `return nil unless @prices.key?(item)`. In a copy of the program in which its call on line 27, which gave back `3`, gave back nil instead, the program stopped on line 27 with NoMethodError: undefined method `*' for nil - as it is, it runs to its end.",
            ]
        },
        {
            "main.rs",
            "#[derive(Debug)]\nstruct Member {\n    name: String,\n    age: u32,\n}\n\nfn find_member<'a>(team: &'a [Member], name: &str) -> Option<&'a Member> {\n    for member in team {\n        if member.name == name {\n            return Some(member);\n        }\n    }\n    None\n}\n\nfn first_even(numbers: &[i32]) -> Option<i32> {\n    for number in numbers {\n        if number % 2 == 0 { return Some(*number); }\n    }\n    None\n}\n\nfn main() {\n    let team = vec![Member { name: String::from(\"Ada\"), age: 36 }];\n    let ada = find_member(&team, \"Ada\").unwrap();\n    println!(\"{} {}\", ada.name, ada.age);\n    if let Some(even) = first_even(&[3, 4]) {\n        println!(\"{}\", even);\n    }\n}\n",
            [
                "`find_member` gives back None on line 13, `None`. In a copy of the program in which its call on line 25, which gave back `Some(Member { name: \"Ada\", age: 36 })`, gave back None instead, the program stopped on line 25 with panic: called `Option::unwrap()` on a `None` value - as it is, it runs to its end.",
                "`first_even` gives back None on line 20, `None`. In a copy of the program in which its call on line 27, which gave back `Some(4)`, gave back None instead, the program still ended without an error.",
            ]
        },
        {
            "Main.scala",
            "case class Member(name: String, age: Int)\n\nobject Main {\n  def findMember(team: List[Member], name: String): Member = {\n    for (member <- team) {\n      if (member.name == name) return member\n    }\n    null\n  }\n\n  def firstEven(numbers: List[Int]): Option[Int] = {\n    for (number <- numbers) {\n      if (number % 2 == 0) return Some(number)\n    }\n    None\n  }\n\n  def main(args: Array[String]): Unit = {\n    val team = List(Member(\"Ada\", 36), Member(\"Alan\", 41))\n    val ada = findMember(team, \"Ada\")\n    println(ada.name.toUpperCase)\n    println(firstEven(List(3, 4)).get)\n  }\n}\n",
            [
                "`findMember` gives back null on line 8, `null`. In a copy of the program in which its call on line 20, which gave back `Member(Ada,36)`, gave back null instead, the program stopped on line 21 with NullPointerException: Cannot invoke \"Member.name()\" because \"ada\" is null - as it is, it runs to its end.",
                "`firstEven` gives back None on line 15, `None`. In a copy of the program in which its call on line 22, which gave back `Some(4)`, gave back None instead, the program stopped on line 22 with NoSuchElementException: None.get - as it is, it runs to its end.",
            ]
        },
        {
            "members.ts",
            "interface Member {\n  name: string;\n  age: number;\n}\n\nconst team: Member[] = [{ name: \"Ada\", age: 36 }];\n\nfunction findMember(members: Member[], name: string): Member | null {\n  for (const member of members) {\n    if (member.name === name) return member;\n  }\n  return null;\n}\n\nasync function load(name: string): Promise<Member | undefined> {\n  if (name === \"\") return undefined;\n  return team[0];\n}\n\nconst ada = findMember(team, \"Ada\");\nconsole.log(ada!.name.toUpperCase());\nload(\"Ada\").then((member) => console.log(member!.age));\n",
            [
                "`findMember` gives back null on line 12, `return null;`. In a copy of the program in which its call on line 20, which gave back `{\"name\":\"Ada\",\"age\":36}`, gave back null instead, the program stopped on line 21 with TypeError: Cannot read properties of null (reading 'name') - as it is, it runs to its end.",
                "`load` gives back undefined on line 16, `if (name === \"\") return undefined;`. In a copy of the program in which its call on line 22, which gave back `{\"name\":\"Ada\",\"age\":36}`, gave back undefined instead, the program stopped on line 22 with TypeError: Cannot read properties of undefined (reading 'age') - as it is, it runs to its end.",
            ]
        },
        {
            "team.erl",
            "-module(team).\n-export([main/0]).\n\nfind([], _Name) -> undefined;\nfind([{Name, Age} | _], Name) -> {Name, Age};\nfind([_ | Rest], Name) ->\n    find(Rest, Name).\n\nprice(Prices, Item) ->\n    case maps:find(Item, Prices) of\n        {ok, Price} -> Price;\n        error -> undefined\n    end.\n\nseat(Taken, Seat) ->\n    case lists:member(Seat, Taken) of\n        true -> false;\n        false -> {ok, Seat}\n    end.\n\nnickname(_Name) -> undefined;\nnickname(Name) -> Name.\n\nmain() ->\n    {_, Age} = find([{\"Ada\", 36}, {\"Alan\", 41}], \"Alan\"),\n    io:format(\"Alan is ~p~n\", [Age]),\n    Total = price(#{pen => 3}, pen) * 2,\n    io:format(\"Total ~p~n\", [Total]),\n    Seat = seat([1, 2], 3),\n    io:format(\"Seat ~p~n\", [Seat]),\n    io:format(\"Known as ~p~n\", [nickname(\"Ada\")]).\n",
            [
                "`find` gives back undefined on line 4, `find([], _Name) -> undefined;`. In a copy of the program in which the first of its calls to give back a value, which gave back `{\"Alan\",41}`, gave back undefined instead, the program stopped on line 25 with badmatch: no match of right hand side value undefined - as it is, it runs to its end.",
                "`price` gives back undefined on line 12, `error -> undefined`. In a copy of the program in which its call on line 27, which gave back `3`, gave back undefined instead, the program stopped on line 27 with badarith: an error occurred when evaluating an arithmetic expression - as it is, it runs to its end.",
                "`seat` gives back false on line 17, `true -> false;`. In a copy of the program in which its call on line 29, which gave back `{ok,3}`, gave back false instead, the program still ended without an error.",
                "`nickname` gives back undefined on line 21, `nickname(_Name) -> undefined;`. None of its calls gave back anything else when the program ran, so undefined in place of a value was not tried.",
            ]
        },
        {
            "team.fsx",
            "type Member = { Name: string; Age: int }\n\nlet team = [ { Name = \"Ada\"; Age = 36 }; { Name = \"Alan\"; Age = 41 } ]\n\nlet findMember name members =\n    match List.filter (fun person -> person.Name = name) members with\n    | found :: _ -> Some found\n    | [] -> None\n\nlet rec firstEven numbers =\n    match numbers with\n    | [] -> None\n    | number :: _ when number % 2 = 0 -> Some number\n    | _ :: rest -> firstEven rest\n\nlet priceOf item =\n    if item = \"pen\" then Some 3\n    else None\n\nlet nickname = function\n    | \"Augusta\" -> Some \"Ada\"\n    | _ -> None\n\nlet ada = findMember \"Ada\" team\nprintfn \"Ada is %d\" ada.Value.Age\nprintfn \"First even %d\" (firstEven [ 3; 4; 5 ] |> Option.get)\n\nmatch priceOf \"pen\" with\n| Some price -> printfn \"A pen is %d\" price\n| None -> printfn \"No pens\"\n\nprintfn \"%s\" (nickname \"Alan\" |> Option.defaultValue \"no nickname\")\n",
            [
                "`findMember` gives back None on line 8, `| [] -> None`. In a copy of the program in which its call on line 24, which gave back `Some { Name = \"Ada\" Age = 36 }`, gave back None instead, the program stopped on line 25 with NullReferenceException: Object reference not set to an instance of an object - as it is, it runs to its end.",
                "`firstEven` gives back None on line 12, `| [] -> None`. In a copy of the program in which its call on line 14, which gave back `Some 4`, gave back None instead, the program stopped on line 26 with ArgumentException: The option value was None (Parameter 'option') - as it is, it runs to its end.",
                "`priceOf` gives back None on line 18, `else None`. In a copy of the program in which its call on line 28, which gave back `Some 3`, gave back None instead, the program still ended without an error.",
                "`nickname` gives back None on line 22, `| _ -> None`. None of its calls gave back anything else when the program ran, so None in place of a value was not tried.",
            ]
        },
    };

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task WhatTheProgramDidWithNothingIsSaid(string fileName, string code, string[] said)
    {
        if (Written(fileName, code) is not { } program) return;

        var tried = await WhatIfMissing.TryAsync(program, null, CancellationToken.None);

        foreach (var function in tried) output.WriteLine(function);
        Assert.Equal(said, tried.Select(InTheseWords));
        Assert.Equal(code, File.ReadAllText(program));
    }

    /// <summary>A whole check of a program that runs to its end gives what was tried in its report.</summary>
    [Fact]
    public async Task ACheckOfAProgramThatRunsToItsEndSaysWhatItDidWithNothing()
    {
        var row = Programs.First(row => (string)row[0] == "members.js");
        if (Written((string)row[0], (string)row[1]) is not { } program) return;

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()).CheckAsync(TargetFactory.FromFile(program));

        Assert.Equal((string[])row[2], report.WhatIf);
    }

    /// <summary>The copy is given what was typed into the program, and a program that stops as it is has nothing tried.</summary>
    [Theory]
    [InlineData("ada\n", "`markOf` gives back undefined on line 2, `if (!(name in marks)) return undefined;`. In a copy of the program in which its call on line 7, which gave back `70`, gave back undefined instead, the program stopped on line 8 with TypeError: Cannot read properties of undefined (reading 'toFixed') - as it is, it runs to its end.")]
    [InlineData("nobody\n", null)]
    public async Task WhatWasTypedInIsTypedIntoTheCopyToo(string typed, string? said)
    {
        const string code = "function markOf(marks, name) {\n  if (!(name in marks)) return undefined;\n  return marks[name];\n}\n\nconst typed = require(\"fs\").readFileSync(0, \"utf8\").trim();\nconst mark = markOf({ ada: 70, alan: 64 }, typed);\nconsole.log(mark.toFixed(1));\n";
        if (Written("typed.js", code) is not { } program) return;

        Assert.Equal(said is null ? [] : [said], await WhatIfMissing.TryAsync(program, typed, CancellationToken.None));
    }

    /// <summary>Only as many functions as are asked for are tried, the first written first.</summary>
    [Fact]
    public async Task NoMoreFunctionsThanAskedForAreTried()
    {
        var row = Programs.First(row => (string)row[0] == "members.js");
        if (Written((string)row[0], (string)row[1]) is not { } program) return;

        Assert.Equal(((string[])row[2]).Take(1), await WhatIfMissing.TryAsync(program, null, CancellationToken.None, mostFunctions: 1));
    }

    /// <summary>
    /// .NET's message for a Nullable read with no value, in the words of the .NET these rows were written on, 10.0.11: 10.0.16,
    /// on CI, says "Cannot read the Value property of a Nullable object that has no value. Check HasValue before reading Value".
    /// Ruby 3.4 quotes a name 'so' where Ruby before it wrote `so', and macOS's C++ library keeps a string's length 0x17 bytes in, not 0x8.
    /// </summary>
    private static string InTheseWords(string said) =>
        StoppedByTheSystem().Replace(said, "access violation (0xC0000005) reading address 0x$1 (a null pointer)")
            .Replace("0x17 (a null pointer)", "0x8 (a null pointer)").Replace("NoMethodError: undefined method '", "NoMethodError: undefined method `").Replace("Cannot read the Value property of a Nullable object that has no value. Check HasValue before reading Value", "Nullable object must have a value");

    /// <summary>A null pointer as AddressSanitizer says it, on Linux and macOS: SEGV on unknown address 0x000000000008 (a null pointer).</summary>
    [GeneratedRegex(@"SEGV on unknown address 0x0*([0-9a-f]+) \(a null pointer\)")]
    private static partial Regex StoppedByTheSystem();

    /// <summary>The program written to a file, or null when this computer cannot run it.</summary>
    private string? Written(string fileName, string code)
    {
        var program = Path.Combine(_temp.Path, fileName);
        File.WriteAllText(program, code);

        var launch = TargetFactory.FromFile(program);
        if (launch.Ok) return program;

        output.WriteLine($"Not run on this computer: {launch.Problem}");
        return null;
    }
}
