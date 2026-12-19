using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// Guides for the checks of JSX and of React's components, each explained for someone new to them. What each mistake does is
/// what TypeScript's compiler was seen reporting, and, for React's, what React 19.3.1 was seen doing and its own messages say;
/// GuideExampleTests reads every example with every check of its kind of file, and fails on anything found.
/// </summary>
internal static class JsxPatternGuides
{
    private const string NotBuilt =
        "JSX is turned into JavaScript before anything runs it, and the file cannot be as it is written, so nothing built from " +
        "it runs: TypeScript's compiler reports an error there, and so does the build of the app.";

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        GuideFor(["jsx-closing-tag-mismatch"], "A closing tag that closes something else",
            "In JSX every element is closed by a tag of its own name: <h1> by </h1>, <ul> by </ul>, and a fragment, <>, by </>. " +
            "JSX does not close elements for you the way a browser does with HTML, so a closing tag with another name - often " +
            "one renamed in one place and not the other - does not close the element that is open.",
            NotBuilt,
            "Give the closing tag the name of the element it closes, or rename the opening tag to match it.",
            """
            export function Title({ text }) {
              return <h1 className="title">{text}</h1>;
            }
            """),

        GuideFor(["jsx-element-not-closed"], "An element never closed",
            "Every JSX element is closed: by a closing tag of its name, <p>...</p>, or by ending its tag with />, as in " +
            "<img src={photo} />. HTML lets some be left open - a <p> ends where the next block starts, and an <img> or a <br> " +
            "has no closing tag at all - but JSX does not, so an element left open takes in everything after it.",
            NotBuilt,
            "Add the closing tag where the element should end, or end its tag with /> when there is nothing inside it.",
            """
            export function Avatar({ photo, name }) {
              return (
                <figure>
                  <img src={photo} alt={name} />
                  <figcaption>{name}</figcaption>
                </figure>
              );
            }
            """),

        GuideFor(["jsx-elements-side-by-side"], "Two elements where one is allowed",
            "A piece of JSX is one element with everything else inside it: what a component returns, or what is inside a pair " +
            "of brackets, is one element. Two written one after the other - a heading and a paragraph - are two values with " +
            "nothing joining them, and JSX has no way to give back two.",
            NotBuilt,
            "Put them inside one element: a <div>, or a fragment, <>...</>, which groups them without adding anything to the page.",
            """
            export function Intro() {
              return (
                <>
                  <h1>Welcome</h1>
                  <p>Pick a course to start.</p>
                </>
              );
            }
            """),

        GuideFor(["jsx-sign-in-text"], "A > or } in JSX text",
            "In JSX text, < starts a tag, { starts code and } ends it, so JSX does not allow a > or a } written in text either. A " +
            "stray one is usually a bracket left over from code that was moved, or an arrow meant to be shown as text.",
            NotBuilt,
            "Write the sign as code holding a string, {'>'} or {'}'}, or the way HTML writes it, &gt; or &rbrace;.",
            """
            export function Next() {
              return <button className="next">Next {'>'}</button>;
            }
            """),

        GuideFor(["jsx-tag-not-finished"], "A tag JSX cannot finish reading",
            "A JSX tag is written <name, then its attributes - each a name, given a value in quotes or in braces, or none - then > " +
            "or />. Anything else inside the tag stops JSX reading it: a bracket, a sign, a value with neither quotes nor braces, a " +
            "quote never closed, or the file ending first. In JSX a < starts a tag wherever a value can go and everywhere in an " +
            "element's text, so a sign meant as less than often starts one: =< written for <=, or a < in a sentence on the page.",
            NotBuilt,
            "Finish the tag with its > or />, and give each attribute its value in quotes or braces; where the < was meant as less " +
            "than, write <= for less than or equal, or {'<'} or &lt; to show the sign in text.",
            """
            export function Score({ points }) {
              return <p className="score">Under {'<'} 10: {points < 10 ? "yes" : "no"}</p>;
            }
            """),

        GuideFor(["react-hook-not-called-every-time"], "A hook called only sometimes",
            "A hook - useState, useEffect, and every function whose name starts with use - is how a component keeps something from " +
            "one draw to the next. React does not know hooks by their names: it matches each one to what it holds by the order " +
            "they are called in, the first useState to the first state, and so on. So each hook has to be called on every draw, " +
            "in the same order - at the top of the component or of a hook of your own, never inside an if, a loop or a function " +
            "passed to another, and never after a return that can come first.",
            "When a draw calls a hook fewer or a hook more, every hook after it is matched with another's state: React stops with " +
            "\"Rendered fewer hooks than expected.\" or \"Rendered more hooks than during the previous render.\", or the component " +
            "shows values that belong to another hook.",
            "Call the hook at the top of the component, above any if and any return, and put the if inside it instead - in the " +
            "function you give useEffect, or where its value is used. A hook needed in a function of its own makes that function " +
            "a hook, named with use, or a component, named with a capital.",
            """
            import { useState, useEffect } from "react";

            export function Clock({ running }) {
              const [seconds, setSeconds] = useState(0);
              useEffect(() => {
                if (!running) return;
                const timer = setInterval(() => setSeconds(value => value + 1), 1000);
                return () => clearInterval(timer);
              }, [running]);
              return <p>{seconds} seconds</p>;
            }
            """),

        GuideFor(["react-state-set-while-drawing"], "State set while the component is drawn",
            "A component's function is how React draws it, and React calls it again whenever its state changes. Setting state - " +
            "calling the function useState gives back - in the component's own code, or in an attribute written as a call, such " +
            "as onClick={...(...)}, which calls it while drawing rather than on a click, changes the state on every draw, so each " +
            "draw asks for another.",
            "React stops with \"Too many re-renders. React limits the number of renders to prevent an infinite loop.\" and draws " +
            "nothing.",
            "Give the event a function that sets the state when the event happens, onClick={() => ...}, or set it in an effect. A " +
            "value that comes from the props or the state is worked out while drawing, into a variable of its own, rather than " +
            "kept in state.",
            """
            import { useState } from "react";

            export function Counter() {
              const [count, setCount] = useState(0);
              return <button onClick={() => setCount(count + 1)}>Clicked {count} times</button>;
            }
            """),

        GuideFor(["react-list-item-without-key"], "A list's items with no key",
            "When a component draws a list with map, React tells the items apart from one draw to the next - which was added, " +
            "which taken away, which moved - by each one's key: key={...} on what map gives back, a value that is different " +
            "for every item and stays with it, such as its id.",
            "React warns \"Each child in a list should have a unique \"key\" prop.\" and, with no keys, tells the items apart by " +
            "their places in the list: when one is added or taken away at the top, what each item holds - text typed into it, " +
            "a box ticked - stays where it was and ends up with another item.",
            "Give what map gives back a key that comes from the item itself, such as its id. Its place in the list - the number " +
            "map passes as its second value - changes when items are added, taken away or moved, so it does not stay with its item.",
            """
            export function StudentList({ students }) {
              return (
                <ul>
                  {students.map(student => <li key={student.id}>{student.name}</li>)}
                </ul>
              );
            }
            """),
    ];
}
