using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.Web;

namespace FixFinder.Tests;

/// <summary>
/// What a React component declares and never uses, and what draws it again for nothing - each program with the one mistake
/// the check finds, at its line, or none - and the components of an app read together: two written the same, files importing
/// each other in a circle, and Angular components given one selector.
/// </summary>
public class ReactComponentTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static readonly HashSet<string> ComponentChecksIds =
    [
        "react-component-never-used", "react-prop-never-used", "react-state-never-read", "react-state-never-set", "react-context-value-made-each-draw",
        "react-dependency-made-each-draw", "react-effect-sets-state-every-draw", "react-component-too-large",
    ];

    private SourceFile Saved(string fileName, string code)
    {
        var path = Path.Combine(_temp.Path, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, code.ReplaceLineEndings("\n"));
        return SourceFile.Read(path)!;
    }

    private IReadOnlyList<LogicFinding> Found(string code, string fileName = "main.jsx") =>
        LogicPatterns.Scan(Saved(fileName, code)).Where(finding => ComponentChecksIds.Contains(finding.PatternId)).ToList();

    [Theory]
    [InlineData("function Badge({ label }) {\n  return <span>{label}</span>;\n}\n\nexport default function App() {\n  return <p>Hi</p>;\n}\n", "react-component-never-used", 1)]
    [InlineData("const Card = ({ title }) => <h2>{title}</h2>;\n\nexport default function App() {\n  return <p>Hi</p>;\n}\n", "react-component-never-used", 1)]
    [InlineData("import React from \"react\";\n\nclass Old extends React.Component {\n  render() {\n    return <p>Old</p>;\n  }\n}\n\nexport default function App() {\n  return <p>New</p>;\n}\n", "react-component-never-used", 3)]
    [InlineData("function Tree({ depth }) {\n  return depth > 0 ? <Tree depth={depth - 1} /> : <p>leaf</p>;\n}\n\nexport default function App() {\n  return <p>Hi</p>;\n}\n", "react-component-never-used", 1)]
    [InlineData("function Badge({ label }) {\n  return <span>{label}</span>;\n}\n\nexport default function App() {\n  return <Badge label=\"Hi\" />;\n}\n", null, 0)]
    [InlineData("export function Badge({ label }) {\n  return <span>{label}</span>;\n}\n", null, 0)]
    [InlineData("function Badge({ label }) {\n  return <span>{label}</span>;\n}\n\nexport { Badge };\n", null, 0)]
    [InlineData("// eslint-disable-next-line no-unused-vars\nfunction Badge({ label }) {\n  return <span>{label}</span>;\n}\n\nexport default function App() {\n  return <p>Hi</p>;\n}\n", null, 0)]
    [InlineData("export function Card({ title, subtitle }) {\n  return <h2>{title}</h2>;\n}\n", "react-prop-never-used", 1)]
    [InlineData("export function Card({\n  title,\n  size = 10,\n}) {\n  return <h2>{title}</h2>;\n}\n", "react-prop-never-used", 3)]
    [InlineData("export function Card({ title: heading }) {\n  return <h2>{heading}</h2>;\n}\n", null, 0)]
    [InlineData("export function Card({ title, onClose, ...rest }) {\n  return <h2 {...rest}>{title}</h2>;\n}\n", null, 0)]
    [InlineData("import { useState } from \"react\";\n\nexport function Saver() {\n  const [saved, setSaved] = useState(false);\n  return <button onClick={() => setSaved(true)}>Save</button>;\n}\n", "react-state-never-read", 4)]
    [InlineData("import { useState } from \"react\";\n\nexport function Greeting() {\n  const [name, setName] = useState(\"Ada\");\n  return <p>{name}</p>;\n}\n", "react-state-never-set", 4)]
    [InlineData("import { useState } from \"react\";\n\nexport function Toggle() {\n  const [open, setOpen] = useState(false);\n  return <button onClick={() => setOpen(!open)}>{open ? \"Hide\" : \"Show\"}</button>;\n}\n", null, 0)]
    [InlineData("import { createContext, useState } from \"react\";\n\nexport const Theme = createContext(null);\n\nexport function ThemeProvider({ children }) {\n  const [dark, setDark] = useState(false);\n  return <Theme.Provider value={{ dark, setDark }}>{children}</Theme.Provider>;\n}\n", "react-context-value-made-each-draw", 7)]
    [InlineData("import { createContext, useState } from \"react\";\n\nexport const Theme = createContext(null);\n\nexport function ThemeProvider({ children }) {\n  const [dark, setDark] = useState(false);\n  const theme = { dark, setDark };\n  return <Theme.Provider value={theme}>{children}</Theme.Provider>;\n}\n", "react-context-value-made-each-draw", 7)]
    [InlineData("import { createContext, useMemo, useState } from \"react\";\n\nexport const Theme = createContext(null);\n\nexport function ThemeProvider({ children }) {\n  const [dark, setDark] = useState(false);\n  const theme = useMemo(() => ({ dark, setDark }), [dark]);\n  return <Theme.Provider value={theme}>{children}</Theme.Provider>;\n}\n", null, 0)]
    [InlineData("import { useEffect, useState } from \"react\";\n\nexport function Results({ query }) {\n  const [rows, setRows] = useState([]);\n  const options = { method: \"GET\" };\n  useEffect(() => {\n    fetch(\"/api?q=\" + query, options).then(response => response.json()).then(setRows);\n  }, [query, options]);\n  return <p>{rows.length}</p>;\n}\n", "react-dependency-made-each-draw", 5)]
    [InlineData("import { useCallback } from \"react\";\n\nexport function Search({ query }) {\n  const load = () => fetch(query);\n  const run = useCallback(() => load(), [load]);\n  return <button onClick={run}>Search</button>;\n}\n", "react-dependency-made-each-draw", 4)]
    [InlineData("import { useEffect, useState } from \"react\";\n\nexport function Results({ query }) {\n  const [rows, setRows] = useState([]);\n  useEffect(() => {\n    const options = { method: \"GET\" };\n    fetch(\"/api?q=\" + query, options).then(response => response.json()).then(setRows);\n  }, [query]);\n  return <p>{rows.length}</p>;\n}\n", null, 0)]
    [InlineData("import { useEffect, useState } from \"react\";\n\nexport function Ticker() {\n  const [count, setCount] = useState(0);\n  useEffect(() => {\n    setCount(count + 1);\n  });\n  return <p>{count}</p>;\n}\n", "react-effect-sets-state-every-draw", 5)]
    [InlineData("import { useEffect, useState } from \"react\";\n\nexport function Ticker() {\n  const [count, setCount] = useState(0);\n  useEffect(() => {\n    setCount(count + 1);\n  }, []);\n  return <p>{count}</p>;\n}\n", null, 0)]
    [InlineData("import { useEffect, useState } from \"react\";\n\nexport function Ticker() {\n  const [count, setCount] = useState(0);\n  useEffect(() => {\n    setCount(0);\n  });\n  return <p>{count}</p>;\n}\n", null, 0)]
    [InlineData("import { useEffect, useState } from \"react\";\n\nexport function Ticker({ limit }) {\n  const [count, setCount] = useState(0);\n  useEffect(() => {\n    if (count < limit) setCount(count + 1);\n  });\n  return <p>{count}</p>;\n}\n", null, 0)]
    [InlineData("export function Bar({ width, style }) {\n  return <div style={{ width, ...style }}></div>;\n}\n", null, 0)]
    [InlineData("export default function App({ Component, pageProps }) {\n  return <Component {...pageProps} />;\n}\n", null, 0)]
    [InlineData("export function Cluster({ items, own }) {\n  const all = [...own, ...items];\n  return <p>{all.length}</p>;\n}\n", null, 0)]
    [InlineData("import { memo } from \"react\";\n\nexport default memo(function CodeBlock({ children }) {\n  return <pre>{children}</pre>;\n});\n", null, 0)]
    [InlineData("export const parts = {\n  MaxWidth({ children }) {\n    return <div>{children}</div>;\n  },\n  Wide: function Wide({ children }) {\n    return <div>{children}</div>;\n  },\n};\n", null, 0)]
    [InlineData("export const Default = {\n  render: function Render() {\n    return <p>Hi</p>;\n  },\n};\n", null, 0)]
    [InlineData("import { createContext } from \"react\";\n\nexport const Item = createContext(null);\n\nexport function List({ rows, draw }) {\n  return rows.map(row => (\n    <Item.Provider key={row.id} value={{ id: row.id }}>{draw(row)}</Item.Provider>\n  ));\n}\n", "react-context-value-made-each-draw", 7)]
    [InlineData("import { createContext, useMemo } from \"react\";\n\nexport const Item = createContext(null);\n\nexport function Page({ id, children }) {\n  const drawn = useMemo(() => <Item.Provider value={{ id }}>{children}</Item.Provider>, [id, children]);\n  return <main>{drawn}</main>;\n}\n", null, 0)]
    public void EachComponentHasTheMistakeTheCheckFindsOrNone(string code, string? checkId, int line)
    {
        var found = Found(code);

        if (checkId is null)
        {
            Assert.True(found.Count == 0, string.Join("; ", found.Select(finding => $"{finding.PatternId} {finding.Line}: {finding.Message}")));
            return;
        }

        Assert.Equal((checkId, line), (Assert.Single(found).PatternId, found[0].Line));
    }

    [Fact]
    public void AComponentNeverUsedIsSaidWithTheMessageEslintGivesForItsKind()
    {
        var declared = Assert.Single(Found("function Badge({ label }) {\n  return <span>{label}</span>;\n}\n\nexport default function App() {\n  return <p>Hi</p>;\n}\n"));
        var assigned = Assert.Single(Found("const Card = ({ title }) => <h2>{title}</h2>;\n\nexport default function App() {\n  return <p>Hi</p>;\n}\n"));

        Assert.Contains("\"'Badge' is defined but never used.\"", declared.Message);
        Assert.Contains("\"'Card' is assigned a value but never used.\"", assigned.Message);
    }

    [Fact]
    public void ARenamedPropIsSaidByTheNameItIsGivenInTheComponent()
    {
        var found = Assert.Single(Found("export function Card({ title: heading }) {\n  return <h2>Card</h2>;\n}\n"));

        Assert.Contains("takes `title` from its props as `heading` on line 1", found.Message);
    }

    [Fact]
    public void AComponentOverThreeHundredLinesIsSaidAsASuggestionAndOneOfThreeHundredIsNot()
    {
        static string Component(int bodyLines) =>
            "export function Long() {\n  return (\n    <div>\n" + string.Concat(Enumerable.Range(1, bodyLines).Select(number => $"      <p>Line {number}</p>\n")) + "    </div>\n  );\n}\n";

        // The function's own lines - its first and the five around the paragraphs - and the paragraphs make its length.
        var tooLong = Found(Component(ReactLogicPatterns.LargestComponent - 5));
        var longest = Found(Component(ReactLogicPatterns.LargestComponent - 6));

        Assert.Equal(("react-component-too-large", 1), (Assert.Single(tooLong).PatternId, tooLong[0].Line));
        Assert.Equal(Core.Checking.Severity.Suggestion, tooLong[0].Severity);
        Assert.Empty(longest);
    }

    // ---- read together ----

    [Fact]
    public void TwoComponentsWrittenTheSameButForTheirNamesAreSaidOnTheLaterOne()
    {
        var first = Saved("cards/StudentCard.jsx", "export function StudentCard({ student }) {\n  return (\n    <article className=\"card\">\n      <h2>{student.name}</h2>\n      <p>{student.email}</p>\n    </article>\n  );\n}\n");
        var second = Saved("cards/TeacherCard.jsx", "export function TeacherCard({ teacher }) {\n  return (\n    <article className=\"card\">\n      <h2>{teacher.name}</h2>\n      <p>{teacher.email}</p>\n    </article>\n  );\n}\n");

        var found = Assert.Single(ComponentChecks.Check([first, second]));

        Assert.Equal((ComponentChecks.ComponentWrittenTwice, second.Path, 1), (found.CheckId, found.Span.File, found.Span.Line));
        Assert.Contains("`TeacherCard`", found.Message);
        Assert.Contains("`StudentCard` in `StudentCard.jsx` on line 1", found.Message);
    }

    [Fact]
    public void ComponentsDrawingDifferentThingsAreNotCopies()
    {
        var first = Saved("cards/StudentCard.jsx", "export function StudentCard({ student }) {\n  return (\n    <article className=\"card\">\n      <h2>{student.name}</h2>\n      <p>{student.email}</p>\n    </article>\n  );\n}\n");
        var second = Saved("cards/TeacherCard.jsx", "export function TeacherCard({ teacher }) {\n  return (\n    <article className=\"card\">\n      <h2>{teacher.name}</h2>\n      <p>{teacher.office}</p>\n    </article>\n  );\n}\n");

        Assert.Empty(ComponentChecks.Check([first, second]));
    }

    [Theory]
    [InlineData("export function ErrorCard({ error }) {\n  return (\n    <article className=\"card\">\n      <h2>Read the error</h2>\n      <p title={error}>{error}</p>\n    </article>\n  );\n}\n", "export function WarningCard({ warning }) {\n  return (\n    <article className=\"card\">\n      <h2>Read the warning</h2>\n      <p title={warning}>{warning}</p>\n    </article>\n  );\n}\n")]
    [InlineData("export function IdCard({ id }) {\n  return (\n    <article className=\"card\">\n      <h2>Read it</h2>\n      <p id={id}>{id}</p>\n    </article>\n  );\n}\n", "export function LangCard({ lang }) {\n  return (\n    <article className=\"card\">\n      <h2>Read it</h2>\n      <p lang={lang}>{lang}</p>\n    </article>\n  );\n}\n")]
    [InlineData("export function First({ send }) {\n  const error = send.error;\n  return (\n    <button onClick={() => send({ error })}>\n      Send the report now\n    </button>\n  );\n}\n", "export function Second({ send }) {\n  const total = send.error;\n  return (\n    <button onClick={() => send({ total })}>\n      Send the report now\n    </button>\n  );\n}\n")]
    public void ComponentsWhoseTextAttributesOrKeysDifferAreNotCopies(string first, string second) =>
        Assert.Empty(ComponentChecks.Check([Saved("cards/First.jsx", first), Saved("cards/Second.jsx", second)]));

    [Fact]
    public void ComponentsOfThreeLinesAreTooSmallToBeCopies()
    {
        var both = Saved("cards/Boxes.jsx", "export function Hint({ children }) {\n  return <div className=\"box box-wide box-tall\">{children}</div>;\n}\n\nexport function Answer({ children }) {\n  return <div className=\"box box-wide box-tall\">{children}</div>;\n}\n");

        Assert.Empty(ComponentChecks.Check([both]));
    }

    [Fact]
    public void FilesImportingEachOtherInACircleAreSaidOnceWithEveryImport()
    {
        var app = Saved("src/App.jsx", "import { Header } from \"./Header\";\n\nexport const title = \"Marks\";\n\nexport default function App() {\n  return <Header />;\n}\n");
        var header = Saved("src/Header.jsx", "import { title } from \"./App\";\n\nexport function Header() {\n  return <h1>{title}</h1>;\n}\n");

        var found = Assert.Single(ComponentChecks.Check([app, header]));

        Assert.Equal((ComponentChecks.ImportsInACircle, app.Path, 1), (found.CheckId, found.Span.File, found.Span.Line));
        Assert.Contains("`App.jsx` imports `Header.jsx` on line 1, and `Header.jsx` imports `App.jsx` on line 1", found.Message);
        Assert.Contains("\"Dependency cycle detected.\"", found.Message);
    }

    [Fact]
    public void AnImportOfTypesOnlyOrOneMadeLaterIsNoCircle()
    {
        var app = Saved("src/App.tsx", "import type { Props } from \"./Header\";\n\nexport type Mark = number;\n\nexport default function App(props: Props) {\n  return <p>{props.title}</p>;\n}\n");
        var header = Saved("src/Header.tsx", "import type { Mark } from \"./App\";\n\nexport type Props = { title: string; mark?: Mark };\n\nexport function Header() {\n  const load = () => import(\"./App\");\n  return <button onClick={load}>Load</button>;\n}\n");

        Assert.Empty(ComponentChecks.Check([app, header]));
    }

    [Theory]
    [InlineData("import { Contents } from \"./Challenges\";")]
    [InlineData("import { type Contents } from \"./Challenges\";")]
    public void AnImportOfAnInterfaceIsTakenOutByTypeScriptSoItMakesNoCircle(string import)
    {
        var challenge = Saved("src/Challenge.tsx", $"{import}\n\nexport function Challenge(props: Contents) {{\n  return <p>{{props.title}}</p>;\n}}\n");
        var challenges = Saved("src/Challenges.tsx", "import { Challenge } from \"./Challenge\";\n\nexport interface Contents {\n  title: string;\n}\n\nexport function Challenges() {\n  return <Challenge title=\"One\" />;\n}\n");

        Assert.Empty(ComponentChecks.Check([challenge, challenges]));
    }

    [Fact]
    public void CirclesThatShareAFileAreOneTangleSaidByItsShortestWithTheRestNamed()
    {
        var index = Saved("routes/index.js", "import { pages } from \"./pages\";\nexport const go = () => pages;\n");
        var pages = Saved("routes/pages.js", "import { Home } from \"./Home\";\nimport { Team } from \"./Team\";\nexport const pages = [Home, Team];\n");
        var home = Saved("routes/Home.jsx", "import { go } from \"./index\";\nexport function Home() {\n  return <button onClick={go}>Home</button>;\n}\n");
        var team = Saved("routes/Team.jsx", "import { go } from \"./index\";\nexport function Team() {\n  return <button onClick={go}>Team</button>;\n}\n");

        var found = Assert.Single(ComponentChecks.Check([index, pages, home, team]));

        Assert.Equal((ComponentChecks.ImportsInACircle, index.Path, 1), (found.CheckId, found.Span.File, found.Span.Line));
        Assert.StartsWith("`routes/index.js` imports `pages.js` on line 1, `pages.js` imports `Home.jsx` on line 1, and `Home.jsx` imports `routes/index.js` on line 1", found.Message);
        Assert.Contains("and 1 more file is in a circle with them: `Team.jsx`", found.Message);
    }

    [Fact]
    public void ImportsInACircleInANodeProgramWithNoComponentsAreLeftToItsOwnCheck()
    {
        var first = Saved("lib/first.js", "import { second } from \"./second.js\";\nexport const first = () => second();\n");
        var second = Saved("lib/second.js", "import { first } from \"./first.js\";\nexport const second = () => first;\n");

        Assert.Empty(ComponentChecks.Check([first, second]));
    }

    [Fact]
    public void TwoAngularComponentsGivenOneSelectorAreSaidOnTheLaterOne()
    {
        var first = Saved("app/header.component.ts", "import { Component } from '@angular/core';\n\n@Component({\n  selector: 'app-header',\n  template: '<h1>Marks</h1>',\n})\nexport class HeaderComponent {}\n");
        var second = Saved("app/banner.component.ts", "import { Component } from '@angular/core';\n\n@Component({\n  selector: 'app-header',\n  template: '<h1>Banner</h1>',\n})\nexport class BannerComponent {}\n");

        var found = Assert.Single(ComponentChecks.Check([first, second]));

        Assert.Equal((ComponentChecks.SelectorUsedTwice, second.Path, 4), (found.CheckId, found.Span.File, found.Span.Line));
        Assert.Contains("`BannerComponent`", found.Message);
        Assert.Contains("`HeaderComponent` in `header.component.ts` is given on line 4", found.Message);
    }

    [Fact]
    public void AComponentATestFileWritesForItselfSharesNoSelectorWithTheApps()
    {
        var icon = Saved("app/icon.component.ts", "import { Component } from '@angular/core';\n\n@Component({\n  selector: 'app-icon',\n  template: '<i></i>',\n})\nexport class IconComponent {}\n");
        var test = Saved("app/menu.component.spec.ts", "import { Component } from '@angular/core';\n\n@Component({\n  selector: 'app-icon',\n  template: '<b></b>',\n})\nclass FakeIcon {}\n");

        Assert.Empty(ComponentChecks.Check([icon, test]));
    }
}
