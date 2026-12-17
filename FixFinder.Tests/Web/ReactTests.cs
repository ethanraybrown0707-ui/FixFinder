using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Tests;

/// <summary>
/// The mistakes in React components that React itself reports, each program here given to React first: the hooks and the state
/// set while drawing to React's own lint rules, eslint-plugin-react-hooks 7.1.1's rules-of-hooks and set-state-in-render, which
/// reported each at the line the check finds it on and nothing in the programs said to have none; and each program setting
/// state or drawing a list, built by TypeScript 7.0.2 and drawn by React 19.3.1's renderToString in development, which stopped
/// with "Too many re-renders" for each state mistake, warned "Each child in a list should have a unique \"key\" prop." for each
/// list, and drew the others without a word.
/// </summary>
public class ReactTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The three checks of React's rules these programs were given to React's lint rules and React for; ReactComponentTests has the others'.</summary>
    private static readonly HashSet<string> ReactsRules = ["react-hook-not-called-every-time", "react-state-set-while-drawing", "react-list-item-without-key"];

    private IReadOnlyList<LogicFinding> Found(string fileName, string code)
    {
        var path = Path.Combine(_temp.Path, fileName);
        File.WriteAllText(path, code.ReplaceLineEndings("\n"));
        return LogicPatterns.Scan(SourceFile.Read(path)!).Where(finding => ReactsRules.Contains(finding.PatternId)).ToList();
    }

    [Theory]
    [InlineData("main.jsx", "import { useState } from \"react\";\n\nexport function Panel({ show }) {\n  if (show) {\n    const [open, setOpen] = useState(false);\n  }\n  return <p>Panel</p>;\n}\n", "react-hook-not-called-every-time", 5)]
    [InlineData("main.jsx", "import { useState } from \"react\";\n\nexport function First({ items }) {\n  if (items.length === 0) {\n    return null;\n  }\n  const [first] = useState(items[0]);\n  return <p>{first}</p>;\n}\n", "react-hook-not-called-every-time", 7)]
    [InlineData("main.jsx", "import { useEffect } from \"react\";\n\nexport function Logger({ names }) {\n  for (const name of names) {\n    useEffect(() => console.log(name), [name]);\n  }\n  return <p>{names.length}</p>;\n}\n", "react-hook-not-called-every-time", 5)]
    [InlineData("main.jsx", "import { useState } from \"react\";\n\nexport function Scores({ marks }) {\n  return <ul>{marks.map(mark => { const [shown] = useState(mark); return <li key={mark}>{shown}</li>; })}</ul>;\n}\n", "react-hook-not-called-every-time", 4)]
    [InlineData("main.jsx", "import { useState } from \"react\";\n\nexport function Save() {\n  function handleClick() {\n    const [saved, setSaved] = useState(true);\n  }\n  return <button onClick={handleClick}>Save</button>;\n}\n", "react-hook-not-called-every-time", 5)]
    [InlineData("main.jsx", "import { useMemo } from \"react\";\n\nexport function Total({ big, marks }) {\n  const total = big ? useMemo(() => marks.length, [marks]) : 0;\n  return <p>{total}</p>;\n}\n", "react-hook-not-called-every-time", 4)]
    [InlineData("main.jsx", "import { useState } from \"react\";\n\nconst shared = useState(0);\n\nexport function Shared() {\n  return <p>{shared[0]}</p>;\n}\n", "react-hook-not-called-every-time", 3)]
    [InlineData("main.jsx", "import { useEffect } from \"react\";\n\nexport function Title({ text }) {\n  if (text) useEffect(() => { document.title = text; }, [text]);\n  return <h1>{text}</h1>;\n}\n", "react-hook-not-called-every-time", 4)]
    [InlineData("main.jsx", "import { memo, useState } from \"react\";\n\nexport const Card = memo(({ title }) => {\n  if (title) {\n    useState(title);\n  }\n  return <h2>{title}</h2>;\n});\n", "react-hook-not-called-every-time", 5)]
    [InlineData("main.jsx", "import { useState, useEffect, useMemo } from \"react\";\n\nexport function Counter({ step }) {\n  const [count, setCount] = useState(0);\n  const doubled = useMemo(() => (count > 1 ? count * 2 : count), [count]);\n  useEffect(() => {\n    if (count > 9) setCount(0);\n  }, [count]);\n  return <button onClick={() => setCount(count + step)}>{doubled}</button>;\n}\n", null, 0)]
    [InlineData("main.jsx", "import { useState } from \"react\";\n\nexport function Safe() {\n  try {\n    const [value] = useState(0);\n    console.log(value);\n  } catch (error) {\n    console.error(error);\n  }\n  return <p>Safe</p>;\n}\n", null, 0)]
    [InlineData("main.jsx", "import { useState, useContext, createContext } from \"react\";\n\nconst Theme = createContext(\"light\");\n\nexport function useTheme() {\n  return useContext(Theme);\n}\n\nexport function useToggle(start) {\n  const [on, setOn] = useState(start);\n  return [on, () => setOn(!on)];\n}\n", null, 0)]
    [InlineData("main.jsx", "import { useState } from \"react\";\n\nexport function Clicks() {\n  const [count, setCount] = useState(0);\n  setCount(count + 1);\n  return <p>{count}</p>;\n}\n", "react-state-set-while-drawing", 5)]
    [InlineData("main.jsx", "import { useState } from \"react\";\n\nexport function Clicks() {\n  const [count, setCount] = useState(0);\n  return <button onClick={setCount(count + 1)}>{count}</button>;\n}\n", "react-state-set-while-drawing", 5)]
    [InlineData("main.jsx", "import { useState } from \"react\";\n\nexport function Echo({ value }) {\n  const [previous, setPrevious] = useState(value);\n  if (previous !== value) {\n    setPrevious(value);\n  }\n  return <p>{previous}</p>;\n}\n", null, 0)]
    [InlineData("main.jsx", "import { useState, useEffect } from \"react\";\n\nexport function Clicks() {\n  const [count, setCount] = useState(0);\n  useEffect(() => {\n    setCount(1);\n  }, []);\n  return <button onClick={() => setCount(count + 1)}>{count}</button>;\n}\n", null, 0)]
    [InlineData("main.jsx", "const pets = [{ id: 1, name: \"Rex\" }, { id: 2, name: \"Tom\" }];\n\nexport function Pets() {\n  return <ul>{pets.map(pet => <li>{pet.name}</li>)}</ul>;\n}\n", "react-list-item-without-key", 4)]
    [InlineData("main.jsx", "const pets = [{ id: 1, name: \"Rex\" }, { id: 2, name: \"Tom\" }];\n\nexport function Pets() {\n  return (\n    <ul>\n      {pets.map((pet) => {\n        const label = pet.name.toUpperCase();\n        return <li>{label}</li>;\n      })}\n    </ul>\n  );\n}\n", "react-list-item-without-key", 8)]
    [InlineData("main.jsx", "const pets = [{ id: 1, name: \"Rex\" }, { id: 2, name: \"Tom\" }];\n\nexport function Pets() {\n  return <dl>{pets.map(pet => <><dt>{pet.id}</dt><dd>{pet.name}</dd></>)}</dl>;\n}\n", "react-list-item-without-key", 4)]
    [InlineData("main.jsx", "const pets = [{ id: 1, name: \"Rex\" }, { id: 2, name: \"Tom\" }];\n\nexport function Pets() {\n  return <ul>{pets.map(pet => <li key={pet.id}><b>{pet.name}</b> <i>{pet.id}</i></li>)}</ul>;\n}\n", null, 0)]
    [InlineData("main.jsx", "import { useState } from \"react\";\n\nconst wrap = component => component;\n\nexport const Panel = wrap((props) => {\n  const [open] = useState(false);\n  return <p>{String(open)}</p>;\n});\n", null, 0)]
    [InlineData("main.jsx", "import { useEffect } from \"react\";\n\nexport function Title({ text }) {\n  if (typeof window !== \"undefined\") {\n    // eslint-disable-next-line react-hooks/rules-of-hooks\n    useEffect(() => { document.title = text; }, [text]);\n  }\n  return <h1>{text}</h1>;\n}\n", null, 0)]
    [InlineData("main.jsx", "import { useEffect } from \"react\";\n\nexport function Title({ text }) {\n  if (typeof window !== \"undefined\") {\n    useEffect(() => { document.title = text; }, [text]);\n  }\n  return <h1>{text}</h1>;\n}\n", "react-hook-not-called-every-time", 5)]
    [InlineData("main.jsx", "import * as React from \"react\"\n\nexport function Copy({ code }) {\n  const [copied, setCopied] = React.useState(false)\n  const label = copied ? \"Copied\" : `--preset ${code}`\n\n  React.useEffect(() => {\n    if (copied) setTimeout(() => setCopied(false), 2000)\n  }, [copied])\n\n  return <button onClick={() => setCopied(true)}>{label}</button>\n}\n", null, 0)]
    [InlineData("main.jsx", "import { useRef, useState } from \"react\"\n\nexport function Field({ wide, locked }) {\n  const size = wide ? 20 : 10 // a \"wide\" one\n  const box = useRef(null)\n  const shown = locked || \"none\"\n  const [text, setText] = useState(shown)\n  return <input ref={box} size={size} value={text} onChange={event => setText(event.target.value)} />\n}\n", null, 0)]
    [InlineData("main.jsx", "import { useMemo } from \"react\"\n\nexport function Total({ big, marks }) {\n  const total = big\n    ? useMemo(() => marks.length, [marks])\n    : 0\n  return <p>{total}</p>\n}\n", "react-hook-not-called-every-time", 5)]
    [InlineData("main.jsx", "import { useState } from \"react\"\n\nexport function Save({ open }) {\n  const shown = open &&\n    useState(false)\n  return <p>{String(shown)}</p>\n}\n", "react-hook-not-called-every-time", 5)]
    public void EachComponentHasTheMistakeReactReportedOrNone(string fileName, string code, string? checkId, int line)
    {
        var found = Found(fileName, code);

        if (checkId is null)
        {
            Assert.Empty(found);
            return;
        }

        Assert.Equal((checkId, line), (Assert.Single(found).PatternId, found[0].Line));
    }

    [Fact]
    public void AHookInAnIfIsSaidWithTheRuleReactsLintReportsItBy()
    {
        var found = Assert.Single(Found("main.jsx", "function Panel({ show }) {\n  if (show) {\n    const [open] = useState(false);\n  }\n  return <p>{show}</p>;\n}\n"));

        Assert.Equal(
            "`useState` on line 3 is called inside the `if` on line 2, so only on some draws - React matches each hook to what it holds by the order " +
            "hooks are called in, so one left out moves every hook after it onto another's - React's own lint rule for hooks, react-hooks/rules-of-hooks, " +
            "reports it: \"React Hook \"useState\" is called conditionally. React Hooks must be called in the exact same order in every component render.\"",
            found.Message);
    }

    [Fact]
    public void AHookCalledThroughReactIsNamedAsReactsLintNamesIt()
    {
        var found = Assert.Single(Found("main.jsx", "function Panel({ show }) {\n  if (show) {\n    React.useState(0);\n  }\n  return <p>{show}</p>;\n}\n"));

        Assert.Contains("\"React Hook \"React.useState\" is called conditionally.", found.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEventGivenTheSettersCallIsGivenAFunctionInstead()
    {
        var found = Assert.Single(Found("main.jsx", "function Clicks() {\n  const [count, setCount] = useState(0);\n  return <button onClick={setCount(count + 1)}>{count}</button>;\n}\n"));

        Assert.Equal(["  return <button onClick={() => setCount(count + 1)}>{count}</button>;"], found.Fix!.NewLines);
        Assert.Contains("\"Too many re-renders. React limits the number of renders to prevent an infinite loop.\"", found.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AListItemWithNoKeyIsSaidWithTheMapThatMakesIt()
    {
        var found = Assert.Single(Found("main.jsx", "function Pets({ pets }) {\n  return (\n    <ul>\n      {pets.map(pet =>\n        <li>{pet.name}</li>)}\n    </ul>\n  );\n}\n"));

        Assert.Equal(5, found.Line);
        Assert.StartsWith("`<li>` on line 5 is what the `map` on line 4 gives back for each item, and has no `key`", found.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReactsChecksAreSentNowhere()
    {
        static Finding About(string ruleId) => new()
        {
            Kind = FindingKind.Logic, Severity = Severity.Error, Confidence = Confidence.Certain, File = @"C:\work\App.jsx", Line = 1,
            Title = "t", Explanation = "e", WhyItMatters = "w", SuggestedFix = "f", CorrectedExample = "", RuleId = ruleId,
        };

        Assert.All(ReactLogicPatterns.All, check => Assert.Null(Documentation.For(About(check.Id))));
    }

    [Fact]
    public void ATsxComponentIsReadWithItsTypesTakenOut()
    {
        if (FixFinder.Core.Execution.TargetFactory.FindOnPath("node") is not { } node || !FixFinder.Core.Execution.TypeScriptCheck.NodeRunsTypeScript(node)) return;

        var found = Found("main.tsx", "function Panel({ show }: { show: boolean }) {\n  if (show) {\n    const [open] = useState<boolean>(false);\n  }\n  return <p>{String(show)}</p>;\n}\n");

        Assert.Equal(("react-hook-not-called-every-time", 3), (Assert.Single(found).PatternId, found[0].Line));
    }
}
