using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>
/// TypeScript read into Axiom's own form as the JavaScript Node.js runs, with the types it writes beside it: what each type
/// says of a name, what the analyses make of it, and a failing input run as Node.js runs the file.
/// </summary>
public class TypeScriptAnalysisTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static string? NodeThatRunsTypeScript =>
        TargetFactory.FindOnPath("node") is { } node && TypeScriptCheck.NodeRunsTypeScript(node) ? node : null;

    /// <summary>Writes the files and reads them all; null when no Node.js here takes types out.</summary>
    private async Task<IrProgram?> ReadAsync(params (string Name, string Code)[] files)
    {
        if (NodeThatRunsTypeScript is null) return null;

        foreach (var (name, code) in files) await File.WriteAllTextAsync(Path.Combine(_temp.Path, name), code.ReplaceLineEndings("\n") + "\n");
        return await JavaScriptFrontend.ReadAsync([.. files.Select(file => Path.Combine(_temp.Path, file.Name))]);
    }

    private static IEnumerable<string> Said(IrProgram program) =>
        AbstractChecks.Run(program, new SourceText()).Select(finding => $"{finding.CheckId}@{finding.Span.Line}").Order();

    [Theory]
    [InlineData("names: string[]", "array[string]")]
    [InlineData("names: readonly string[]", "array[string]")]
    [InlineData("names: Array<string>", "array[string]")]
    [InlineData("names: ReadonlyArray<User>", "array[User]")]
    [InlineData("names: [string, number]", "array")]
    [InlineData("grid: string[][]", "array[array[string]]")]
    [InlineData("names: Set<string>", "Set[string]")]
    [InlineData("ages: Map<string, User[]>", "Map[string, array[User]]")]
    [InlineData("name: string", "string")]
    [InlineData("kind: 'round' | \"square\"", "string")]
    [InlineData("user: User", "User")]
    [InlineData("user: models.User", "User")]
    [InlineData("user?: User", "User | undefined")]
    [InlineData("user: User | null", "User | null")]
    [InlineData("user: null | User", "User | null")]
    [InlineData("user: User | undefined", "User | undefined")]
    [InlineData("user?: User | null", "User?")]
    [InlineData("user: User | undefined = undefined", "User")]
    [InlineData("user: User | null = null", "User | null")]
    [InlineData("user: (User | null)", "User | null")]
    [InlineData("users: (User | null)[]", "array[User | null]")]
    [InlineData("user: User & Named | null", "any | null")]
    [InlineData("count?: number", "any | undefined")]
    [InlineData("value: string | number | null", "any | null")]
    [InlineData("options: { name: string; tags: string[] }", "object")]
    [InlineData("options?: { name: string }", "object | undefined")]
    [InlineData("then: (user: User | null) => void", "Function")]
    [InlineData("then?: (names: Map<string, () => void>) => string", "Function | undefined")]
    [InlineData("label: '😀 é' | null", "string | null")]

    // Nothing is said of a type that is anything, one not followed, or a name TypeScript has only as somebody's own.
    [InlineData("value: any", "?")]
    [InlineData("value: number", "?")]
    [InlineData("value: string | number", "?")]
    [InlineData("value: User['name']", "?")]
    [InlineData("value: keyof User", "?")]
    [InlineData("value: T extends string ? User : null", "?")]
    [InlineData("pile: Stack<string>", "?")]
    [InlineData("value", "?")]
    public async Task ATypeIsReadWhereItIsWritten(string parameter, string expected)
    {
        if (await ReadAsync(("types.ts", $"function takes<T>(first: number, {parameter} /* said */): string {{\n  return \"\";\n}}")) is not { } program) return;

        Assert.Empty(program.Problems);
        var takes = Assert.Single(program.AllFunctions, function => function.Name == "takes");
        Assert.Equal(2, takes.Parameters.Count);
        Assert.Equal(expected, takes.Parameters[1].Type.ToString());
    }

    [Fact]
    public async Task AVariablesTypeAndAFieldsAreRead()
    {
        if (await ReadAsync(("shop.ts", """
            class Shop {
              private readonly items: Set<string> = new Set();
              owner?: User;
              static count: number = 0;
            }
            let latest: User | null = null;
            const names: string[] = [], other = 3;
            """)) is not { } program) return;

        Assert.Empty(program.Problems);
        Assert.Equal(["items: Set[string]", "owner: User | undefined", "count: ?"], Assert.Single(program.Classes).Fields.Select(field => $"{field.Name}: {field.Type}"));
        Assert.Equal(["latest: User", "names: array[string]", "other: ?"],
            program.AllFunctions.Single(function => function.Name == IrFunction.ModuleBody).Body.OfType<Declare>()
                .Where(declared => declared.Variable != "Shop").Select(declared => $"{declared.Variable}: {declared.Type}"));
    }

    /// <summary>A program with a mistake beside the same one without it: what is said of each, and nothing else.</summary>
    public static TheoryData<string, string, string[]> RightAndWrong => new()
    {
        { "a list searched in a loop", """
            function count(words: string[], known: string[]): number {
              let found = 0;
              for (const word of words) {
                if (known.includes(word)) found += 1;
              }
              return found;
            }
            console.log(count(["a"], ["a"]));
            """, ["analysis-repeated-search@4"] },
        { "a Set asked in a loop", """
            function count(words: string[], known: Set<string>): number {
              let found = 0;
              for (const word of words) {
                if (known.has(word)) found += 1;
              }
              return found;
            }
            console.log(count(["a"], new Set(["a"])));
            """, [] },
        { "a value that may be left out, used", """
            interface User { name: string }
            function greet(user?: User): string {
              return "hello " + user.name;
            }
            console.log(greet({ name: "sam" }));
            """, ["analysis-null-used@3"] },
        { "a value that may be left out, tested first", """
            interface User { name: string }
            function greet(user?: User): string {
              if (user === undefined) return "hello";
              return "hello " + user.name;
            }
            console.log(greet({ name: "sam" }), greet());
            """, [] },
        { "a value that may be left out, used only where it is there", """
            interface User { name: string }
            function greet(user?: User, last: User | null = null): string {
              return "hello " + (user?.name ?? "") + (last ? last.name : "");
            }
            console.log(greet({ name: "sam" }), greet());
            """, [] },
        { "a value with a default is never undefined", """
            interface User { name: string }
            function greet(user: User | undefined = { name: "sam" }): string {
              return "hello " + user.name;
            }
            console.log(greet());
            """, [] },

        // The type says it is never null; what is run may still give one, so testing it is not said to be needless.
        { "a test the type calls needless", """
            interface User { name: string }
            function greet(user: User, names: string[]): string {
              if (user === null || !names) return "nobody";
              return "hello " + user.name + names.length;
            }
            console.log(greet({ name: "sam" }, []));
            """, [] },
        { "a value its writer says is there", """
            interface User { name: string }
            function greet(user?: User): string {
              return "hello " + user!.name;
            }
            const part = (user: User | null): string => (user as User).name;
            const said = (user: User | null, last?: User): string => `hello ${user!.name} and ${ (last as User).name }`;
            console.log(greet({ name: "sam" }), part({ name: "sam" }), said({ name: "sam" }, { name: "ann" }));
            """, [] },
        { "a function beside one whose writer says the value is there", """
            interface User { name: string }
            function greet(user?: User): string {
              return "hello " + user!.name;
            }
            function part(user?: User): string {
              return `hello ${user.name}!`;
            }
            console.log(greet({ name: "sam" }), part({ name: "sam" }));
            """, ["analysis-null-used@6"] },
        { "the kinds of a union told apart, and options left out", """
            interface Options { size: number; names?: string[] }
            type Shape = { kind: "round"; radius: number } | { kind: "square"; side: number };
            function area(shape: Shape): number {
              if (shape.kind === "round") return Math.PI * shape.radius ** 2;
              return shape.side ** 2;
            }
            function names(options?: Options): string[] {
              const { size = 3, names = [] } = options ?? {};
              return names.slice(0, size);
            }
            function first(options?: Options): string {
              if (!options) throw new Error("no options");
              return options.names![0];
            }
            class Store<T extends { id: number }> {
              private byId = new Map<number, T>();
              #last?: T;
              add(item: T): this { this.byId.set(item.id, item); this.#last = item; return this; }
              get last(): T | undefined { return this.#last; }
              has(item?: T): boolean { return item !== undefined && this.byId.has(item.id); }
            }
            const parse = <T,>(text: string): T => JSON.parse(text) as T;
            const total = (marks: readonly number[] = []): number => marks.reduce((sum, mark) => sum + mark, 0);
            console.log(area({ kind: "round", radius: 1 }), names(), first({ size: 1, names: ["a"] }), total([1, 2]), parse<Options>("{}"), new Store());
            """, [] },
    };

    /// <summary>
    /// Programs that logic checks read line by line until TypeScript's values were followed through the code, each beside the
    /// same one put right, and ones like it that hold no mistake.
    /// </summary>
    public static TheoryData<string, string, string[]> ReadLineByLineBefore => new()
    {
        { "a search a class writes for itself", "import { DisjointSet } from \"./sets.ts\";\nfunction joined(edges: [number, number][]): number {\n  const sets = new DisjointSet(5);\n  let count = 0;\n  for (const [first, second] of edges) {\n    if (sets.find(first) !== sets.find(second)) count += 1;\n  }\n  return count;\n}\nconsole.log(joined([[1, 2]]));\n", [] },
        { "a comparison that adds nothing to the one before it", "function grade(score: number): string {\n  if (score >= 50 && score > 40) {\n    return \"pass\";\n  }\n  return \"fail\";\n}\n\nconsole.log(grade(60));\n", ["analysis-always-true@2"] },
        { "a count kept beside a list, with the mistake", "class Stack {\n  private items: number[] = [];\n  private size: number = 0;\n\n  push(item: number): void {\n    this.items.push(item);\n    this.size += 1;\n  }\n\n  pop(): number | undefined {\n    return this.items.pop();\n  }\n\n  count(): number {\n    return this.size;\n  }\n}\n\nconst stack = new Stack();\nfor (const item of [1, 2, 3]) {\n  stack.push(item);\n}\nstack.pop();\nconsole.log(stack.count());\n", ["analysis-count-out-of-step@11"] },
        { "a count kept beside a list", "class Stack {\n  private items: number[] = [];\n  private size: number = 0;\n\n  push(item: number): void {\n    this.items.push(item);\n    this.size += 1;\n  }\n\n  pop(): number | undefined {\n    this.size -= 1;\n    return this.items.pop();\n  }\n\n  count(): number {\n    return this.size;\n  }\n}\n\nconst stack = new Stack();\nfor (const item of [1, 2, 3]) {\n  stack.push(item);\n}\nstack.pop();\nconsole.log(stack.count());\n", [] },
        { "a count kept beside a list", "class History {\n  private items: number[] = [];\n  private pushes: number = 0;\n\n  push(item: number): void {\n    this.items.push(item);\n    this.pushes += 1;\n  }\n\n  pop(): number | undefined {\n    return this.items.pop();\n  }\n}\n\nclass Stack {\n  private items: number[] = [];\n  private size: number = 0;\n\n  push(item: number): void {\n    this.items.push(item);\n    this.size += 1;\n  }\n\n  pop(): number | undefined {\n    const top = this.items.pop();\n    this.size = this.items.length;\n    return top;\n  }\n\n  drop(): void {\n    this.pop();\n  }\n}\n\nconst history = new History();\nhistory.push(1);\nhistory.pop();\nconst stack = new Stack();\nstack.push(1);\nstack.drop();\nconsole.log(\"done\");\n", [] },
        { "a flag set before a loop, with the mistake", "function report(marks: number[], wanted: number): string {\n  let found = false;\n  for (const mark of marks) {\n    if (mark === wanted) {\n      console.log(\"found it\");\n    }\n  }\n  if (found) {\n    return \"present\";\n  }\n  return \"missing\";\n}\n\nconsole.log(report([1, 2, 3], 2));\n", ["analysis-flag-never-set@8"] },
        { "a flag set before a loop", "function report(marks: number[], wanted: number): string {\n  let found = false;\n  for (const mark of marks) {\n    if (mark === wanted) {\n      found = true;\n    }\n  }\n  if (found) {\n    return \"present\";\n  }\n  return \"missing\";\n}\n\nconsole.log(report([1, 2, 3], 2));\n", [] },
        { "a flag set before a loop", "function hasNegative(marks: number[]): string {\n  let negative = false;\n  for (const mark of marks) {\n    if (mark < 0) {\n      negative = true;\n    }\n  }\n  if (negative) {\n    return \"a negative mark\";\n  }\n  return \"all at least 0\";\n}\n\nfunction show(marks: number[]): number {\n  let debug = false;\n  if (debug) {\n    console.log(marks);\n  }\n  return marks.length;\n}\n\nconsole.log(hasNegative([1, -2]), show([1]));\n", [] },
        { "two comparisons of one number, with the mistake", "function grade(mark: number, answer: number, score: number): string {\n  if (mark > 100 && mark < 0) {\n    return \"impossible\";\n  }\n  if (answer !== 1 || answer !== 2) {\n    return \"always\";\n  }\n  if (score >= 50 && score > 40) {\n    return \"pass\";\n  }\n  return \"fail\";\n}\n\nconsole.log(grade(50, 1, 60));\n", ["analysis-always-true@5", "analysis-never-true@2"] },
        { "two comparisons of one number", "function grade(mark: number, answer: number, score: number): string {\n  if (mark >= 0 && mark <= 100) {\n    return \"impossible\";\n  }\n  if (mark < 0 || mark > 100) {\n    return \"always\";\n  }\n  if (score > 90 || score > 80 && answer > 10) {\n    return \"pass\";\n  }\n  return \"fail\";\n}\n\nconsole.log(grade(50, 1, 60));\n", [] },
        { "a value given twice, with the mistake", "function area(width: number, height: number): number {\n  let result: number = width * height;\n  result = width * width;\n  return result;\n}\n\nconsole.log(area(3, 4));\n", ["analysis-overwritten-before-read@2"] },
        { "a value given twice, with the mistake", "function measure(text: string): number {\n  return text.length;\n}\n\nfunction totalOf(values: number[]): number {\n  let total = 0;\n  total = values.reduce((sum, value) => sum + value, 0);\n  return total;\n}\n\nfunction area(width: number, height: number): number {\n  let result = width * height;\n  console.log(result);\n  result = width * width;\n  return result;\n}\n\nfunction parse(text: string): number {\n  let value = text.length;\n  try {\n    value = JSON.parse(text);\n  } catch (error) {\n    console.log(\"not JSON, its length is\", value);\n  }\n  return value;\n}\n\nfunction sized(text: string): number {\n  let size = text.length * 2;\n  size = measure(text);\n  return size;\n}\n\nconsole.log(totalOf([1, 2]), area(3, 4), parse(\"x\"), sized(\"ab\"));\n", ["analysis-overwritten-before-read@29"] },
        { "a parameter given a value, with the mistake", "function totalPrice(price: number, quantity: number): number {\n  quantity = 1;\n  return price * quantity;\n}\n\nconsole.log(totalPrice(4, 3));\n", ["analysis-parameter-ignored@2"] },
        { "a parameter given a value", "function totalPrice(price: number, quantity: number): number {\n  return price * quantity;\n}\n\nconsole.log(totalPrice(4, 3));\n", [] },
        { "a parameter given a value", "function cleaned(name: string): string {\n  name = name.trim();\n  return name.toUpperCase();\n}\n\nfunction atLeastOne(quantity: number): number {\n  if (quantity < 1) {\n    quantity = 1;\n  }\n  return quantity;\n}\n\nfunction logged(step: number): number {\n  console.log(`step ${step}`);\n  step = 2;\n  return step;\n}\n\nconsole.log(cleaned(\"  ann \"), atLeastOne(0), logged(5));\n", [] },
    };

    [Theory]
    [MemberData(nameof(RightAndWrong))]
    [MemberData(nameof(ReadLineByLineBefore))]
    public async Task TheMistakeIsFoundAndTheProgramWithoutItIsNot(string what, string code, string[] expected)
    {
        if (await ReadAsync(("program.ts", code)) is not { } program) return;

        Assert.Empty(program.Problems);
        Assert.True(expected.SequenceEqual(Said(program)), $"{what}: {string.Join(", ", Said(program))}");
    }

    [Fact]
    public async Task AListsTypeSaysWhatIsSearched()
    {
        if (await ReadAsync(("count.ts", """
            function count(words: string[], known: string[]): number {
              let found = 0;
              for (const word of words) {
                if (known.includes(word)) found += 1;
              }
              return found;
            }
            console.log(count(["a"], ["a"]));
            """)) is not { } program) return;

        var searched = Assert.Single(AbstractChecks.Run(program, new SourceText()));
        Assert.Equal(Confidence.Likely, searched.Confidence);
        Assert.DoesNotContain("cannot see", searched.Message);
    }

    /// <summary>What a function of another file gives back is known where it is called, its import followed.</summary>
    [Fact]
    public async Task AFunctionImportedFromAnotherFileIsFollowed()
    {
        if (await ReadAsync(
            ("report.ts", """
                import { find } from "./users.ts";
                export function report(name: string): string {
                  const user = find(name);
                  return user.first;
                }
                console.log(report("ann"));
                """),
            ("users.ts", """
                export interface User { first: string }
                export function find(name: string): User | null {
                  return null;
                }
                """)) is not { } program) return;

        Assert.Empty(program.Problems);
        Assert.Equal("`user` is null here, so reading `.first` fails with a TypeError", Assert.Single(AbstractChecks.Run(program, new SourceText())).Message);
    }

    /// <summary>A value is quoted as the program writes it, its own === and quotes kept, and one written over several lines too.</summary>
    [Fact]
    public async Task AValueWrittenOverSeveralLinesIsQuotedAsWritten()
    {
        if (await ReadAsync(("decode.ts", """
            function decoded(bytes: Uint8Array): number {
              const reader =
                typeof TextDecoder !== "undefined"
                  ? new TextDecoder('utf-16le')
                  : undefined;
              return bytes.length;
            }
            console.log(decoded(new Uint8Array(3)));
            """)) is not { } program) return;

        var unread = Assert.Single(AbstractChecks.Run(program, new SourceText()));
        Assert.Equal("analysis-value-never-read", unread.CheckId);
        Assert.StartsWith("`reader` is given `typeof TextDecoder !== \"undefined\" ? new TextDecoder('utf-16le') : undefined` on line 2", unread.Message);
    }

    [Fact]
    public async Task WhenAValueMayBeLeftOutIsSaidAsJavaScriptHasIt()
    {
        if (await ReadAsync(("greet.ts", """
            interface User { name: string }
            function greet(user?: User): string {
              return "hello " + user.name;
            }
            console.log(greet({ name: "sam" }));
            """)) is not { } program) return;

        var missing = Assert.Single(AbstractChecks.Run(program, new SourceText()));
        Assert.Equal("On one way through the code `user` is always undefined here - for example when it is left out or passed undefined - so `user.name` fails with a TypeError",
            missing.Message);
        Assert.Equal("`user` is undefined", missing.Witness);
        Assert.Equal(Confidence.Possible, missing.Confidence);
    }

    /// <summary>What Node.js cannot take the types out of is said, in its words, and nothing is said of the file.</summary>
    [Fact]
    public async Task AFileNodeCannotTakeTheTypesOutOfIsNotRead()
    {
        if (await ReadAsync(("colour.ts", "enum Colour { Red, Blue }\nconsole.log(Colour.Red);")) is not { } program) return;

        Assert.Contains("colour.ts: ", Assert.Single(program.Problems));
        Assert.Contains("enum", Assert.Single(program.Problems));
        Assert.Empty(program.AllFunctions);
    }

    /// <summary>The failing call is made in a copy of the module, its imports kept, and its own top-level code and list of exports left out.</summary>
    [Theory]
    [InlineData("greet.ts")]
    [InlineData("greet.mts")]
    public async Task AFailingInputIsRunInAModule(string name)
    {
        if (NodeThatRunsTypeScript is not { } node || await ReadAsync(
            (name, """
                import { title } from "./words.ts";
                import type { Named } from "./words.ts";

                const GREETING: string = "hello ";
                const started = Number(process.argv[7].length);

                function greet(user?: Named): string {
                  const name: string = user.name;
                  return GREETING + title(name);
                }

                console.log(greet({ name: "sam" }), started);
                export {
                  greet,
                  started,
                };
                """),
            ("words.ts", """
                export interface Named { name: string }
                export function title(word: string): string {
                  return word.charAt(0).toUpperCase() + word.slice(1);
                }
                """)) is not { } program) return;

        var findings = await JavaScriptConfirmation.ConfirmAsync(AbstractChecks.Run(program, new SourceText()), program, node, CancellationToken.None);

        var missing = Assert.Single(findings, finding => finding.CheckId == "analysis-null-used");
        Assert.Equal(8, missing.Span.Line);
        Assert.Equal("Running `greet(undefined)` stopped with TypeError: Cannot read properties of undefined (reading 'name') on line 8.", missing.Confirmation);
        Assert.Equal(Confidence.Certain, missing.Confidence);
    }

    [Theory]
    [InlineData("sort.ts", "export ", "")]
    [InlineData("sort.cts", "", "module.exports = { ordered };")]
    public async Task ASortIsCalledOnListsOfAxiomsOwn(string name, string export, string last)
    {
        if (NodeThatRunsTypeScript is not { } node || await ReadAsync((name, $$"""
            {{export}}function ordered(marks: number[]): number[] {
              for (let end = marks.length - 1; end > 0; end--) {
                for (let at = 0; at < end; at++) {
                  if (marks[at] > marks[at + 1]) {
                    const held: number = marks[at];
                    marks[at] = marks[at + 1];
                    marks[at + 1] = held;
                  }
                }
              }
              return marks;
            }
            {{last}}
            """)) is not { } program) return;

        var tried = await AlgorithmTrial.TryAsync(AlgorithmRecognition.Of(program), program, node, CancellationToken.None, null);

        Assert.Empty(tried.Findings);
        Assert.Equal("Called with 10 lists of Axiom's own - empty, of one item, in order, in reverse order, with repeats and below zero - it gave each back in order, with the same items.",
            Assert.Single(tried.Seen).Tried);
    }
}
