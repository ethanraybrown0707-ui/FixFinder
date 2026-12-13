using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// Guides for the checks of web pages and stylesheets, each explained for someone new to them. What a browser does with each
/// mistake is what the HTML standard and CSS Syntax Level 3 say it does; GuideExampleTests reads every example with every
/// check of its kind of file, and fails on anything found.
/// </summary>
internal static class WebPatternGuides
{
    /// <summary>A whole page written as every page should start: a doctype, its language, its title and a viewport.</summary>
    private const string WholePage = """
        <!DOCTYPE html>
        <html lang="en">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <title>My first page</title>
        </head>
        <body>
          <h1>Hello</h1>
        </body>
        </html>
        """;

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        GuideFor(["css-unknown-property"], "A property CSS does not have",
            "Each line inside a CSS rule - a declaration - names a property, then a colon, then the value to give it: color: red. A browser " +
            "knows only the properties CSS defines, spelled as CSS spells them - in American English, with hyphens between words. A property " +
            "it does not know - colour, widht, font-colour - is skipped, with no error shown, as if the line were not there.",
            "The style never appears, and nothing says why: the page looks as if the line was never written.",
            "Spell the property as CSS does - the nearest property the finding names is usually the one meant.",
            """
            .banner {
              color: darkred;
              width: 300px;
            }
            """),

        GuideFor(["css-no-colon"], "A declaration with no colon",
            "A declaration is a property and its value with a colon between them: color: red. Without the colon - color red - the browser " +
            "cannot tell where the property ends and the value begins, so it skips everything up to the next semicolon.",
            "That style never applies, with no error shown.",
            "Put a colon straight after the property's name, before its value.",
            """
            p {
              color: navy;
              font-size: 18px;
            }
            """),

        GuideFor(["css-length-without-unit"], "A length with no unit",
            "A length in CSS - a width, a margin, a font size - is a number and a unit together: 100px, 2em, 50%. A number on its own means " +
            "nothing to the browser, except 0, which is zero in any unit. In a page that starts with <!DOCTYPE html>, as every page written " +
            "today should, a length with no unit makes the browser skip the whole declaration. A page with no doctype is drawn in quirks " +
            "mode, which reads some bare numbers as pixels - one reason the same line can seem to work in one page and not in another.",
            "The size is never applied, so the element keeps the size it had, with no error shown.",
            "Write the unit straight after the number, with no space between them: px for pixels, or em, rem or % for sizes that grow " +
            "with the text or the space around them.",
            """
            .card {
              width: 300px;
              padding: 10px;
              margin: 0;
            }
            """),

        GuideFor(["css-hex-colour-wrong-length"], "A # colour with the wrong number of digits",
            "A colour written with # is a hexadecimal number - digits 0 to 9 and letters a to f - giving how much red, green and blue there " +
            "is. CSS reads 3, 4, 6 or 8 of them: #f00 and #ff0000, and with a fourth or an eighth digit for how see-through it is. Anything " +
            "else - #12345, with five digits, or #ggg, with letters past f - is no colour at all, so the browser skips the declaration.",
            "The colour never appears, with no error shown, so the element keeps the colour it had.",
            "Write the colour with 3 or 6 digits from 0 to 9 and a to f - copying it again from the colour picker it came from is the surest way.",
            """
            .note {
              color: #1e3a8a;
              background-color: #fef3c7;
            }
            """),

        GuideFor(["css-unknown-colour"], "A word that is not a colour",
            "CSS knows 148 colours by name - red, navy, lightgreen, rebeccapurple - each written as one word in American English. A word " +
            "that is not one of them - grren, lightgrene - is not a colour, so the browser skips the declaration. Both gray and grey are " +
            "names, in every shade that has one.",
            "The colour never appears, with no error shown.",
            "Use one of CSS's colour names, spelled as it spells them - the nearest one the finding names is usually the one meant - or " +
            "write the colour as a # value.",
            """
            .success {
              color: darkgreen;
              border-left-color: green;
            }
            """),

        GuideFor(["css-missing-semicolon"], "A missing semicolon between two declarations",
            "Each declaration ends with a semicolon, and it is the semicolon - not the end of the line - that tells the browser where one " +
            "declaration stops and the next begins. With one missing, the browser reads on to the next semicolon, so two lines become one " +
            "declaration: color: red background: blue. No property takes a value like that, so both are skipped.",
            "Two styles disappear at once - the one missing its semicolon and the one after it - with no error shown.",
            "Put a semicolon at the end of the line the finding names. Ending every declaration with one, even the last in a rule, stops " +
            "this happening when a line is added after it.",
            """
            .box {
              color: white;
              background-color: navy;
            }
            """),

        GuideFor(["css-block-never-closed"], "A { that is never closed",
            "A rule's declarations go between { and }. When the } is missing, the browser does not stop at the end of the rule: it reads " +
            "on, and takes every rule after it as written inside it. After a style rule, those rules then apply only to elements inside " +
            "the ones it picks - or older browsers skip them; after an @media rule, they apply only when its condition holds.",
            "Rules far below the mistake stop working, so the cause is hard to find from where the page looks wrong.",
            "Add the missing } at the end of the rule the finding names. Writing the } as soon as you write the {, then filling in " +
            "between them, stops it happening.",
            """
            @media (max-width: 600px) {
              .menu {
                display: none;
              }
            }

            .footer {
              color: dimgray;
            }
            """),

        GuideFor(["css-brace-closes-nothing"], "A } that closes nothing",
            "Every } closes the { before it. One too many - often left behind when a rule was deleted or moved - closes nothing, and the " +
            "browser reads it as the start of the next rule's selector. A selector with a } in it is not one the browser understands, so " +
            "it skips that whole next rule.",
            "The rule after the stray } never applies, though nothing is wrong with it, so the mistake looks as if it is somewhere else.",
            "Delete the } the finding names - or, if a rule above it has lost its {, put that back instead.",
            """
            .header {
              color: navy;
            }

            .content {
              color: black;
            }
            """),

        GuideFor(["css-property-set-twice"], "A property set twice in one rule",
            "When one rule gives the same property two values, only one of them can apply: the later one, unless the earlier is marked " +
            "!important. The other has no effect at all - often a value changed by adding a line instead of editing the old one, or two " +
            "lines copied in from different places.",
            "Changing the line that has no effect does nothing to the page, which is confusing, and nobody reading the rule can tell which " +
            "value was meant.",
            "Keep the one value you want and delete the other. Writing a property twice on purpose, so that older browsers that do not " +
            "know a newer value fall back on the first, is the one exception - and Axiom does not report a later value written in a " +
            "function or in a word or unit CSS added after 2010.",
            """
            .title {
              color: navy;
              font-size: 24px;
            }
            """),

        GuideFor(["css-rule-overridden-later"], "A style replaced by a later rule",
            "When two rules have exactly the same selector, in the same place - not one inside an @media rule and the other outside it - " +
            "and both set a property, the browser uses the value from the one written later. The earlier value never applies. Splitting " +
            "one element's styles across two rules with the same selector makes this easy to miss.",
            "Changing the earlier value does nothing to the page, and it is easy to spend time changing the wrong rule.",
            "Put the styles for that selector into one rule, keeping the value you want, and delete the other.",
            """
            .button {
              color: white;
              background-color: darkblue;
              padding: 8px;
            }
            """),

        GuideFor(["css-wider-than-phone"], "A width wider than a phone",
            "A width in pixels stays that width on every screen. Many phones are 390 CSS pixels across or narrower, so in a page made for " +
            "phones - one with a viewport meta tag - an element set wider than that, such as width: 600px, does not fit on them: the page " +
            "has to be scrolled sideways, or part of the element is cut off at the edge of the screen.",
            "Anyone visiting on a phone has to scroll sideways to see all of it, or cannot see all of it at all.",
            "Give the element max-width: 100% as well, so it shrinks to fit a narrower screen - or use a width that grows and shrinks " +
            "with the screen, such as a percentage, or set a narrower width in an @media rule for small screens.",
            """
            .panel {
              width: 600px;
              max-width: 100%;
            }
            """),

        GuideFor(["css-z-index-unpositioned"], "A z-index that may do nothing",
            "z-index says which elements are drawn on top of which, but it only works on an element that is positioned - given position: " +
            "relative, absolute, fixed or sticky - or that is a flex or grid item, an element directly inside one laid out with display: " +
            "flex or display: grid. On any other element the browser ignores it, so raising the number changes nothing.",
            "The element stays behind, or in front of, whatever it was, however high the number goes.",
            "Add position: relative to the same rule - on its own it does not move the element - so that the z-index takes effect.",
            """
            .popup {
              position: relative;
              z-index: 10;
            }
            """),

        GuideFor(["css-z-index-far-above"], "A z-index far above the rest",
            "A huge z-index - 9999, 99999 - is usually written to force an element on top after a smaller one did not work. But z-index " +
            "only compares elements in the same stacking context: an element inside a parent that makes a stacking context of its own - " +
            "one positioned with a z-index, or given an opacity below 1 or a transform - is never drawn above what is outside that parent, " +
            "however large its number.",
            "The number does not fix the real cause, and the next element that has to go on top needs a larger number still.",
            "Find the parent whose stacking context holds the element back, and fix the order there - and keep the stylesheet's z-index " +
            "values few and small, such as 1, 2 and 3, so the order between them is clear.",
            """
            .menu {
              position: relative;
              z-index: 2;
            }

            .dialog {
              position: fixed;
              z-index: 3;
            }
            """),

        GuideFor(["css-moved-off-screen"], "An element moved off the screen",
            "Moving an element thousands of pixels past the edge - left: -9999px, text-indent: -9999px - hides it from the eye, but it is " +
            "still part of the page: a screen reader still reads it out, and the keyboard still moves to any link or button in it. " +
            "Sometimes that is what is meant, as for a link that skips to the main content; often the element was meant to be hidden from everyone.",
            "Text hidden from sight but not from a screen reader is read out to some visitors and never seen by others, and a keyboard " +
            "user can land on a link they cannot see.",
            "To hide it from everyone, use display: none, or the hidden attribute on the element. To hide it from sight but keep it for " +
            "screen readers, keep it as it is, or use the usual visually-hidden rule: position: absolute, a width and a height of 1px, " +
            "overflow: hidden and clip-path: inset(50%).",
            """
            .closed {
              display: none;
            }
            """),

        GuideFor(["css-fixed-height-clips"], "A fixed height that cuts content off",
            "An element given a fixed height and overflow: hidden shows only what fits in that height. Anything more - a longer text, a " +
            "larger font, a translation, or a narrow screen that wraps the text onto more lines - is cut off, with no scroll bar to reach it.",
            "Visitors whose text needs more room - because they chose a larger font, or read on a narrow screen - lose the end of it " +
            "without knowing it is there.",
            "Use min-height instead of height, so the element grows to fit what is in it, or overflow: auto, which adds a scroll bar only " +
            "when one is needed.",
            """
            .summary {
              min-height: 120px;
              overflow: auto;
            }
            """),

        GuideFor(["css-low-contrast"], "Text too faint against its background",
            "WCAG - the guidelines for making web pages usable by everyone - measures how much a text colour stands out from its " +
            "background as a contrast ratio, from 1 to 1 for the same colour up to 21 to 1 for black on white. Ordinary text needs at " +
            "least 4.5 to 1, and large text - 24 pixels, or 18.66 pixels in bold - at least 3 to 1. The ratio here is worked out from the " +
            "two colours in the rule, with WCAG's own formula.",
            "Faint text is hard to read for many people - anyone with weaker sight, or reading a phone outside in sunlight - and some " +
            "cannot read it at all.",
            "Make the text darker or the background lighter, or the other way round, until the ratio reaches 4.5 to 1 - a contrast " +
            "checker shows the ratio as a colour is changed.",
            """
            .notice {
              color: #333333;
              background-color: #ffffff;
            }
            """),

        GuideFor(["html-never-closed"], "An element that is never closed",
            "Most HTML elements have a start tag and an end tag - <div> and </div> - and everything between them is inside the element. " +
            "When the end tag is missing, the browser decides where the element ends: when an element around it is closed, or at the end " +
            "of the file. So it can take in far more of the page than was meant, and give all of it its styles.",
            "The styles and layout of the unclosed element spread over what comes after it, so the page looks wrong far from the mistake.",
            "Add the end tag where the element should end. Indenting what is inside each element makes a missing end tag easy to see.",
            """
            <div class="card">
              <h2>Contact</h2>
              <p>Write to us any time.</p>
            </div>
            """),

        GuideFor(["html-closes-nothing"], "An end tag that closes nothing",
            "An end tag closes the open element of its name. One with no element of its name open - a </span> after the span was already " +
            "closed, or one left behind when its start tag was deleted - closes nothing, and the browser ignores it. A </p> is the one " +
            "exception: with no paragraph open, the browser puts an empty paragraph where it is.",
            "It is usually a sign that the tags around it do not pair up as was meant, so an element may end sooner or later than the " +
            "page's layout expects.",
            "Delete the end tag the finding names - or, if its start tag was deleted by mistake, put that back.",
            """
            <p>Opening hours: <span class="time">9 to 5</span></p>
            """),

        GuideFor(["html-block-inside-paragraph"], "A block inside a paragraph",
            "A <p> holds a paragraph's text and what goes inside a line of text - links, bold words, images. It cannot hold a block: a " +
            "<div>, a list, a table, a heading or another <p>. When a block's start tag comes inside a paragraph, the browser ends the " +
            "paragraph there, so the block comes after it instead of inside it. The </p> written further on then finds no paragraph " +
            "open, and the browser puts a second, empty paragraph there.",
            "Styles meant for the paragraph do not reach the block, and the page has an empty paragraph in it that the HTML does not " +
            "seem to have - so the layout is not what the HTML looks like it says.",
            "Close the paragraph before the block starts, and start another after it if more text follows - or, if the block is meant " +
            "to be part of something larger, use a <div> to hold both instead of the <p>.",
            """
            <div class="intro">
              <p>Here is what we sell:</p>
              <ul>
                <li>Bread</li>
                <li>Milk</li>
              </ul>
            </div>
            """),

        GuideFor(["html-slash-does-not-close"], "A / that does not close an element",
            "In HTML a / at the end of a start tag - <div /> - closes nothing. Only elements that never hold anything, such as <br>, <img> " +
            "and <input>, have no end tag, and for them the / is allowed but changes nothing. On any other element the browser ignores the " +
            "/, so the element stays open and takes in what comes after it. XML and JSX close an element this way; HTML does not, except " +
            "inside SVG and MathML.",
            "Everything after the tag ends up inside the element, with its styles, which can break the layout of the rest of the page.",
            "Write the end tag: <div></div>. An element with nothing in it still needs one.",
            """
            <div class="spacer"></div>
            <p>Next section</p>
            """),

        GuideFor(["html-attribute-twice"], "An attribute written twice",
            "An attribute can be given only once on a tag. When it is written twice - two class attributes, or two style attributes - the " +
            "browser keeps the first and ignores the second, so what the second says never applies.",
            "The second value has no effect, with no error shown - often a class put in a second attribute instead of the first.",
            "Put the values together in one attribute: classes separated by spaces in one class attribute, and declarations separated " +
            "by semicolons in one style attribute.",
            """
            <p class="note important">Read this first.</p>
            """),

        GuideFor(["html-id-used-twice"], "An id used twice",
            "An id names one element, and no two elements in a page may share it. When two do, everything that finds an element by its " +
            "id - a link to #name, a label's for, getElementById in a script, an aria attribute - finds only the first, and never the second.",
            "A link, label or script meant for the second element works on the first instead.",
            "Give each element an id of its own - or, if the name is meant to mark several elements for styling, use a class instead.",
            """
            <section id="about">About us</section>
            <section id="contact">Contact us</section>
            """),

        GuideFor(["html-label-for-nothing"], "A label for an element that is not there",
            "A label's for attribute joins it to the form control whose id is the same: clicking the label then moves to the control, and " +
            "a screen reader says the label's words when the control is reached. When no element has that id - often a misspelling, or an " +
            "id changed in one place but not the other - the label is joined to nothing.",
            "Clicking the label does nothing, and a screen reader cannot say what the control is for.",
            "Make the label's for and the control's id exactly the same, letter for letter - or put the control inside the label, which " +
            "joins them without either.",
            """
            <label for="email">Email</label>
            <input type="email" id="email">
            """),

        GuideFor(["html-control-inside-control"], "A link or button inside another",
            "A link or a button is something to click, and HTML does not allow one inside another, where a click on the inner one could " +
            "mean either. For a link inside a link, or a button inside a button, the browser ends the outer one where the inner one " +
            "starts. A link and a button one inside the other are not allowed either, and what a click on them means is not clear.",
            "A click may not do what it was meant to, and the outer link or button may cover less of the page than was meant.",
            "Close the first link or button before the next one starts, so they sit side by side.",
            """
            <p><a href="news.html">News</a> and <a href="events.html">events</a></p>
            """),

        GuideFor(["html-list-item-outside-list"], "A list item outside a list",
            "<li> is an item of a list, and belongs directly inside a <ul> - a list with bullets - an <ol> - a numbered list - or a " +
            "<menu>. Outside one, the browser still draws a bullet beside it, but it is part of no list: screen readers do not say it is " +
            "an item, or how many items there are.",
            "Visitors using screen readers are not told it is a list, and styles written for the list do not reach it.",
            "Put the <li> elements inside a <ul> or an <ol>.",
            """
            <ul>
              <li>Bread</li>
              <li>Milk</li>
            </ul>
            """),

        GuideFor(["html-heading-level-skipped"], "A heading level skipped",
            "The headings <h1> to <h6> make an outline of the page: <h1> for its title, <h2> for its sections, <h3> for parts of a " +
            "section, and so on. Going from <h1> straight to <h3> leaves a gap in that outline. Many screen reader users move around a " +
            "page by its headings, and a skipped level makes it look as if a section is missing.",
            "The outline is harder to follow for anyone moving by headings - and a heading chosen for its size rather than its level is " +
            "better made that size with CSS.",
            "Use the next level down - an <h2> after an <h1> - and change its size with CSS if it looks too big.",
            """
            <h1>Recipes</h1>
            <h2>Breakfast</h2>
            <h3>Porridge</h3>
            """),

        GuideFor(["html-image-without-alt"], "An image with no alt text",
            "The alt attribute holds the words that stand for an image: a screen reader reads them out, and the browser shows them when " +
            "the image cannot be loaded. With no alt at all, a screen reader can only guess - many read out the image's file name instead.",
            "Visitors who cannot see the image are told nothing useful about it, or hear a file name such as IMG_2041.jpg.",
            "Add an alt attribute saying what the image shows, as you would to someone on the phone. For an image that is only " +
            "decoration, write alt=\"\", which tells screen readers to pass over it.",
            """
            <img src="team.jpg" alt="Our team of five at the summer fair">
            """),

        GuideFor(["html-control-without-label"], "A form control with no label",
            "Every text box, checkbox, drop-down list and other form control needs a label saying what it is for. The usual way is a " +
            "<label> joined to it: its for the same as the control's id, or the control inside it. Words written beside a control are not " +
            "joined to it, and a placeholder - the grey words in an empty box - disappears as soon as something is typed.",
            "A screen reader reaching the control cannot say what to type there, and once a placeholder has gone nobody can see what the " +
            "box was for.",
            "Add a <label> for the control - its for the same as the control's id - or put the control inside the <label>.",
            """
            <label for="name">Your name</label>
            <input type="text" id="name">
            """),

        GuideFor(["html-button-without-text"], "A button with no text",
            "A screen reader says a button's words so that whoever uses it knows what it does. A button with only an icon in it - an " +
            "image with no alt text, or an icon drawn with CSS - has no words to say, so all a screen reader can say is that it is a button.",
            "Visitors who cannot see the icon cannot tell what the button does - close, delete, search - without trying it.",
            "Give it words: text inside the button, alt text on its image, or an aria-label attribute saying what it does.",
            """
            <button type="submit">Search</button>
            """),

        GuideFor(["html-link-without-text"], "A link with no text",
            "A screen reader says a link's words so that whoever uses it knows where it goes, and a list of a page's links shows only " +
            "those words. A link with nothing in it - or only an image with no alt text - has nothing to say.",
            "Visitors using a screen reader cannot tell where the link goes, yet the keyboard still stops at it.",
            "Put words inside the link saying where it goes, give its image alt text saying the same, or add an aria-label attribute.",
            """
            <a href="contact.html">Contact us</a>
            """),

        GuideFor(["html-no-doctype"], "A page with no doctype",
            "<!DOCTYPE html> on the first line of a page tells the browser it is a page written today. Without it, browsers draw the " +
            "page in quirks mode, which copies the mistakes of browsers from the late 1990s so that pages made for them still look the " +
            "same: some lengths, colours, line heights and tables work differently from what CSS says.",
            "CSS written as CSS says can look wrong in quirks mode, and the same CSS looks different in a page that has the doctype.",
            "Put <!DOCTYPE html> on the very first line of the page, before <html>.",
            WholePage),

        GuideFor(["html-no-language"], "A page that does not say its language",
            "The lang attribute on <html> says which language the page is written in: lang=\"en\" for English, lang=\"fr\" for French. A " +
            "screen reader uses it to choose the voice and pronunciation to read the page with; without it, it reads the page in " +
            "whatever language it was set to, which may not be the page's. Browsers use it too, to offer a translation and to " +
            "hyphenate words.",
            "Read with another language's pronunciation, the page can be very hard to understand.",
            "Add lang to the <html> tag, with the code of the page's language: <html lang=\"en\">.",
            WholePage),

        GuideFor(["html-no-title"], "A page with no title",
            "The <title> in a page's <head> is its name: it is shown on the browser's tab, used as the name of a bookmark and in search " +
            "results, and it is the first thing a screen reader says when the page opens.",
            "With none, the tab shows the page's address, so it is hard to find among others, and a screen reader user is not told " +
            "which page they are on.",
            "Add a <title> inside the <head>, saying what the page is.",
            WholePage),

        GuideFor(["html-no-viewport"], "A page with no viewport meta tag",
            "Phone browsers came after most pages were written, so unless a page says otherwise they lay it out as if the screen were 980 " +
            "pixels wide, as a computer's is, and shrink the whole page to fit. <meta name=\"viewport\" content=\"width=device-width, " +
            "initial-scale=1\"> in the <head> says the page is made for the screen's own width.",
            "Without it, text on a phone comes out too small to read without zooming in, and @media rules for narrow screens never take " +
            "effect, as the page is always laid out 980 pixels wide.",
            "Add <meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"> inside the <head>.",
            WholePage),

        GuideFor([Web.SiteChecks.MissingFile], "A file that is not there",
            "A page names other files by their addresses - a stylesheet in <link href>, a script in <script src>, an image in <img src>, " +
            "another page in <a href> - and a stylesheet names images and fonts in url(). An address that is not a whole web address is " +
            "read from the folder of the file it is written in: css/style.css means the file style.css in the folder css beside the page. " +
            "When no file is there, the browser loads nothing for it.",
            "A missing stylesheet leaves the page unstyled, a missing script leaves it doing nothing, a missing image leaves a gap or a " +
            "broken-image mark, and a missing page leads to an error - with nothing on the page saying why.",
            "Check the address letter for letter against the file's name and the folders it is in - ../ goes up one folder - or move the " +
            "file to where the address says it is.",
            """
            <!-- index.html, beside a folder named css that holds style.css -->
            <link rel="stylesheet" href="css/style.css">
            """),

        GuideFor([Web.SiteChecks.CapitalsDiffer], "An address whose capitals differ from the file's name",
            "Windows treats Style.css and style.css as the same file name, so an address written with other capitals works on a Windows " +
            "computer. Many web servers run Linux, whose file names tell capitals apart, and there the address names a file that is not there.",
            "The page works when it is tried on your own computer, and breaks once it is put online.",
            "Write the address with exactly the capitals the file's name has - the finding gives the name as it is on disk - or rename " +
            "the file to match. Keeping every file name in lower case avoids it altogether.",
            """
            <!-- the file on disk is named logo.png, all in lower case -->
            <img src="images/logo.png" alt="Our logo">
            """),

        GuideFor([Web.SiteChecks.ClassUnused], "A class no page uses",
            "A rule whose selector needs a class - .card - styles only elements that have that class. When no element in the pages read " +
            "has it, the rule styles nothing: often the class was renamed in the HTML but not in the CSS, or the other way round, or the " +
            "element was taken out.",
            "A style that seems to do nothing is often this, and rules for classes nothing uses make a stylesheet harder to read.",
            "Check the spelling of the class in both the HTML and the CSS, or delete the rule if nothing needs it any more. A class added " +
            "by a script, or used by a page Axiom did not read, would make this finding wrong.",
            """
            /* index.html has <div class="card"> - the same name as here */
            .card {
              padding: 10px;
            }
            """),

        GuideFor([Web.SiteChecks.VariableNotDefined], "A custom property nothing defines",
            "A custom property keeps a value in one place - --brand-colour: navy - so that var(--brand-colour) can use it anywhere. The " +
            "name in var() must be exactly one that is defined, letter for letter and in the same capitals. When nothing defines the " +
            "name var() gives - it is misspelled, or its definition was taken out - a browser uses the fallback written after a comma " +
            "inside the var(), if there is one. If there is none, the property is treated as unset: it takes its parent's value, or " +
            "CSS's starting value for a property that is not passed down - and it still wins over every other rule's value for that " +
            "property, so they do not apply either.",
            "The style quietly goes, with no error shown, and the page falls back to a colour or size from somewhere else.",
            "Write the name in var() exactly as it is defined - when the finding names one defined that is all but the same, that is " +
            "usually the one meant - or define it, or give the var() a fallback after a comma.",
            """
            :root {
              --brand-colour: navy;
            }

            .title {
              color: var(--brand-colour);
            }
            """),

        GuideFor([Web.SiteChecks.ColourNearAVariable], "A colour all but the same as one the design keeps",
            "A site often keeps its colours in custom properties - --primary: #0066ff - so that every part of it uses exactly the " +
            "same ones. A colour written out by hand a step or two away from one of them - #0067ff - in a stylesheet that also uses " +
            "var(--primary) can be that colour copied or typed slightly wrong: each of its red, green and blue is within 2 of 255 of " +
            "the custom property's, too close for an eye to tell apart. It can also be a colour meant to differ, so check which was meant.",
            "If it was meant to be the same, the two drift apart: changing the custom property later changes every place that uses " +
            "var(), but not this one.",
            "If it was meant to be the design's colour, use var() with the custom property's name instead of writing the colour out, " +
            "so the two stay the same.",
            """
            :root {
              --primary: #0066ff;
            }

            .button {
              background-color: var(--primary);
            }
            """),

        GuideFor([Web.Rendering.DrawnPageChecks.WiderThanScreen], "A page wider than its screen",
            "A phone's screen is about 390 CSS pixels wide, and a tablet's 768. An element given a fixed width wider than that - " +
            "width: 900px - or pushed right past the edge makes the whole page wider than the screen, so the browser lets it scroll " +
            "sideways. Axiom drew the page at four sizes and found where it starts being too wide: the first element that reaches " +
            "past the right of the screen while the element it is in fits.",
            "Readers on a narrow screen have to scroll sideways to read each line, and can miss what is past the edge.",
            "Let the element shrink with the screen: give it a max-width in place of a fixed width, or a width in % or vw; let long " +
            "words and addresses wrap with overflow-wrap: anywhere; or change the layout below a width with a media query.",
            """
            .banner {
              max-width: 900px;
            }
            """),

        GuideFor([Web.Rendering.DrawnPageChecks.ControlOutOfReach], "A control no one can reach",
            "A page can be scrolled right and down, but never left of its start or above its top. A link, button or field placed " +
            "there - by a negative left, top or margin, or a transform - is drawn where no one can scroll to see or click it. A " +
            "skip link kept off the page until it is focused is meant to be there, so Axiom focuses each control it finds there and " +
            "leaves alone one that then comes into view.",
            "What the control does cannot be done with a mouse or a finger, and a keyboard user can still tab to it with nothing " +
            "on the screen showing where the focus went.",
            "Place it inside the page by taking away the negative position or margin - or, if it is meant to be hidden, hide it with " +
            "display: none or the hidden attribute, which also takes it out of the order Tab moves through.",
            """
            .menu-button {
              position: relative;
              left: 0;
            }
            """),

        GuideFor([Web.Rendering.DrawnPageChecks.TextCutOff], "Text its box cuts off",
            "An element with overflow: hidden draws nothing past its own edges. When its text is longer than it - a fixed width " +
            "with white-space: nowrap, or a fixed height with more lines than fit - the rest of the text is simply not drawn, with " +
            "nothing to show that anything is missing. Axiom measured where each line of the element's own text falls when drawn, " +
            "and found text past its edge.",
            "Readers see part of a name, a price or a sentence, and cannot tell that the rest is missing.",
            "Let the box grow with its text by taking away the fixed width or height, or using min-height - or, if the cut is " +
            "meant, show it with text-overflow: ellipsis, so that a … marks where the text stops.",
            """
            .product-name {
              width: 120px;
              white-space: nowrap;
              overflow: hidden;
              text-overflow: ellipsis;
            }
            """),

        GuideFor([Web.Rendering.DrawnPageChecks.ControlsOverlap], "Controls drawn over each other",
            "Two links, buttons or fields placed in the same spot - by position: absolute, negative margins or a transform - are " +
            "drawn one over the other. Where they meet, the one on top takes every click and tap, so the one under it cannot be " +
            "clicked there, and part of it is hidden. Axiom asked the drawn page which element is on top in the middle of where " +
            "the two meet.",
            "A click meant for one control does the other one's job, and the covered one may not be reachable at all.",
            "Give each its own space: lay them out with flex or grid and a gap, or change their positions so that their boxes no " +
            "longer meet.",
            """
            .actions {
              display: flex;
              gap: 8px;
            }
            """),

        GuideFor([Web.Rendering.DrawnPageChecks.ContrastTooLow], "Text too faint against what is drawn behind it",
            "WCAG - the guidelines for making web pages usable by everyone - measures how much text stands out from what is behind it " +
            "as a contrast ratio, from 1 to 1 for the same colour up to 21 to 1 for black on white. Ordinary text needs at least 4.5 " +
            "to 1, and large text - 24 pixels, or 18.66 pixels in bold - at least 3 to 1. Axiom drew the page and measured each piece " +
            "of text in the colour it is drawn in, against the colour drawn behind it: its own background, or the background of the " +
            "elements it sits in, seen through any see-through colours above it.",
            "Faint text is hard to read for many people - anyone with weaker sight, or reading a phone outside in sunlight - and some " +
            "cannot read it at all.",
            "Make the text darker or the background lighter, or the other way round, until the ratio reaches what WCAG asks - a " +
            "contrast checker shows the ratio as a colour is changed.",
            """
            .caption {
              color: #595959;
              background-color: #ffffff;
            }
            """),

        GuideFor([Web.Rendering.DrawnPageChecks.ImageNotDrawn], "An image the browser cannot draw",
            "An <img> names a picture file, and the browser reads the file to draw it. When the file is there but the browser " +
            "cannot read it as a picture - it was saved in a kind browsers do not draw, such as TIFF or HEIC, renamed to .png " +
            "without being converted, or cut short while it was copied - nothing is drawn but the browser's broken-image mark " +
            "and the image's alt text.",
            "Readers see an empty box or a broken-image mark where the picture should be.",
            "Open the file in a picture editor and save it again as PNG, JPEG, WebP, GIF or SVG, which every browser draws - then " +
            "name it with the extension of the kind it was saved as.",
            """
            <img src="team-photo.jpg" alt="The team at the open day">
            """),

        GuideFor([Web.Rendering.DrawnPageChecks.FocusNotVisible], "A control that does not show it has the focus",
            "Someone using the keyboard moves from control to control with the Tab key, and the control they are on - the one " +
            "with the focus - is the one Enter presses. Browsers draw a ring round it, the focus outline, unless the page's CSS " +
            "takes it away. Axiom pressed Tab through the drawn page and compared each control before and after it had the focus: " +
            "its outline, border, shadow and colours, and the pixels round it. Here nothing changed.",
            "Someone using the keyboard cannot see which control they are on, so they cannot tell what Enter will do.",
            "Draw a focus indicator in a :focus-visible rule - an outline, or a box-shadow - in a colour that stands out from the " +
            "page, or take away the CSS that removes the browser's own.",
            """
            .menu-link:focus-visible {
              outline: 2px solid #0050b3;
              outline-offset: 2px;
            }
            """),

        GuideFor([Web.Rendering.DrawnPageChecks.KeyboardTrap], "A control the keyboard cannot leave",
            "The Tab key moves the focus to the next control, and Shift+Tab to the one before. A script that answers the Tab key " +
            "by putting the focus back - with focus() when the control loses it, or by stopping the key with preventDefault() - " +
            "keeps it there. Axiom pressed Tab and the focus stayed on the same control. WCAG asks that the keyboard can always " +
            "move away from anything it can reach.",
            "Someone using the keyboard is stuck: nothing after this control on the page can be reached, and nothing can be done " +
            "but reload the page.",
            "Let the Tab key move on. A dialog may keep the focus inside itself while it is open, but it needs a way out with the " +
            "keyboard - a close button it can tab to, and Escape.",
            """
            <div role="dialog" aria-modal="true" aria-labelledby="dialog-title">
              <p id="dialog-title">Settings</p>
              <button type="button" onclick="closeDialog()">Close</button>
            </div>
            """),

        GuideFor([Web.Rendering.DrawnPageChecks.NoAccessibleName], "A control with nothing a screen reader can say",
            "A screen reader reads out each control by its role - button, link, text box - and its name, which the browser works " +
            "out from its text, its alt text, its label, or its aria-label, aria-labelledby or title. Axiom read the browser's own " +
            "accessibility tree of the drawn page - what a screen reader is given - and found an element with a role that needs a " +
            "name and no name at all.",
            "A screen reader says only \"button\" or \"link\", so someone who cannot see the page cannot tell what it does or where " +
            "it goes.",
            "Give it a name: text inside it, alt text on an image inside it, a <label> for a field, or aria-label when it shows " +
            "only an icon.",
            """
            <button type="button" aria-label="Close">
              <img src="close-icon.svg" alt="">
            </button>
            """),

        GuideFor(["html-aria-role-unknown"], "A role WAI-ARIA does not have",
            "The role attribute tells a screen reader what an element is when its tag does not say: role=\"alert\" makes a message " +
            "read out as soon as it appears. WAI-ARIA - the standard that defines roles - has a fixed list, spelled as it spells " +
            "them, and a few abstract roles, such as widget or landmark, that only describe the others and are not for pages. A " +
            "browser ignores a role that is not on the list.",
            "The element is read out as what its tag says, not as the role written - so a div meant as a button is read as plain " +
            "text.",
            "Spell the role as WAI-ARIA does - the nearest the finding names is usually the one meant - or use the HTML element " +
            "that already has the role: <button>, <nav>, <main>.",
            """
            <div role="alert">Your changes were saved.</div>
            """),

        GuideFor(["html-aria-attribute-unknown"], "An ARIA attribute WAI-ARIA does not have",
            "Attributes starting aria- tell a screen reader about an element: aria-label gives it a name, aria-expanded says " +
            "whether what it opens is open. WAI-ARIA defines each one and how it is spelled - aria-labelledby with two Ls, as in " +
            "British English. A browser ignores an aria- attribute that is not one of them, with no error shown.",
            "What the attribute was meant to tell a screen reader is never said.",
            "Spell the attribute as WAI-ARIA does - the nearest the finding names is usually the one meant.",
            """
            <span id="email-label">Email</span>
            <input type="email" aria-labelledby="email-label">
            """),

        GuideFor(["html-aria-points-to-nothing"], "An ARIA attribute naming an id no element has",
            "Some ARIA attributes name other elements by their id: aria-labelledby=\"price-label\" gives an element the name of " +
            "the text in the element whose id is price-label, and aria-describedby adds a description the same way. When no " +
            "element has that id, the attribute names nothing.",
            "The label or description it was for is never read out, and the element may be left with no name at all.",
            "Give the element meant the id the attribute names, or name the id it already has - spelled the same, as ids are " +
            "case-sensitive.",
            """
            <p id="password-hint">Use at least 8 characters.</p>
            <label for="password">Password</label>
            <input type="password" id="password" aria-describedby="password-hint">
            """),

        GuideFor(["html-aria-hidden-focusable"], "Something hidden from screen readers that the keyboard still reaches",
            "aria-hidden=\"true\" tells a screen reader that an element and everything in it is not there - for a decoration, an " +
            "icon beside its own words. But it does not take the element out of the order the Tab key moves through, so a link, " +
            "button or field inside it can still get the focus.",
            "Someone using a screen reader tabs onto a control it is told is not there, and hears nothing, or only its role.",
            "Put aria-hidden only round what cannot be focused - the icon itself, not the button holding it - or take the control " +
            "out of the Tab order with tabindex=\"-1\" when it really is a copy of another.",
            """
            <button type="button">
              <span aria-hidden="true">★</span> Add to favourites
            </button>
            """),

        GuideFor(["html-tabindex-positive"], "A tabindex above 0",
            "The Tab key moves through a page's controls in the order they are written. tabindex=\"0\" adds an element to that " +
            "order, where it is written, and tabindex=\"-1\" takes it out. A tabindex above 0 does something else: every element " +
            "with one comes first, in the order of their numbers, before everything else on the page.",
            "The keyboard jumps to that element first, whatever comes before it on the page, then back - an order no one looking " +
            "at the page would expect, which grows harder to keep right as the page changes.",
            "Use tabindex=\"0\", and put the element where it should come in the order by where it is written in the page.",
            """
            <div tabindex="0" role="region" aria-label="Exam results">
              <p>Scroll to see every result.</p>
            </div>
            """),

        GuideFor(["html-click-without-keyboard"], "Something only a mouse can use",
            "onclick runs when an element is clicked. On a <button> or a link, the keyboard can reach it with Tab and press it " +
            "with Enter, and that runs onclick too. A <div>, <span> or <img> is not a control: Tab never stops on it and Enter " +
            "never presses it, so its onclick runs only for a mouse or a finger.",
            "Someone using the keyboard - or a screen reader, or a switch - cannot do what it does at all.",
            "Use a <button type=\"button\"> for it, which the keyboard can reach and press with nothing more written, and style " +
            "it to look as it did.",
            """
            <button type="button" onclick="showMore()">Show more</button>
            """),

        GuideFor(["css-focus-outline-removed"], "A focus outline taken away with nothing in its place",
            "Browsers draw a ring - the focus outline - round the control the keyboard is on, so someone using Tab can see where " +
            "they are. outline: none in a :focus rule takes the ring away. That is often done because the ring also shows when a " +
            "control is clicked with a mouse; :focus-visible is for that - it applies only when the browser would show the focus, " +
            "as when the keyboard moved it.",
            "Someone using the keyboard cannot see which control they are on, so they cannot tell what Enter will do.",
            "Draw another indicator in the same rule - a box-shadow, a border or a background - or move the rule to " +
            ":focus:not(:focus-visible), so the outline goes only for a mouse.",
            """
            .menu-link:focus {
              outline: none;
              box-shadow: 0 0 0 3px #0050b3;
            }
            """),

        GuideFor([Web.SiteNavigation.Orphaned], "A page no page links to",
            "A site's pages are found by following links from one to another, starting from its first page - index.html. Axiom " +
            "read every page in the folder of the page checked, and the folders inside it, and found a page no other page links " +
            "to.",
            "No one finds the page unless they are given its address - so it is either forgotten, an old copy, or missing a link.",
            "Link to it from a page that leads to it - its own section's page, or the site's navigation - or take it out of the " +
            "site's folder if it is no longer meant to be there.",
            """
            <nav>
              <a href="index.html">Home</a>
              <a href="gallery.html">Gallery</a>
            </nav>
            """),

        GuideFor([Web.SiteNavigation.Unreachable], "A page the first page does not lead to",
            "Starting from the site's first page - index.html - and following its links, then their links, and so on, reaches " +
            "every page someone can find by clicking. Axiom did that and found a page other pages link to, but only pages that " +
            "are not reached from the first page either.",
            "Someone who starts at the site's first page can never click their way to it.",
            "Link to it, or to a page that links to it, from the first page or a page it leads to.",
            """
            <nav>
              <a href="index.html">Home</a>
              <a href="projects.html">Projects</a>
            </nav>
            """),

        GuideFor([Web.SiteNavigation.Deep], "A page many clicks from the first page",
            "Axiom counted the fewest clicks that reach each page from the site's first page, following its links. A page four " +
            "clicks deep or more is said - four is Axiom's own choice, not a measured cost; the \"three-click rule\" often quoted " +
            "for it is a rule of thumb, not a finding of research.",
            "Someone looking for the page has to guess right at every step, and the more steps there are the more give up.",
            "Link to it from a page nearer the first one - its section's page, or the site's navigation - if people need to find it.",
            """
            <nav>
              <a href="index.html">Home</a>
              <a href="timetable.html">Timetable</a>
            </nav>
            """),

        GuideFor([Web.SiteNavigation.MissingPart], "A link to a part of a page that is not there",
            "An address ending in # and a name - contact.html#opening-hours - goes to the element of that page whose id is the " +
            "name, and the browser scrolls to it. When the page has no element with that id, the browser opens the page at its " +
            "top instead.",
            "Readers land at the top of the page, not the part the link promised, and have to look for it.",
            "Give the element meant the id the link names, or change the link to name the id it has - spelled the same, as ids " +
            "are case-sensitive.",
            """
            <a href="#opening-hours">Opening hours</a>
            <section id="opening-hours">
              <p>Monday to Friday, 9 to 5.</p>
            </section>
            """),

        GuideFor([Web.SiteNavigation.GoesNowhere], "A link that goes nowhere",
            "href=\"#\" and href=\"javascript:void(0)\" are addresses that go nowhere, written for links whose click a script " +
            "handles. In a page that runs no script, nothing handles it: clicking it moves to the top of the page, or does nothing.",
            "Readers click and nothing happens - or they lose their place on the page.",
            "Give the link the address it should go to. If it is meant to do something on the page, not go somewhere, it is a " +
            "button: use a <button type=\"button\"> with the script that does it.",
            """
            <a href="timetable.html">Timetable</a>
            """),

        GuideFor([Web.SiteNavigation.FormGoesNowhere], "A form sent to a page that is not there",
            "A form's action names the page its answers are sent to when it is submitted, and a button's formaction does the same " +
            "for that button. When the action names a page of this site that is not there, submitting it ends on an error page.",
            "Whoever fills in the form loses what they typed and sees a page saying the file was not found.",
            "Name the page that is there - check the address letter for letter against the file's name and its folder - or make " +
            "the page the form is meant to go to.",
            """
            <form action="thanks.html" method="get">
              <label for="visitor-name">Name</label>
              <input type="text" id="visitor-name" name="visitor-name">
              <button type="submit">Send</button>
            </form>
            """),

        GuideFor([Web.SiteNavigation.NamedDifferently], "A page named differently in the site's navigation",
            "A site's navigation - its links inside <nav> - is how people learn its pages' names. Axiom read the navigation of " +
            "every page and found one page linked to with different words on different pages - Contact on one, Get in touch on " +
            "another - or the same words leading to different pages.",
            "Readers cannot tell whether two names are the same page, or why the same name took them somewhere else.",
            "Use one name for each page in every page's navigation - the same words, in the same order.",
            """
            <nav>
              <a href="index.html">Home</a>
              <a href="contact.html">Contact</a>
            </nav>
            """),

        GuideFor([Web.SiteNavigation.DeadEnd], "A page with no link out",
            "Most pages link back to the site's first page, or to the rest of the site, in their navigation. Axiom found a page, " +
            "other than the first, with no link out of it at all.",
            "Readers who arrive there - from a search, or a link someone sent - can only leave with the browser's Back button, " +
            "and cannot find the rest of the site.",
            "Add the site's navigation to the page, or at least a link to its first page.",
            """
            <p><a href="index.html">Back to the home page</a></p>
            """),

        GuideFor(["scss-variable-not-defined"], "A Sass variable used where none is seen",
            "A Sass variable - a name with a $ before it - holds a value to use again: $brand: #0066ff; and then color: $brand;. " +
            "Sass puts the value in place of each use as it compiles, so it has to see the variable where it is used: defined " +
            "above that line in the same stylesheet, as Sass reads from the top; in a block around it; or in a module the " +
            "stylesheet loads, reached through that module's namespace, as colors.$brand. A variable defined inside a block - a " +
            "rule's { } - is seen only inside that block. A name spelled other than as it was defined is another name, though a - " +
            "and an _ count as the same. In a mixin or a function, Sass looks for the name only when the line runs.",
            "Sass stops with \"Undefined variable.\" and makes no CSS from the stylesheet, so none of its styles reach the page.",
            "Spell the name as it is defined - the finding names the nearest one Sass sees there - define the variable above its " +
            "first use, or move it out of the block it is in to the top of the stylesheet, where every rule below sees it.",
            """
            $brand: #0066ff;
            $gap: 16px;

            .card {
              color: $brand;
              padding: $gap;
            }
            """),

        GuideFor(["scss-mixin-not-defined"], "A mixin included where none is seen",
            "A mixin is a set of declarations written once with @mixin and copied into a rule with @include. Sass copies it as it " +
            "compiles, so it must know the mixin when it reaches the @include: defined above it in the same stylesheet, or in a " +
            "module the stylesheet loads, reached through that module's namespace, as layout.center. A mixin defined below the " +
            "@include, or spelled other than as its @mixin spells it, is not one Sass knows there.",
            "Sass stops with \"Undefined mixin.\" and makes no CSS from the stylesheet.",
            "Spell the name in the @include as its @mixin does, and define the mixin above the first rule that includes it - or " +
            "load the stylesheet that defines it with @use, and include it through its namespace.",
            """
            @mixin rounded {
              border-radius: 8px;
            }

            .card {
              @include rounded;
            }
            """),

        GuideFor(["scss-extend-not-found"], "An @extend of a selector that is not there",
            "@extend asks Sass to give the rule it is in every style another selector has, by adding the rule's own selector " +
            "wherever that one is written. Sass looks for that selector in the stylesheet and in every stylesheet it loads; when " +
            "none has it - the name misspelled, or written only in a stylesheet that is not loaded - there is nothing to extend.",
            "Sass stops with \"The target selector was not found.\" and makes no CSS from the stylesheet.",
            "Write the selector as the rule it means writes it - the finding names the nearest one there is - or load the " +
            "stylesheet that has it. If the rule may really be missing, put !optional after the selector, and Sass lets the " +
            "@extend do nothing.",
            """
            %button-base {
              padding: 8px 16px;
              border-radius: 4px;
            }

            .save {
              @extend %button-base;
            }
            """),

        GuideFor(["scss-load-not-found"], "A stylesheet loaded that is not there",
            "@use, @forward and @import load another stylesheet by an address. Sass looks for it beside the stylesheet loading " +
            "it, under every name the address can mean: the name with .scss after it; the same with a _ before it - a partial, " +
            "which Sass compiles only through a stylesheet that loads it; the same with .sass and .css; and then the folder of " +
            "that name's _index.scss. Only when none is there does it look in the load paths its compiler is given, such as a " +
            "project's node_modules. An address misspelled, or pointing into the wrong folder, names no stylesheet.",
            "Sass stops with \"Can't find stylesheet to import.\" and makes no CSS from the stylesheet.",
            "Write the address as the file's path from the stylesheet loading it, without the _ and the extension - the finding " +
            "names a stylesheet whose name is near the one written, when there is one.",
            """
            @use "sass:math";

            .column {
              width: math.div(100%, 3);
            }
            """),

        GuideFor(["scss-load-ambiguous"], "Two stylesheets answering to one load",
            "Sass finds the stylesheet a @use loads by trying the address with .scss after it, and with a _ before it as well, " +
            "and with .sass in place of .scss. When two of those files are there - often a partial and a copy of it saved " +
            "without the _ - Sass cannot tell which one is meant, and does not guess.",
            "Sass stops with \"It's not clear which file to import.\" and makes no CSS from the stylesheet.",
            "Keep one of the two files - usually the partial, the one whose name starts with _ - and delete or rename the other; " +
            "or write the _ in the address, which only one of them answers to.",
            """
            @use "sass:color";

            .save {
              background: color.adjust(#0066ff, $lightness: -10%);
            }
            """),

        GuideFor(["scss-configured-not-default"], "A @use with (...) setting what it cannot",
            "A @use can give some of the module's variables values of the loading stylesheet's own: @use \"theme\" with ($brand: " +
            "red);. Sass lets it set only variables the module defines at its top with !default, which means: use this value " +
            "unless one has been given. A variable the module defines without !default, or does not define at all - a name " +
            "misspelled - cannot be set this way.",
            "Sass stops with \"This variable was not declared with !default in the @used module.\" and makes no CSS from the " +
            "stylesheet.",
            "Set only the variables the module defines with !default, spelled as it spells them. If the module is your own and " +
            "the variable is meant to be set from outside, put !default after its value in the module, as below.",
            """
            $brand: #0066ff !default;
            $radius: 4px !default;

            .button {
              background: $brand;
              border-radius: $radius;
            }
            """),

        GuideFor(["scss-unknown-property"], "A property CSS does not have, in a Sass stylesheet",
            "Sass does not check the names of properties: it writes each declaration into the CSS it makes as it was written - a " +
            "nested property, font: { family: serif; }, written out with its parts joined, as font-family. A browser then skips " +
            "a property CSS does not have - colour, widht - with no error shown, as if the line were not there.",
            "The style never appears, and neither Sass nor the browser says why.",
            "Spell the property as CSS does - the nearest property the finding names is usually the one meant.",
            """
            .banner {
              color: darkred;
              font: {
                family: Georgia, serif;
                weight: bold;
              }
            }
            """),
    ];
}
