using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// Guides for the checks of JSX, each explained for someone new to it. What each mistake does is what the JSX grammar -
/// facebook.github.io/jsx - says, and what TypeScript's compiler was seen reporting; GuideExampleTests reads every example
/// with every check of its kind of file, and fails on anything found.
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
            function Title({ text }) {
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
            function Avatar({ photo, name }) {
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
            function Intro() {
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
            function Next() {
              return <button className="next">Next {'>'}</button>;
            }
            """),
    ];
}
