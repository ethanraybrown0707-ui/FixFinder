using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Tests;

/// <summary>
/// Which of a program's functions can give back nothing in place of a value, read from their own returns in each language a
/// copy of the program can be written in, what the copy changes of them, and the words for each way the copy can end.
/// Nothing here is built or run: <see cref="WhatIfMissingLiveTests"/> does that.
/// </summary>
public class GivingNothingTests
{
    /// <summary>The file, its code, and each function found as its name, what it gives back, and the lines it gives that on.</summary>
    public static TheoryData<string, string, string> Functions => new()
    {
        // A value in one place and nothing in another, in each language.
        { "Main.java", "class Main {\n    static String find(String name) {\n        if (name.isEmpty()) {\n            return null;\n        }\n        return name.trim();\n    }\n}\n", "find null 4" },
        { "Main.java", "import java.util.*;\nclass Main {\n    Optional<String> find(String name) {\n        if (name.isEmpty()) return Optional.empty();\n        return Optional.of(name);\n    }\n}\n", "find Optional.empty() 4" },
        { "Program.cs", "static string? Find(string name)\n{\n    if (name == \"\") return null;\n    return \"found \" + name;\n}\n", "Find null 3" },
        { "members.js", "function find(name) {\n  if (!name) return;\n  return `found ${name}`;\n}\n", "find undefined 2" },
        { "members.ts", "function find(name: string): string | null {\n  if (!name) return null;\n  return name;\n}\n", "find null 2" },
        { "main.go", "package main\n\nfunc find(names map[string]*int, name string) *int {\n\tif name == \"\" {\n\t\treturn nil\n\t}\n\treturn names[name]\n}\n", "find nil 5" },
        { "main.rs", "fn find<'a>(names: &'a [String], name: &str) -> Option<&'a String> {\n    for held in names {\n        if held == name { return Some(held); }\n    }\n    None\n}\n", "find None 5" },
        { "main.c", "const char *grade(int mark)\n{\n    if (mark >= 70) return \"A\";\n    return NULL;\n}\n", "grade NULL 4" },

        // C++: a method written after its class, as Class::method, const; one written inside its class; a type with :: and < >.
        { "main.cpp", "struct Node { int id; Node *next; };\nclass List {\npublic:\n    Node *head = nullptr;\n    Node *find(int id) const;\n};\nNode *List::find(int id) const\n{\n    for (Node *at = head; at != nullptr; at = at->next)\n        if (at->id == id) return at;\n    return nullptr;\n}\n", "find nullptr 11" },
        { "main.cpp", "class Shelf {\n    const char *titles[2] = {\"Dune\", \"Emma\"};\npublic:\n    const char *title(int at) {\n        if (at < 0 || at > 1) return NULL;\n        return titles[at];\n    }\n};\n", "title NULL 5" },
        { "main.cpp", "#include <string>\n#include <vector>\nstd::string *find(std::vector<std::string> &names, const std::string &name) {\n    for (auto &held : names)\n        if (held == name) return &held;\n    return nullptr;\n}\n", "find nullptr 6" },

        // C++: a template's T *, with template <...> on the line above or on the header's own - past the < > inside it.
        { "main.cpp", "template <typename T>\nT *find(T *items, int count, const T &wanted) {\n    for (int at = 0; at < count; at++) if (items[at] == wanted) return &items[at];\n    return nullptr;\n}\n", "find nullptr 4" },
        { "main.cpp", "#include <vector>\ntemplate <typename T, typename A = std::allocator<T>> T *first(std::vector<T, A> &items) {\n    if (items.empty()) return nullptr;\n    return &items[0];\n}\n", "first nullptr 3" },

        // C++: a lambda's returns are its own; a function that gives back no pointer; a file with a raw string or a number written
        // with a ' between its digits, read as no code at all.
        { "main.cpp", "#include <vector>\nint *firstEven(std::vector<int> &numbers) {\n    auto even = [](int n) { return n % 2 == 0; };\n    for (auto &n : numbers) if (even(n)) return &n;\n    return nullptr;\n}\n", "" },
        { "main.cpp", "int indexOf(int *items, int count, int wanted) {\n    for (int at = 0; at < count; at++) if (items[at] == wanted) return at;\n    return 0;\n}\n", "" },
        { "main.cpp", "const char *pattern() {\n    static const char *text = R\"(return nullptr; })\";\n    if (text[0] == 0) return nullptr;\n    return text;\n}\n", "" },
        { "main.cpp", "int *largest(int *marks, int count) {\n    if (count > 1'000) return nullptr;\n    return marks;\n}\n", "" },
        { "members.php", "<?php\nfunction find($names, $name) {\n    if (!isset($names[$name])) return null;\n    return $names[$name];\n}\n", "find null 3" },
        { "main.dart", "String? find(Map<String, String> names, String name) {\n  if (name.isEmpty) return null;\n  return names[name];\n}\n", "find null 2" },
        { "main.lua", "local function find(names, name)\n  if name == \"\" then\n    return nil\n  end\n  return names[name]\nend\n", "find nil 3" },
        { "main.rb", "def find(names, name)\n  return nil if name.empty?\n  names.fetch(name)\n  found = names[name]\n  found\nend\n", "find nil 2" },
        { "main.pl", "sub find {\n    my ($names, $name) = @_;\n    return undef if $name eq '';\n    return $names->{$name};\n}\n", "find undef 3" },
        { "main.ps1", "function Find-Name($names, $name) {\n    if ($name -eq '') {\n        return $null\n    }\n    return $names[$name]\n}\n", "Find-Name $null 3" },

        // Nothing given back in more than one place, and a whole value in brackets that is nothing.
        { "members.js", "function find(name) {\n  if (!name) return null;\n  if (name === 'Bob') {\n    return (null);\n  }\n  return name;\n}\n", "find null 2/4" },

        // Only one that gives back both.
        { "members.js", "function onlyNothing(name) {\n  if (!name) return null;\n  return undefined;\n}\n\nfunction onlyValues(name) {\n  return name;\n}\n", "" },

        // A return in a function written inside another is that function's own.
        { "members.js", "function longest(names) {\n  const lengths = names.map((name) => {\n    if (!name) return null;\n    return name.length;\n  });\n  return Math.max(...lengths);\n}\n", "" },

        // Given bit by bit, two at a time, or by a name of its own: none of them is one value a caller is handed.
        { "members.js", "function* each(names) {\n  if (!names) return null;\n  return names.length;\n}\n", "" },
        { "main.go", "package main\n\nfunc find(name string) (*string, error) {\n\tif name == \"\" {\n\t\treturn nil, nil\n\t}\n\treturn &name, nil\n}\n", "" },
        { "main.lua", "local function find(name)\n  if name == \"\" then\n    return nil\n  end\n  return name, #name\nend\n", "" },
        { "main.lua", "local function each(names)\n  if names == nil then return nil end\n  return function()\n    return names[1]\n  end\nend\n", "" },
        { "main.pl", "sub find {\n    my ($name) = @_;\n    return undef if $name eq '';\n    return ($name, length $name);\n}\n", "" },

        // Rust's ? gives back None from the middle of a line; a function piped into reads what a call with its arguments would not give it.
        { "main.rs", "fn first(names: &[String]) -> Option<char> {\n    if names.is_empty() { return None; }\n    let found = names.get(0)?.chars().next();\n    found\n}\n", "" },
        { "main.ps1", "function Find-Name {\n    if ($_ -eq '') {\n        return $null\n    }\n    return $name\n}\n", "" },

        // The word return where it is no return: in text, in a comment, in a variable's name, between Go's backticks.
        { "members.js", "function say(name) {\n  // return null when there is none\n  const said = \"return null\";\n  const text = `return null;`;\n  return said + text + name;\n}\n", "" },
        { "main.pl", "sub counts {\n    my %return = (a => 1);\n    return undef if !%return;\n    return $return{a};\n}\n", "counts undef 3" },
        { "main.go", "package main\n\nconst pattern = `^/[/*]`\n\nfunc find(names map[string]*int) *int {\n\tif names == nil {\n\t\treturn nil\n\t}\n\treturn names[pattern]\n}\n", "find nil 7" },

        // Ruby gives back its last line, unless that line ends a block or is a word that gives nothing a name does.
        { "main.rb", "def find(names)\n  return nil if names.empty?\n  names.each do |name|\n    puts name\n  end\nend\n", "" },
        { "main.rb", "def find(names)\n  return nil if names.empty?\n  super\nend\n", "" },
        { "main.rb", "def first(names)\n  found = names[0]\n  return found unless found.nil?\n  nil\nend\n", "first nil 4" },

        // Perl's last line may be a ; alone, which ends the statement above it.
        { "main.pl", "sub find {\n    my ($name) = @_;\n    return undef if $name eq '';\n    $name =~ s/a/b/\n    ;\n}\n", "" },

        // Elixir has no return: where each clause ends is read - a clause on one line, the branches of an if, the clauses of a
        // case and a cond, and an if written with its keywords. One function's clauses are one function.
        { "shop.exs", "defmodule Shop do\n  def find([], _name), do: nil\n  def find([item | rest], name) do\n    if item.name == name do\n      item.price\n    else\n      find(rest, name)\n    end\n  end\nend\n", "find nil 2" },
        { "shop.exs", "defmodule Shop do\n  def price(stock, name) do\n    case Map.fetch(stock, name) do\n      {:ok, item} -> item.price\n      :error -> nil\n    end\n  end\nend\n", "price nil 5" },
        { "grades.ex", "defmodule Grades do\n  def grade(mark) do\n    cond do\n      mark >= 70 -> \"first\"\n      mark >= 40 -> \"pass\"\n      true -> nil\n    end\n  end\n\n  defp label(mark), do: if(mark > 0, do: \"ok\", else: nil)\nend\n", "grade nil 6, label nil 10" },
        { "grades.ex", "defmodule Grades do\n  def grade(mark) do\n    unless mark < 40 do\n      \"pass\"\n    else\n      nil\n    end\n  end\nend\n", "grade nil 6" },

        // Elixir: a head with no body above the clauses is one of them; the commas in a binary's pattern part no parameters.
        { "text.ex", "defmodule Text do\n  def next(text)\n\n  def next(<<first, rest::binary>>), do: {first, rest}\n  def next(<<>>), do: nil\nend\n", "next nil 5" },

        // Elixir: one that never gives nil written; an if with no else, whose nil is not written; a default, a callback and a
        // clause written over two lines, which are not renamed; a def outside any module.
        { "shop.exs", "defmodule Shop do\n  def add(a, b), do: a + b\n\n  def total(items) do\n    Enum.sum(items)\n  end\nend\n", "" },
        { "shop.exs", "defmodule Shop do\n  def bonus(mark) do\n    if mark > 70 do\n      10\n    end\n  end\nend\n", "" },
        { "shop.exs", "defmodule Shop do\n  def find(items, name \\\\ \"\") do\n    if name == \"\", do: nil, else: hd(items)\n  end\nend\n", "" },
        { "shop.ex", "defmodule Shop do\n  use GenServer\n\n  @impl true\n  def handle_call(:get, _from, state) do\n    if state == [] do\n      nil\n    else\n      {:reply, state, state}\n    end\n  end\nend\n", "" },
        { "shop.exs", "defmodule Shop do\n  def find(items,\n           name) do\n    if name == \"\", do: nil, else: hd(items)\n  end\nend\n", "" },

        // Erlang: undefined where a clause, a case's branch, an if's, a receive's or a try's ends; false, none or error only beside a tuple.
        { "team.erl", "find([], _Name) -> undefined;\nfind([{Name, Age} | _], Name) -> {Name, Age};\nfind([_ | Rest], Name) -> find(Rest, Name).\n", "find undefined 1" },
        { "team.erl", "price(Prices, Item) ->\n    case maps:find(Item, Prices) of\n        {ok, Price} -> Price;\n        error -> undefined\n    end.\n", "price undefined 4" },
        { "team.erl", "seat(Taken, Seat) ->\n    case lists:member(Seat, Taken) of\n        true -> false;\n        false -> {ok, Seat}\n    end.\n", "seat false 3" },
        { "team.erl", "wait() ->\n    receive\n        {mark, Mark} -> Mark\n    after 100 ->\n        undefined\n    end.\n\nread(Text) ->\n    try list_to_integer(Text)\n    catch\n        error:badarg -> undefined\n    after\n        undefined\n    end.\n", "wait undefined 5, read undefined 11" },
        { "team.erl", "size(Item) when Item =:= pen; Item =:= cap ->\n    if\n        Item =:= pen -> 1;\n        true -> undefined\n    end;\nsize(_Item) -> undefined.\n", "size undefined 4/6" },

        // Erlang: false beside true is an answer, and error beside ok says how it went; a value bound as it is given; a name asked for
        // with ?FUNCTION_NAME; one written twice, of which an -ifdef leaves one; a maybe. A -doc over lines is no code.
        { "team.erl", "member(Name) ->\n    case Name of\n        \"Ada\" -> true;\n        _ -> false\n    end.\n\nsave(Name) ->\n    case Name of\n        \"\" -> error;\n        _ -> ok\n    end.\n", "" },
        { "team.erl", "find([]) -> undefined;\nfind([First | _]) -> Found = First.\n", "" },
        { "team.erl", "find([]) -> undefined;\nfind([First | _]) -> io:format(\"~p~n\", [?FUNCTION_NAME]), First.\n", "" },
        { "team.erl", "-ifdef(TEST).\nfind([]) -> undefined;\nfind([First | _]) -> First.\n-else.\nfind(_) -> undefined.\n-endif.\n", "" },
        { "team.erl", "-doc \"\"\"\nGives back undefined; see `find/1`.\n\"\"\".\nfind([]) -> undefined;\nfind([First | _]) -> First.\n", "find undefined 4" },

        // F#: None where a match's case, an if's branch, a function's case or a try's with ends; a let of a module inside another.
        { "team.fsx", "let find name members =\n    match members with\n    | found :: _ -> Some found\n    | [] -> None\n", "find None 4" },
        { "team.fsx", "let priceOf item =\n    if item = \"pen\" then Some 3\n    elif item = \"cap\" then\n        printfn \"a cap\"\n        None\n    else None\n", "priceOf None 5/6" },
        { "team.fsx", "module Marks =\n    module Read =\n        let private mark = function\n            | \"\" -> None\n            | text -> Some text\n\n    let number (text: string) : int option =\n        try\n            Some (int text)\n        with _ -> None\n", "mark None 4, number None 10" },
        { "team.fsx", "let rec first numbers = match numbers with [] -> None | number :: _ when number > 0 -> Some number | _ :: rest -> second rest\nand second numbers =\n    match numbers with\n    | [] -> (None)\n    | _ :: rest -> first rest\n", "first None 1, second None 4" },

        // F#: an if with no else; one put through a |>; inline, a name that says its types, an active pattern, a function given back,
        // a value; a let inside another, or a type; one with text between three quotes in it, or an #if.
        { "team.fsx", "let show name = if name = \"\" then printfn \"no name\"\n\nlet find members =\n    match members with\n    | found :: _ -> Some found\n    | [] -> None\n    |> Option.map String.length\n", "" },
        { "team.fsx", "let inline find name = if name = \"\" then None else Some name\nlet held<'T> (item: 'T) = if isNull (box item) then None else Some item\nlet (|Even|_|) number = if number % 2 = 0 then Some number else None\nlet finder (name: string) : string -> string option = if name = \"\" then (fun _ -> None) else Some\nlet first = if 1 > 2 then None else Some 1\n", "" },
        { "team.fsx", "let total marks =\n    let first items = if List.isEmpty items then None else Some items.Head\n    (first marks).Value\n\ntype Team() =\n    let find name = if name = \"\" then None else Some name\n    member _.Find = find\n", "" },
        { "team.fsx", "let page name =\n    if name = \"\" then None\n    else Some \"\"\"\n<p>\n\"\"\"\n\nlet mark name =\n    if name = \"\" then None\n#if DEBUG\n    else Some 1\n#else\n    else Some 2\n#endif\n", "" },

        // OCaml: None where a match's case, an if's branch, a function's case or a try's with ends, past a let ... in and a ;.
        { "team.ml", "let find name members =\n  let named = List.filter (fun each -> each = name) members in\n  print_endline \"looked\";\n  match named with\n  | found :: _ -> Some found\n  | [] -> None\n", "find None 6" },
        { "team.ml", "let rec first = function\n  | [] -> None\n  | number :: _ when number > 0 -> Some number\n  | _ :: rest -> second rest\nand second numbers = if numbers = [] then (None) else first numbers\n", "first None 2, second None 5" },
        { "team.ml", "let number text =\n  try Some (int_of_string text) with\n  | Failure _ -> None\n\nlet nested grid at =\n  match grid with\n  | [] -> None\n  | row :: _ -> begin\n      match row with\n      | [] -> None\n      | first :: _ -> if at > 0 then None else Some first\n    end\n", "number None 3, nested None 7/10/11" },
        { "team.ml", "(* None (* here *) let find x = None *)\nlet say name =\n  print_endline \"no name (* \\\n    let find x = None\";\n  if name = \"\" then None else Some name\n", "say None 5" },

        // OCaml: a parameter with a label; an operator; a type given its own names; one given back by let*; a let inside another or a
        // module; an if with no else; and a file with text between {| and |}.
        { "team.ml", "let find ~name = if name = \"\" then None else Some name\nlet mark ?at name = if name = \"\" then None else at\nlet ( >> ) left right = if left then None else right\nlet all name = let* found = name in if found then None else Some 1\nlet show name = if name = \"\" then print_endline \"no name\"\n", "" },
        { "team.ml", "let total marks =\n  let first items = match items with [] -> None | mark :: _ -> Some mark in\n  Option.get (first marks)\n\nmodule Marks = struct\n  let first items = match items with [] -> None | mark :: _ -> Some mark\nend\n", "" },
        { "team.ml", "let page name = if name = \"\" then None else Some {|<p>|}\n", "" },
    };

    [Theory]
    [MemberData(nameof(Functions))]
    public void AFunctionWhoseOwnReturnsGiveBackAValueAndNothingIsFound(string fileName, string code, string found)
    {
        var (language, read) = Read(fileName, code);

        Assert.Equal(found, string.Join(", ", language.FunctionsOf(read).Select(function => $"{function.Function.Name} {function.Missing} {string.Join("/", function.Lines)}")));
    }

    /// <summary>The copy has a line for each of the program's, and a line with no value given back is as it was but for where Axiom's own function is put.</summary>
    [Theory]
    [MemberData(nameof(Functions))]
    public void TheCopyMovesNoLine(string fileName, string code, string found)
    {
        var (language, read) = Read(fileName, code);
        var functions = language.FunctionsOf(read);
        if (functions.Count == 0) return;

        var copy = language.Copy(read, functions);

        // A copy that renames a function does it where its name is written: with the program's name put back, the line is as it was.
        Assert.Equal(read.Written.Count, copy.Count);
        foreach (var line in functions.SelectMany(function => function.Lines))
            Assert.Contains(read.Written[line - 1].Trim(), language.AsWritten(copy[line - 1], read));
        Assert.NotEqual("", found);
    }

    /// <summary>
    /// Elixir's copy: each clause renamed where its name is; the function of the old name put on the line the last clause ends
    /// on, before a comment it ends with; Axiom's module before the first line of code.
    /// </summary>
    [Theory]
    [InlineData(2, "  def axiom_inner_2([], _name), do: nil")]
    [InlineData(3, "  def axiom_inner_2([item | rest], name) do # the rest")]
    [InlineData(9, "  end; def find(axiom_1, axiom_2) do axiom_at = AxiomWhatIf.called_from(__MODULE__, :find, 2, __ENV__.file); AxiomWhatIf.gave(2, axiom_inner_2(axiom_1, axiom_2), axiom_at) end # found")]
    [InlineData(10, "end")]
    public void ElixirsClausesAreRenamedAndTheFunctionOfTheirNameIsPutAfterThem(int line, string expected)
    {
        var (language, read) = Read("shop.exs",
            "defmodule Shop do\n  def find([], _name), do: nil\n  def find([item | rest], name) do # the rest\n    if item.name == name do\n      item.price\n    else\n      find(rest, name)\n    end\n  end # found\nend\n");

        var copy = language.Copy(read, language.FunctionsOf(read));

        Assert.Equal(expected, copy[line - 1]);
        Assert.StartsWith("defmodule AxiomWhatIf do def called_from(module, name, arity, file) do ", copy[0], StringComparison.Ordinal);
        Assert.EndsWith(" end end end; defmodule Shop do", copy[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// Erlang's copy: each clause renamed where its name is, and the function of the old name after the . that ends the last, before a
    /// comment there; the word for nothing is the function's own. Axiom's functions go after the module's last line of code.
    /// </summary>
    [Theory]
    [InlineData(2, "axiom_inner_2([], _) -> undefined; % none")]
    [InlineData(3, "axiom_inner_2([First | Rest], Name) -> case First of Name -> First; _ -> find(Rest, Name) end. find(Axiom_1, Axiom_2) -> Axiom_at = axiom_called_from(find, 2, ?FILE), axiom_gave(2, undefined, axiom_inner_2(Axiom_1, Axiom_2), Axiom_at). % found")]
    [InlineData(5, "axiom_inner_5() -> case get(seat) of taken -> none; Seat -> {seat, Seat} end. seat() -> Axiom_at = axiom_called_from(seat, 0, ?FILE), axiom_gave(5, none, axiom_inner_5(), Axiom_at).")]
    public void ErlangsClausesAreRenamedAndTheFunctionOfTheirNameIsPutAfterThem(int line, string expected)
    {
        var (language, read) = Read("team.erl",
            "-module(team).\nfind([], _) -> undefined; % none\nfind([First | Rest], Name) -> case First of Name -> First; _ -> find(Rest, Name) end. % found\n\nseat() -> case get(seat) of taken -> none; Seat -> {seat, Seat} end.\nmain() -> ok.\n");

        var copy = language.Copy(read, language.FunctionsOf(read));

        Assert.Equal(expected, copy[line - 1]);
        Assert.StartsWith("main() -> ok. axiom_called_from(Name, Arity, File) -> ", copy[5], StringComparison.Ordinal);
    }

    /// <summary>
    /// F#'s copy: the let renamed, and one of the old name on a line of its own after it, a # line directive giving the lines below
    /// it the numbers they have in the script. Axiom's functions go before the first line of code - after the module line of a
    /// file that has one, whatever is written before that.
    /// </summary>
    [Fact]
    public void FSharpsLetIsRenamedAndOneOfItsNameIsPutOnALineAfterIt()
    {
        var (language, read) = Read("team.fsx",
            "#nowarn \"25\"\nmodule Team\n\nlet rec private find name = function\n    | [] -> None // none\n    | first :: rest -> if first = name then Some first else find name rest // found\n\nmodule Marks =\n    let mark name = if name = \"\" then None else Some 1\n");

        var copy = language.Copy(read, language.FunctionsOf(read));

        Assert.Equal("#nowarn \"25\"", copy[0]);
        Assert.Equal("module Team", copy[1]);
        Assert.StartsWith("let axiomGaveAlready = ", copy[3], StringComparison.Ordinal);
        Assert.EndsWith("\n# 4\nlet rec private axiom_inner_4 name = function", copy[3], StringComparison.Ordinal);
        Assert.Equal(
            "    | first :: rest -> if first = name then Some first else find name rest\n" +
            "and private find axiom_1 axiom_2 = (let axiom_at = axiomCalledFrom 4 \"find\" __SOURCE_FILE__ in axiomGave 4 (axiom_inner_4 axiom_1 axiom_2) axiom_at)\n# 6\n // found", copy[5]);
        Assert.Equal(
            "    let axiom_inner_9 name = if name = \"\" then None else Some 1\n" +
            "    let mark axiom_1 = (let axiom_at = axiomCalledFrom 9 \"mark\" __SOURCE_FILE__ in axiomGave 9 (axiom_inner_9 axiom_1) axiom_at)\n# 9\n", copy[8]);
    }

    /// <summary>
    /// OCaml's copy: the let renamed, and one of the old name after its last word - joined to a let rec by and, so its calls of itself
    /// are passed through too. Axiom's functions go before the first line of code, past a comment on it.
    /// </summary>
    [Theory]
    [InlineData(2, "let rec axiom_inner_2 = function")]
    [InlineData(4, "  | first :: rest -> if first > 0 then Some first else find rest and find axiom_1 = let axiom_at = axiom_called_from __POS__ in axiom_gave 2 (axiom_inner_2 axiom_1) axiom_at (* found *)")]
    [InlineData(5, "let axiom_inner_5 name _ = if name = \"\" then None else Some 1;; let mark axiom_1 axiom_2 = let axiom_at = axiom_called_from __POS__ in axiom_gave 5 (axiom_inner_5 axiom_1 axiom_2) axiom_at;;")]
    public void OCamlsLetIsRenamedAndOneOfItsNameIsPutAfterIt(int line, string expected)
    {
        var (language, read) = Read("team.ml",
            "(* A team. *) open List\nlet rec find = function\n  | [] -> None\n  | first :: rest -> if first > 0 then Some first else find rest (* found *)\nlet mark name _ = if name = \"\" then None else Some 1\n");

        var copy = language.Copy(read, language.FunctionsOf(read));

        Assert.Equal(expected, copy[line - 1]);
        Assert.StartsWith("(* A team. *) let axiom_gave_already : int list ref = ref [];; let axiom_called_from ", copy[0], StringComparison.Ordinal);
        Assert.EndsWith(" else value;; open List", copy[0], StringComparison.Ordinal);
    }

    /// <summary>What a run of Elixir's copy printed names the program's function, never the name its clauses had in the copy.</summary>
    [Fact]
    public void AnErrorInARenamedElixirClauseNamesTheProgramsFunction()
    {
        var (language, read) = Read("shop.exs", "defmodule Shop do\n  def price(stock, name) do\n    case Map.fetch(stock, name) do\n      {:ok, item} -> item.price\n      :error -> nil\n    end\n  end\nend\n");

        Assert.Equal("FunctionClauseError: no function clause matching in Shop.price/2", language.AsWritten("FunctionClauseError: no function clause matching in Shop.axiom_inner_2/2", read));
    }

    /// <summary>The value's own text is kept as written, on the line it was on, with Axiom's function around it.</summary>
    [Theory]
    [InlineData("members.js", "function find(name) {\n  if (!name) return null;\n  return name + \"; } return 1\"; // the name\n}\n", 3, "  return fixFinderGave(1, \"find\", null, (name + \"; } return 1\")); // the name")]
    [InlineData("members.js", "function find(name) {\n  if (!name) return null;\n  return name\n    ? name.trim()\n    : \"nobody\";\n}\n", 5, "    : \"nobody\"));")]
    [InlineData("members.js", "function find(name) {\n  if (!name) return null;\n  return `found ${[name].map((held) => `<${held}>`)}; ${{ a: name }.a}`;\n}\n", 3, "  return fixFinderGave(1, \"find\", null, (`found ${[name].map((held) => `<${held}>`)}; ${{ a: name }.a}`));")]
    [InlineData("members.js", "function find(name) {\n  if (!name) return null;\n  return `found\n  return ${name}`\n}\n", 4, "  return ${name}`))")]
    [InlineData("members.js", "function find(names) {\n  if (!names) return null\n  return names\n    .filter((name) => name)\n    .join()\n}\n", 5, "    .join()))")]
    [InlineData("main.go", "package main\n\nfunc find(name *string) *string {\n\tif name == nil {\n\t\treturn nil\n\t}\n\treturn text(`it's // ${name}`, name)\n}\n", 7, "\treturn fixFinderGave[*string](3, nil, text(`it's // ${name}`, name))")]
    [InlineData("main.rb", "def find(name)\n  return nil if name.empty?\n  return name.strip if name.size > 1\n  name\nend\n", 3, "  return fixfinder_gave(1, \"find\", (name.strip)) if name.size > 1")]
    [InlineData("main.lua", "local function find(name)\n  if name == \"\" then return nil end\n  if #name > 1 then return name:upper() end\n  return name\nend\n", 3, "  if #name > 1 then return fixFinderGave(1, name:upper()) end")]
    [InlineData("main.rs", "fn find<'a>(names: &'a [String]) -> Option<&'a String> {\n    for name in names {\n        return Some(name);\n    }\n    None\n}\n", 1, "#[track_caller] fn find<'a>(names: &'a [String]) -> Option<&'a String> {")]
    public void TheValueIsPassedThroughAsWritten(string fileName, string code, int line, string expected)
    {
        var (language, read) = Read(fileName, code);

        Assert.Equal(expected, language.Copy(read, language.FunctionsOf(read))[line - 1]);
    }

    [Theory]
    [InlineData("main.java", true)]
    [InlineData("Main.scala", true)]
    [InlineData("main.kt", false)]
    [InlineData("main.mts", true)]
    [InlineData("main.ps1", true)]
    [InlineData("main.py", false)]
    [InlineData("main.cpp", true)]
    [InlineData("shop.cc", true)]
    [InlineData("main.f90", false)]
    [InlineData("main.ex", true)]
    [InlineData("main.exs", true)]
    [InlineData("main.erl", true)]
    [InlineData("main.fsx", true)]
    [InlineData("main.ml", true)]
    public void OnlyALanguageACopyIsWrittenInIsAsked(string program, bool asked) => Assert.Equal(asked, WhatIfMissing.CanAsk(program));

    private const string Gives = "`find` gives back null on line 2, `if (!name) return null;`.";

    private const string InCopy = Gives + " In a copy of the program in which its call on line 5, which gave back `\"Ada\"`, gave back null instead, the program";

    /// <summary>How the run ended, its exit code, its error, the line it was on and in which file, and what is said of it.</summary>
    public static TheoryData<RunOutcome, int?, string?, string?, string?, int?, string> Endings => new()
    {
        { RunOutcome.ExitedClean, 0, null, null, null, null, InCopy + " still ended without an error." },
        { RunOutcome.Crashed, 1, "node", "TypeError", "Cannot read properties of null (reading 'length').", 6, InCopy + " stopped on line 6 with TypeError: Cannot read properties of null (reading 'length') - as it is, it runs to its end." },
        { RunOutcome.Crashed, 2, "go", "runtime error", "runtime error: invalid memory address or nil pointer dereference", 6, InCopy + " stopped on line 6 with runtime error: invalid memory address or nil pointer dereference - as it is, it runs to its end." },
        { RunOutcome.ExitedClean, 0, "powershell", "RuntimeException", "You cannot call a method on a null-valued expression.", 6, InCopy + " printed an error on line 6 and carried on to its end: RuntimeException: You cannot call a method on a null-valued expression - as it is, it prints none." },
        { RunOutcome.ExitedNonZero, 3, null, null, null, null, InCopy + " ended with exit code 3 and printed no error Axiom could read - as it is, it ends with 0." },
        { RunOutcome.TimedOut, null, null, null, null, null, Gives + " A copy of the program in which the first of its calls to give back something else gave back null instead did not end within 10 seconds, so what it would do was not seen." },
    };

    [Theory]
    [MemberData(nameof(Endings))]
    public void EachWayTheCopyCanEndIsSaid(RunOutcome outcome, int? exitCode, string? language, string? type, string? message, int? stoppedOn, string said)
    {
        var (function, read) = Finder();

        Assert.Equal(said, WhatIfMissing.Said(function, read, "members.js", Ended(outcome, exitCode, language, type, message, stoppedOn, "members.js"), new FirstGiven(5, "\"Ada\""), TimeSpan.FromSeconds(10)));
    }

    /// <summary>The line a call was made from is only said when it is known, and what it gave only as far as it says the same every run.</summary>
    [Theory]
    [InlineData(GivingNothing.NotKnown, "4", "the first of its calls to give back a value, which gave back `4`,")]
    [InlineData(GivingNothing.CalledFromOutside, "4", "its first call to give back a value, made from outside this file, which gave back `4`,")]
    [InlineData(5, "Main$Book@1b28cdfa", "its call on line 5, which gave back an object of `Book`,")]
    [InlineData(5, "0x3c017ff910", "its call on line 5, which gave back an address,")]
    [InlineData(5, "[1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20]", "its call on line 5, which gave back `[1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, `,")]
    public void TheCallAndWhatItGaveAreSaidAsFarAsTheyAreKnown(int line, string value, string said)
    {
        var (function, read) = Finder();

        Assert.Equal($"{Gives} In a copy of the program in which {said} gave back null instead, the program still ended without an error.",
            WhatIfMissing.Said(function, read, "members.js", Ended(RunOutcome.ExitedClean, 0, null, null, null, null, null), new FirstGiven(line, value), TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void AnErrorInAnotherFileOfTheProgramNamesTheFile()
    {
        var (function, read) = Finder();

        Assert.Equal($"{InCopy} stopped on line 9 of team.js with TypeError: it failed - as it is, it runs to its end.",
            WhatIfMissing.Said(function, read, "members.js", Ended(RunOutcome.Crashed, 1, "node", "TypeError", "it failed", 9, "C:/work/team.js"), new FirstGiven(5, "\"Ada\""), TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void AFunctionThatGaveNothingElseIsSaidNotToHaveBeenTried()
    {
        var (function, read) = Finder();

        Assert.Equal($"{Gives} None of its calls gave back anything else when the program ran, so null in place of a value was not tried.",
            WhatIfMissing.Said(function, read, "members.js", null, null, TimeSpan.FromSeconds(10)));
    }

    private static (GivesNothing Function, CodeLines Code) Finder()
    {
        var (language, code) = Read("members.js", "function find(name) {\n  if (!name) return null;\n  return name;\n}\nconsole.log(find(\"Ada\"));\n");
        return (Assert.Single(language.FunctionsOf(code)), code);
    }

    private static (GivingNothing Language, CodeLines Code) Read(string fileName, string code)
    {
        var language = GivingNothing.For(fileName)!;
        return (language, language.Read(code.TrimEnd('\n').Split('\n')));
    }

    private static TargetRunResult Ended(RunOutcome outcome, int? exitCode, string? language, string? type, string? message, int? stoppedOn, string? file) => new()
    {
        Outcome = outcome,
        ExitCode = exitCode,
        Lines = [],
        Duration = TimeSpan.FromSeconds(1),
        Explanation = "",
        Error = language is null ? null : new ParsedError
        {
            LanguageId = language,
            Confidence = 100,
            RawText = "",
            FirstLineSequence = 0,
            ExceptionType = type,
            Message = message,
            Frames = [new ErrorFrame { Order = 0, File = file, Line = stoppedOn, Origin = FrameOrigin.FirstParty, RawLine = "" }],
        },
    };
}
