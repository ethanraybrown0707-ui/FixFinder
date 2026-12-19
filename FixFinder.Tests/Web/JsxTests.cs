using FixFinder.Core;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Tests;

/// <summary>
/// JavaScript and TypeScript with JSX in them, read as saved and never built or run. Each mistake here was given to
/// TypeScript 7.0.2's compiler first - tsc --noEmit --allowJs --jsx preserve - and each problem the reader finds is the first
/// error the compiler's parser met in that piece of JSX, one tsc lists at that line and column - with the errors that follow
/// from it, which tsc lists by where they are; in each file said to have none, the compiler reported no JSX error.
/// </summary>
public class JsxTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Save(string fileName, string content)
    {
        var path = Path.Combine(_temp.Path, fileName);
        File.WriteAllText(path, content.ReplaceLineEndings("\n"));
        return path;
    }

    private IReadOnlyList<LogicFinding> Scanned(string fileName, string content) => LogicPatterns.Scan(SourceFile.Read(Save(fileName, content))!);

    // ---- reading, as TypeScript's compiler does ----

    /// <summary>One piece of JSX each, with the error TypeScript 7.0.2's parser met first in it, at its line and column - or none.</summary>
    [Theory]
    [InlineData("main.jsx", "function Card() {\n  return (\n    <div className=\"card\">\n      <h1>Title</h2>\n    </div>\n  );\n}\n", "TS17002", 4, 18)]
    [InlineData("main.jsx", "function Card() {\n  return (\n    <div className=\"card\">\n      <p>Text\n    </div>\n  );\n}\n", "TS17008", 4, 8)]
    [InlineData("main.jsx", "function Card() {\n  return (\n    <div>\n      <img src=\"a.png\">\n    </div>\n  );\n}\n", "TS17008", 4, 8)]
    [InlineData("main.jsx", "function Card() {\n  return (\n    <section>\n      <div>\n        <p>Text\n    </section>\n  );\n}\n", "TS17002", 6, 7)]
    [InlineData("main.jsx", "function Card() {\n  return (\n    <div>\n      <p>Text</p>\n", "TS17008", 3, 6)]
    [InlineData("main.jsx", "function Card() {\n  return (\n    <h1>Title</h1>\n    <p>Text</p>\n  );\n}\n", "TS2657", 3, 5)]
    [InlineData("main.jsx", "function Card() {\n  return <div><p>a</p></div><span/>;\n}\n", "TS2657", 2, 10)]
    [InlineData("main.jsx", "function Card() {\n  return <p>a > b</p>;\n}\n", "TS1382", 2, 15)]
    [InlineData("main.jsx", "function Card() {\n  return <p>a } b</p>;\n}\n", "TS1381", 2, 15)]
    [InlineData("main.jsx", "function Card() {\n  return <div>text</>;\n}\n", "TS1003", 2, 21)]
    [InlineData("main.jsx", "function F() {\n  return <>text</div>;\n}\n", "TS17015", 2, 18)]
    [InlineData("main.jsx", "function Card() {\n  return <a.b>x</a.c>;\n}\n", "TS17002", 2, 18)]
    [InlineData("main.jsx", "function Card({ items }) {\n  return (\n    <ul>\n      {items.map(item => <li>{item}</li>)}\n    </ul>\n  );\n}\nfunction Ok() {\n  const name = \"x\";\n  return <><p class=\"a\">Don't {name}</p><br /></>;\n}\n", null, 0, 0)]
    [InlineData("main.jsx", "function D() {\n  return <svg:rect></svg:rect>;\n}\nfunction E() {\n  return <my-widget data-x=\"1\">ok</my-widget>;\n}\n", null, 0, 0)]
    [InlineData("main.jsx", "function Card() {\n  return <div title=\"a\n  b\" data-x={1}>{/* note */}</div>;\n}\nfunction Two() {\n  return <div className=\"x\" / >;\n}\n", null, 0, 0)]
    [InlineData("main.tsx", "const first = <T,>(items: T[]): T => items[0];\nconst pick = <T extends object>(item: T) => item;\nfunction Card({ title }: { title: string }) {\n  return <h1 className={title as string}>{first<string>([title])}</h1>;\n}\n", null, 0, 0)]
    [InlineData("main.tsx", "type Props<T> = { items: T[] };\nconst List = <T,>({ items }: Props<T>) => <ul>{items.map((item, index) => <li key={index}>{String(item)}</li>)}</ul>;\nfunction Page() {\n  return (\n    <section>\n      <List<number> items={[1, 2]} />\n      <List<Map<string, number>>\n        items={[]}\n      />\n    </section>\n  );\n}\n", null, 0, 0)]
    [InlineData("main.tsx", "type Base = { id: number };\nconst withDefault = <Item = Base,>(item: Item) => item;\nconst withConst = <const T,>(value: T) => value;\nconst both = <T extends Base = Base>(value: T) => value;\nfunction Page() {\n  return <section extends=\"x\">{withDefault({ id: 1 }).id}</section>;\n}\n", null, 0, 0)]
    [InlineData("main.jsx", "const a = <div className=\"a\" )>x</div>;\n", "TS1003", 1, 30)]
    [InlineData("main.jsx", "const a = (\n  <div\n    )\n);\n", "TS1003", 3, 5)]
    [InlineData("main.jsx", "if (count =<limit) { go(); }\n", "TS1003", 1, 18)]
    [InlineData("main.jsx", "const a = <div className=a>x</div>;\n", "TS1145", 1, 26)]
    [InlineData("main.jsx", "const a = <div className=</div>;\n", "TS1145", 1, 26)]
    [InlineData("main.jsx", "const a = <div className=\"a>x</div>;\n", "TS1002", 2, 1)]
    [InlineData("main.jsx", "const a = <br / x>;\n", "TS1005", 1, 17)]
    [InlineData("main.jsx", "const a = <div>x</div;\n", "TS1005", 1, 22)]
    [InlineData("main.jsx", "let row = <tr\n", "TS1005", 2, 1)]
    [InlineData("main.jsx", "const a = <div><span className=\"a\"\n", "TS1005", 2, 1)]
    [InlineData("main.jsx", "const a = <Item.>x</Item.>;\n", "TS1003", 1, 17)]
    [InlineData("main.jsx", "const a = <div>a < b</div>;\n", "TS1003", 1, 21)]
    [InlineData("main.jsx", "const a = <div>a <</div>;\n", "TS1003", 1, 19)]
    [InlineData("main.jsx", "function Score({ points }) {\n  return <p>Score < 10</p>;\n}\n", "TS1003", 2, 21)]
    [InlineData("main.jsx", "const a = <div>x</ div>;\n", null, 0, 0)]
    public void EachPieceOfJsxHasTheErrorTypeScriptReportedFirstOrNone(string fileName, string code, string? error, int line, int column)
    {
        var read = JsxReader.Read(code, JsxReader.IsTsx(fileName));

        if (error is null)
        {
            Assert.Empty(read.Problems);
            Assert.NotNull(read.AsJavaScript);
            return;
        }

        var first = read.Problems[0];
        Assert.Equal((error, line, column), (first.Code, first.Line, first.Column));
        Assert.Null(read.AsJavaScript);
    }

    [Fact]
    public void EachPieceOfJsxHasItsFirstProblemOnly()
    {
        // TypeScript listed five errors here: the </section> taken for the <p>'s closing tag, then section and div never closed,
        // and the code after them read as their text - each following from the <p> left open.
        var leftOpen = JsxReader.Read("function Card() {\n  return (\n    <section>\n      <div>\n        <p>Text\n    </section>\n  );\n}\n", false);
        // And two, one in each function's JSX.
        var oneInEach = JsxReader.Read("function A() {\n  return <p>a</b>;\n}\nfunction B() {\n  return (\n    <h1>x</h1>\n    <p>y</p>\n  );\n}\n", false);

        Assert.Equal(["TS17002 6 7"], leftOpen.Problems.Select(problem => $"{problem.Code} {problem.Line} {problem.Column}"));
        Assert.Equal(["TS17002 2 16", "TS2657 6 5"], oneInEach.Problems.Select(problem => $"{problem.Code} {problem.Line} {problem.Column}"));
    }

    [Fact]
    public void AFragmentNeverClosedIsPutOnItsOwnLine()
    {
        // TypeScript puts TS17014 in the space before the <> - line 2, column 11, after "return (" - and Axiom on the <>.
        var found = Assert.Single(Scanned("main.jsx", "function Card() {\n  return (\n    <>\n      <p>Text</p>\n"), finding => finding.PatternId.StartsWith("jsx-", StringComparison.Ordinal));

        Assert.Equal(("jsx-element-not-closed", 3), (found.PatternId, found.Line));
        Assert.Contains("error TS17014 in the space just before it", found.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheJavaScriptWrittenKeepsEveryLineAndColumn()
    {
        const string code = "function List({ items }) {\n  return (\n    <ul className=\"list\">\n      {items.map(item => <Row key={item.id} item={item} />)}\n    </ul>\n  );\n}\n";

        var javaScript = JsxReader.Read(code, false).AsJavaScript!;

        Assert.Equal(code.Length, javaScript.Length);
        Assert.Equal(code.Split('\n').Select(line => line.Length), javaScript.Split('\n').Select(line => line.Length));
        Assert.Equal(code.IndexOf("items.map(item =>", StringComparison.Ordinal), javaScript.IndexOf("items.map(item =>", StringComparison.Ordinal));
        Assert.Equal(code.IndexOf("Row", StringComparison.Ordinal), javaScript.IndexOf("Row", StringComparison.Ordinal));
        Assert.DoesNotContain("className", javaScript, StringComparison.Ordinal);
        Assert.DoesNotContain('<', javaScript);
    }

    [Fact]
    public void ALessThanWhereAValueCannotStartIsNoJsx()
    {
        var read = JsxReader.Read("function smaller(a, b) {\n  return a <b ? a : b;\n}\nconst x = 1 < 2;\n", false);

        Assert.Empty(read.Expressions);
        Assert.Empty(read.Problems);
    }

    // ---- the findings ----

    [Theory]
    [InlineData("main.jsx", "function Card({ title }) {\n  return (\n    <section className=\"card\">\n      <h2>{title}</h3>\n    </section>\n  );\n}\n", "jsx-closing-tag-mismatch", 4)]
    [InlineData("main.jsx", "function Avatar({ photo }) {\n  return (\n    <figure>\n      <img src={photo} alt=\"\">\n    </figure>\n  );\n}\n", "jsx-element-not-closed", 4)]
    [InlineData("main.jsx", "function Intro() {\n  return (\n    <h1>Welcome</h1>\n    <p>Pick a course.</p>\n  );\n}\n", "jsx-elements-side-by-side", 3)]
    [InlineData("main.jsx", "function Next() {\n  return <button>Next ></button>;\n}\n", "jsx-sign-in-text", 2)]
    [InlineData("main.tsx", "function Title({ text }: { text: string }) {\n  return <h1>{text}</h2>;\n}\n", "jsx-closing-tag-mismatch", 2)]
    public void EachMistakeIsFoundOnItsLine(string fileName, string code, string checkId, int line)
    {
        var found = Scanned(fileName, code).Where(finding => finding.PatternId.StartsWith("jsx-", StringComparison.Ordinal)).ToList();

        Assert.Equal((checkId, line), (found[0].PatternId, found[0].Line));
        Assert.Equal((Severity.Error, Confidence.Certain), (found[0].Severity, found[0].Confidence));
    }

    [Fact]
    public void AClosingTagOfAnotherNameIsSaidWithBothTagsAndTheCompilersError()
    {
        var found = Assert.Single(Scanned("main.jsx", "function Card({ title }) {\n  return (\n    <section>\n      <h2>{title}</h3>\n    </section>\n  );\n}\n"));

        Assert.Equal(
            "`</h3>` on line 4 does not close the element open there, `<h2>`, from line 4 - JSX closes an element only with a tag of its own name, " +
            "`</h2>` - so the file cannot be turned into JavaScript as written: TypeScript's compiler reports error TS17002 at it, \"Expected " +
            "corresponding JSX closing tag for 'h2'.\".",
            found.Message);
        Assert.Null(found.Fix);
    }

    [Fact]
    public void AnImgLeftOpenAsHtmlLeavesItIsSaidToNeedItsSlash()
    {
        var found = Assert.Single(Scanned("main.jsx", "function Avatar({ photo }) {\n  return (\n    <figure>\n      <img src={photo} alt=\"\">\n    </figure>\n  );\n}\n"));

        Assert.Contains("the `</figure>` on line 5 closes the element around it", found.Message, StringComparison.Ordinal);
        Assert.Contains("HTML closes a <img> by itself, and JSX does not: write it `<img ... />`", found.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheJavaScriptChecksReadTheCodeAroundTheJsxAndChangeTheFileItself()
    {
        var file = Save("main.jsx", "function Badge({ count }) {\n  if (count == \"0\") {\n    return null;\n  }\n  return <span className=\"badge\">{count}</span>;\n}\n");

        var found = Assert.Single(LogicPatterns.Scan(SourceFile.Read(file)!), finding => finding.PatternId == "logic-js-loose-equality");

        Assert.Equal(2, found.Line);
        Assert.Equal(file, found.Fix!.File);
        Assert.Equal(["  if (count === \"0\") {"], found.Fix.NewLines);
    }

    [Fact]
    public void AChangeToALineWithJsxOnItIsNotOffered()
    {
        var found = Assert.Single(Scanned("main.jsx", "function Badge({ count }) {\n  return <span>{count == \"0\" ? \"none\" : count}</span>;\n}\n"),
            finding => finding.PatternId == "logic-js-loose-equality");

        Assert.Equal(2, found.Line);
        Assert.Null(found.Fix);
    }

    [Fact]
    public void JsxThatCannotBeTurnedIntoJavaScriptIsReadOnlyByTheJsxChecks()
    {
        var found = Scanned("main.jsx", "function Badge({ count }) {\n  if (count == \"0\") {\n    return null;\n  }\n  return <span>{count}</p>;\n}\n");

        Assert.Equal(["jsx-closing-tag-mismatch"], found.Select(finding => finding.PatternId));
    }

    [Fact]
    public void ATsxFilesCodeIsReadWithItsTypesTakenOut()
    {
        if (TargetFactory.FindOnPath("node") is not { } node || !TypeScriptCheck.NodeRunsTypeScript(node)) return;

        var found = Scanned("main.tsx", "export function Badge({ count }: { count: string }) {\n  if (count == \"0\") {\n    return null;\n  }\n  return <span>{count}</span>;\n}\n");

        Assert.Equal((2, "logic-js-loose-equality"), (found.Single().Line, found.Single().PatternId));
    }

    [Fact]
    public void TextInATemplateStringIsNoCode()
    {
        const string code = "function pick(inputName) {\n  return document.querySelector(\n    `input[name=\"${inputName}\"]:checked`,\n  );\n}\n" +
            "function snippet(id) {\n  return `\n    try {\n      run('${id}');\n    } catch (err) { }\n  `;\n}\n";

        Assert.Empty(Scanned("main.js", code));
        Assert.Empty(Scanned("main.jsx", code));
    }

    [Fact]
    public void ASpreadListMakesAnArrayOfItsItems()
    {
        Assert.Empty(Scanned("main.js", "function siblings(node) {\n  return Array(...node.parentElement.childNodes).filter(child => child !== node);\n}\n"));
    }

    // ---- reading only ----

    [Fact]
    public void AJsxFileIsOnlyEverRead()
    {
        var file = Save("App.jsx", "export default function App() {\n  return <h1>Hello</h1>;\n}\n");

        Assert.Equal(CodeLanguage.Jsx, CodeLanguage.Of(file));
        Assert.Equal(CodeLanguage.Jsx, CodeLanguage.Of(Path.ChangeExtension(file, ".tsx")));
        Assert.True(CodeLanguage.Jsx.IsOnlyRead);
        Assert.Contains("*.jsx", TargetFactory.FileDialogFilter, StringComparison.Ordinal);
        Assert.Contains("*.tsx", TargetFactory.FileDialogFilter, StringComparison.Ordinal);

        var plan = TargetFactory.FromFile(file);
        Assert.True(plan.OnlyRead);
        Assert.Contains("a JSX file is read, never built or run", plan.Explanation, StringComparison.Ordinal);
    }

    /// <summary>
    /// A closing tag where JSX's braces need a value: what is wrong is in the JavaScript inside them, which TypeScript's compiler
    /// reports - TS1109 at the &lt;/, and TS1135 inside a call's brackets - and Axiom does not read; nothing is said of the element,
    /// which tsc says nothing of either, and the report says where reading stopped.
    /// </summary>
    [Theory]
    [InlineData("export function Panel() {\n  return <div>{items.map(</div>;\n}\n")]
    [InlineData("export function Panel() {\n  return <div>{(</div>;\n}\n")]
    public void AClosingTagWhereAValueGoesStopsTheReadingWithNothingSaid(string code)
    {
        var file = Save("Panel.jsx", code);
        var scan = LogicPatterns.ScanCounted(SourceFile.Read(file)!);

        Assert.DoesNotContain(scan.Findings, finding => finding.PatternId.StartsWith("jsx-", StringComparison.Ordinal));
        Assert.StartsWith("The JSX in Panel.jsx from line 2: ", scan.NotRead, StringComparison.Ordinal);
    }

    [Fact]
    public void BracesHoldingAClosingTagStopTheReadingWithNothingSaidOfTheElement()
    {
        var read = JsxReader.Read("const a = <div>{</div>;\n", typeScript: false);

        Assert.Empty(read.Problems);
        Assert.Null(read.AsJavaScript);
        Assert.Equal(1, read.NotReadFrom);

        var file = Save("Panel.jsx", "export function Panel() {\n  return <div>{</div>;\n}\n");
        var scan = LogicPatterns.ScanCounted(SourceFile.Read(file)!);
        Assert.DoesNotContain(scan.Findings, finding => finding.PatternId.StartsWith("jsx-", StringComparison.Ordinal));
        Assert.Equal("The JSX in Panel.jsx from line 2: Axiom's reader could not read it there, so what is wrong from there was not looked for, " +
                     "and JavaScript's checks read none of the file - TypeScript's compiler, tsc, reports a mistake there.", scan.NotRead);
    }

    [Fact]
    public void AMistakeInTheJsxIsSaidToKeepJavaScriptsChecksOut()
    {
        var file = Save("Title.jsx", "export function Title() {\n  return <h1>Hi</h2>;\n}\n");

        var scan = LogicPatterns.ScanCounted(SourceFile.Read(file)!);

        Assert.Contains(scan.Findings, finding => finding.PatternId == "jsx-closing-tag-mismatch" && finding.Line == 2);
        Assert.Equal("JavaScript's checks, in Title.jsx: its JSX has a mistake on line 2 that stops it being turned into JavaScript, so they " +
                     "read none of it - they do once that is mended.", scan.NotRead);
    }

    [Fact]
    public void ATagNotFinishedIsSaidWithWhatTheLessThanMayHaveBeenMeantAs()
    {
        var reversed = Assert.Single(Scanned("check.jsx", "function check(count, limit) {\n  if (count =<limit) { return true; }\n}\n"));
        Assert.Equal("jsx-tag-not-finished", reversed.PatternId);
        Assert.Equal(
            "`<limit` on line 2 starts a JSX element - a `<` straight before a name, where a value can be, starts one, and `)` on line 2 is " +
            "neither one of its attributes nor the `>` or `/>` that ends its tag - if less than or equal was meant, it is written `<=` - so " +
            "the file cannot be turned into JavaScript as written: TypeScript's compiler reports error TS1003 at it, \"Identifier expected.\".",
            reversed.Message);

        var inText = Assert.Single(Scanned("score.jsx", "function Score() {\n  return <p>Score < 10</p>;\n}\n"));
        Assert.Equal(
            "A `<` on line 2, in the text of `<p>`, from line 2, starts a tag - JSX reads every `<` in an element's text as one - and `1` " +
            "follows it where the tag's name must come - to show the sign itself, write `{'<'}` or `&lt;` - so the file cannot be turned " +
            "into JavaScript as written: TypeScript's compiler reports error TS1003 at it, \"Identifier expected.\".",
            inText.Message);

        var fileEnds = Assert.Single(Scanned("row.jsx", "function Row() {\n  return <tr className=\"row\"\n"));
        Assert.Equal(2, fileEnds.Line);
        Assert.Equal(
            "`<tr` on line 2 starts a JSX element - a `<` straight before a name, where a value can be, starts one, and the file ends inside " +
            "its opening tag, before the `>` or `/>` that ends it - so the file cannot be turned into JavaScript as written: TypeScript's " +
            "compiler reports error TS1005 at the file's end, \"'/' expected.\".",
            fileEnds.Message);
    }

    /// <summary>
    /// JavaScript with JSX in it, as Create React App writes a component in a .js file: a tag written to its end makes it JSX -
    /// checked against ESLint's parser, espree 10.4.0, over 3,084 files - and a less than JavaScript cannot read does not.
    /// </summary>
    [Theory]
    [InlineData("export default function App() {\n  return <div className=\"App\"><p>Hi</p></div>;\n}\n", true)]
    [InlineData("const list = items.map(item => <li key={item}>{item}</li>);\n", true)]
    [InlineData("const empty = <></>;\n", true)]
    [InlineData("const line = <br />;\n", true)]
    [InlineData("function Title() {\n  return <h2>Title</h3>;\n}\n", true)]
    [InlineData("if (count =<limit) { go(); }\n", false)]
    [InlineData("print(<value);\n", false)]
    [InlineData("const smaller = a<b;\nif (x <y) { go(); }\n", false)]
    [InlineData("let html = \"<p>\" + text + '</p>';\nconst tag = `<b>${text}</b>`;\nconst pattern = /<p>/;\n", false)]
    [InlineData("let y = < 3;\n", false)]
    public void JavaScriptIsJsxWhenATagIsWrittenInItToItsEnd(string code, bool hasJsx)
    {
        Assert.Equal(hasJsx, JsxReader.HasJsx(code));
        Assert.Equal(hasJsx, JsxReader.HoldsJsx(Save("main.js", code)));
    }

    [Fact]
    public void AJavaScriptComponentIsReadAsJsx()
    {
        var app = Save("App.js", "import Button from \"./Button\";\n\nexport default function App() {\n  return <h1>Hi</h2>;\n}\n");
        var button = Save("Button.js", "export default function Button() {\n  return <button />;\n}\n");
        Save("Button.jsx", "export default function Button() {\n  return <button />;\n}\n");

        var plan = TargetFactory.FromFile(app);
        Assert.True(plan.OnlyRead);
        Assert.Contains("JavaScript with JSX written in it, as Create React App writes a component, is read, never built or run", plan.Explanation, StringComparison.Ordinal);

        var found = Assert.Single(Scanned("App.js", File.ReadAllText(app)));
        Assert.Equal(("jsx-closing-tag-mismatch", 4), (found.PatternId, found.Line));

        // A build tool tries .js before .jsx, as Vite does.
        Assert.Equal([app, button], ProgramFiles.Of(app));
    }

    [Fact]
    public async Task ThePlaceThatRunsProgramsRefusesAJavaScriptComponent()
    {
        var file = Save("App.js", "export default function App() {\n  return <h1>Hello</h1>;\n}\n");

        var run = await new TargetRunner().RunAsync(new TargetSpec { ExecutablePath = file, WorkingDirectory = _temp.Path }, CancellationToken.None);

        Assert.Equal(RunOutcome.LaunchFailed, run.Outcome);
        Assert.Equal("JavaScript with JSX written in it is read as it was saved, never run.", run.LaunchError);
    }

    [Fact]
    public async Task ThePlaceThatRunsProgramsRefusesAJsxFile()
    {
        var file = Save("App.jsx", "export default function App() {\n  return <h1>Hello</h1>;\n}\n");

        var run = await new TargetRunner().RunAsync(new TargetSpec { ExecutablePath = file, WorkingDirectory = _temp.Path }, CancellationToken.None);

        Assert.Equal(RunOutcome.LaunchFailed, run.Outcome);
        Assert.Equal("A JSX file is read as it was saved, never run.", run.LaunchError);
    }

    [Fact]
    public void TheFilesAJsxFileImportsAreFoundAsABuildToolFindsThem()
    {
        var app = Save("App.jsx", "import Button from \"./Button\";\nimport { total } from \"./sums\";\nimport Card from \"./card\";\nimport \"./App.css\";\n\nexport default function App() {\n  return <Button label={total([1, 2])} />;\n}\n");
        var button = Save("Button.jsx", "export default function Button({ label }) {\n  return <button>{label}</button>;\n}\n");
        var sums = Save("sums.js", "export function total(values) {\n  return values.reduce((sum, value) => sum + value, 0);\n}\n");
        Directory.CreateDirectory(Path.Combine(_temp.Path, "card"));
        var card = Save(Path.Combine("card", "index.tsx"), "export default function Card() {\n  return <div />;\n}\n");
        Save("App.css", "button { color: navy; }\n");

        Assert.Equal([app, button, sums, card], ProgramFiles.Of(app));
    }

    [Fact]
    public void PastedJsxIsToldFromJavaScriptAndHtml()
    {
        Assert.Equal(CodeLanguage.Jsx, PastedCode.LanguageOf("function Card({ title }) {\n  return <h1 className=\"title\">{title}</h1>;\n}\n"));
        Assert.Equal(CodeLanguage.Jsx, PastedCode.LanguageOf("const [count, setCount] = useState(0);\nreturn <button onClick={() => setCount(count + 1)}>{count}</button>;\n"));
        Assert.Equal(CodeLanguage.JavaScript, PastedCode.LanguageOf("const total = 3;\nconsole.log(total);\n"));
        Assert.Equal(CodeLanguage.Html, PastedCode.LanguageOf("<!DOCTYPE html>\n<html lang=\"en\">\n<body>\n  <p>Hello</p>\n</body>\n</html>\n"));
    }

    [Fact]
    public void JsxsOwnChecksAreSentNowhereAndItsJavaScriptsToMdn()
    {
        static Finding About(string ruleId, string file) => new()
        {
            Kind = FindingKind.Logic, Severity = Severity.Error, Confidence = Confidence.Certain, File = file, Line = 1,
            Title = "t", Explanation = "e", WhyItMatters = "w", SuggestedFix = "f", CorrectedExample = "", RuleId = ruleId,
        };

        Assert.Null(Documentation.For(About("jsx-closing-tag-mismatch", @"C:\work\App.jsx")));
        Assert.Equal("MDN Web Docs", Documentation.For(About("logic-js-loose-equality", @"C:\work\App.jsx"))?.SiteName);
    }
}
