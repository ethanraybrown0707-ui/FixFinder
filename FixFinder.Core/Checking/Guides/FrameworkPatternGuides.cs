using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// Guides for the checks of a front end's components - React's, Vue's and Angular's - and of Tailwind's classes, each explained
/// for someone new to them. What each mistake does is what the framework's own documentation, compiler or lint rule says of
/// it; GuideExampleTests reads every example with every check of its kind of file, and fails on anything found. A check that
/// reads an app's files together shows no example, as one file cannot show it.
/// </summary>
internal static class FrameworkPatternGuides
{
    private const string VueNotCompiled =
        "Vue's compiler turns a component into JavaScript before a browser draws it, and stops at this one, so the app is not " +
        "built - the build tool shows the compiler's message instead.";

    private const string AngularNotCompiled =
        "Angular's compiler reads every component's template while the app is built, and stops at this one, so the app is not " +
        "built - ng build and ng serve show the compiler's message instead.";

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        // ---- React ----

        GuideFor(["react-component-never-used"], "A component nothing draws",
            "A component is a function that gives back what to draw, and it is drawn only where another component writes its " +
            "tag or the file exports it for another file to. This one is neither: nothing in the file draws it, and nothing " +
            "else can. Most often it was replaced by another and left behind, or written to be drawn somewhere it never was.",
            "Nothing it draws is ever on the page, and the file is longer to read for it. When it was meant to be drawn, the " +
            "part of the page it draws is missing.",
            "Draw it where it was meant to be, with its tag, or export it if another file draws it - or delete it.",
            """
            function Badge({ label }) {
              return <span className="badge">{label}</span>;
            }

            export default function Profile({ name }) {
              return (
                <section>
                  <h2>{name}</h2>
                  <Badge label="Student" />
                </section>
              );
            }
            """),

        GuideFor(["react-prop-never-used"], "A prop the component never reads",
            "A component's props are what whoever draws it gives it, one name for each value - { title, onSave } in its brackets. " +
            "This one takes a prop by name and never reads it, so whatever the component is given for it changes nothing.",
            "A prop that is given and ignored looks as if it does something: whoever draws the component passes it - disabled, " +
            "a colour, a function to call on a click - and the component goes on as if it had not been given it.",
            "Use the prop where it was meant to make a difference, or take it out of the component's brackets and stop passing it.",
            """
            export default function SaveButton({ label, onSave }) {
              return <button onClick={onSave}>{label}</button>;
            }
            """),

        GuideFor(["react-state-never-read"], "State that is set and never read",
            "State - what useState gives back - is there to be drawn: the component reads its value and draws something from " +
            "it. This state's value is never read; only its set function is called.",
            "Every call of the set function draws the component again for a value nothing shows, and the value changes nothing " +
            "on the page - often the place it was meant to be shown was never written.",
            "Show the value where it was meant to be, or take the state out. A value kept between draws that nothing draws from " +
            "is kept in useRef, which does not draw the component again when it changes.",
            """
            import { useState } from "react";

            export default function Counter() {
              const [count, setCount] = useState(0);
              return <button onClick={() => setCount(count + 1)}>Clicked {count} times</button>;
            }
            """),

        GuideFor(["react-state-never-set"], "State that is never set",
            "useState gives back the value and a function to set it, and state is for a value that changes. This state's set " +
            "function is never called, so its value is always the one it started with.",
            "Nothing is wrong on the page, but the component keeps as state a value that never changes - or a change that was " +
            "meant to set it, on a click or when something loads, was never written.",
            "Set it where it is meant to change, or use the value as it is: a constant, or a prop.",
            """
            import { useState } from "react";

            export default function Toggle() {
              const [open, setOpen] = useState(false);
              return <button onClick={() => setOpen(!open)}>{open ? "Hide" : "Show"}</button>;
            }
            """),

        GuideFor(["react-context-value-made-each-draw"], "A context value made new on every draw",
            "A context's Provider hands its value to every component inside it that reads the context with useContext, and React " +
            "draws each of those again whenever the value changes - by being a different object, not by holding different things. " +
            "An object, an array or a function written in the value, or made in the component just before it, is a new one every " +
            "time the component is drawn.",
            "Every time the component with the Provider is drawn, every component reading the context is drawn again too, though " +
            "nothing in the value changed - React's documentation on useContext describes this under optimizing re-renders.",
            "Make the value with useMemo, and each function in it with useCallback, listing what it is made from, so it is the " +
            "same one until one of those changes.",
            """
            import { createContext, useMemo, useState } from "react";

            export const ThemeContext = createContext(null);

            export default function ThemeProvider({ children }) {
              const [dark, setDark] = useState(false);
              const theme = useMemo(() => ({ dark, setDark }), [dark]);
              return <ThemeContext.Provider value={theme}>{children}</ThemeContext.Provider>;
            }
            """),

        GuideFor(["react-dependency-made-each-draw"], "A hook's dependency made new on every draw",
            "useEffect, useMemo and useCallback are given a list of what they depend on, and React runs them again only when " +
            "something in it has changed since the last draw - compared as the same object, not as an object holding the same " +
            "things. An object, an array or a function made in the component is a new one every time it is drawn, so as a " +
            "dependency it has always changed.",
            "The effect runs after every draw, or the memo works its value out on every draw, as if it had no list at all - an " +
            "effect that fetches data fetches it again each time. eslint-plugin-react-hooks' exhaustive-deps rule reports it.",
            "Make it inside the effect or the memo that uses it, or outside the component when it uses nothing of it; or make " +
            "it with useMemo, or useCallback for a function, so it is the same one between draws.",
            """
            import { useEffect, useState } from "react";

            export default function Results({ query }) {
              const [rows, setRows] = useState([]);
              useEffect(() => {
                const options = { method: "GET" };
                fetch("/api/search?q=" + encodeURIComponent(query), options)
                  .then(response => response.json())
                  .then(setRows);
              }, [query]);
              return <p>{rows.length} results</p>;
            }
            """),

        GuideFor(["react-effect-sets-state-every-draw"], "An effect that sets state after every draw",
            "An effect given no list of what it depends on runs after every draw. Setting state draws the component again, so an " +
            "effect with no list that sets state to a new value each time runs again after the draw it caused, and sets it " +
            "again - with no end.",
            "The component is drawn over and over, and React warns \"Maximum update depth exceeded\", saying an effect sets state " +
            "and either has no list of dependencies or one that changes on every draw.",
            "Give the effect the list of what it depends on - [] to run once, when the component is first drawn - or work the " +
            "value out while drawing, in a variable of its own, rather than keeping it in state.",
            """
            import { useEffect, useState } from "react";

            export default function WindowWidth() {
              const [width, setWidth] = useState(0);
              useEffect(() => {
                setWidth(window.innerWidth);
              }, []);
              return <p>{width} pixels wide</p>;
            }
            """),

        GuideFor(["react-component-too-large"], "A very long component",
            "A component of more than 300 lines does many things at once - draws a whole page, keeps much state, fetches and " +
            "works things out. React's documentation says a component should ideally do one thing, and be split into smaller " +
            "ones as it grows. The 300 lines are Axiom's own line, not React's: React sets no length.",
            "Nothing goes wrong on the page because of its length, but a mistake in it is harder to find, every change to its " +
            "state draws all of it again, and none of its parts can be drawn anywhere else.",
            "Split it into components that each draw one part - a list, its items, a form - and give each what it needs as props.",
            ""),

        GuideFor(["react-component-written-twice"], "A component written twice",
            "Two components are written the same, line for line, but for their own names - their names, their props' and their " +
            "variables'. Most often one was copied from the other to draw something similar.",
            "A mistake put right in one stays in the other, and a change to how one looks has to be made twice - one is often " +
            "missed, and the two parts of the page stop looking alike.",
            "Keep one, and give it as a prop what the two would differ in - a title, a colour, what to do on a click - then draw " +
            "it in both places.",
            ""),

        GuideFor(["frontend-imports-in-a-circle"], "Files that import each other in a circle",
            "Each file of an app runs once, from its first line, the first time another imports it, and runs every file it " +
            "imports before its own code. When files import each other in a circle, one of them starts running before another it " +
            "imports has finished, so for a moment a value that file exports has not been set yet.",
            "A value used while the files are first run - a component given to memo or styled, a constant worked out from " +
            "another file's - is read before it is set, and the app stops with \"ReferenceError: Cannot access ... before " +
            "initialization\", or gets undefined. eslint-plugin-import's import/no-cycle rule reports the circle.",
            "Move what both files use into a file of its own that neither of them imports back, so the imports go one way.",
            ""),

        // ---- Vue ----

        GuideFor(["vue-element-not-closed"], "An element in a template never closed",
            "Every element in a Vue component's template is closed: by a closing tag of its name, <p>...</p>, or by ending its " +
            "tag with />, as a component's can be. A closing tag with another name - often one renamed in one place and not " +
            "the other - closes nothing, and the element open before it is left open.",
            VueNotCompiled,
            "Add the closing tag where the element should end, or give the closing tag the name of the element it closes.",
            """
            <template>
              <ul class="tasks">
                <li v-for="task in tasks" :key="task.id">{{ task.title }}</li>
              </ul>
            </template>

            <script setup>
            defineProps({ tasks: Array });
            </script>
            """),

        GuideFor(["vue-for-without-key"], "A v-for list with no key",
            "When v-for draws a list, Vue tells its items apart from one draw to the next - which was added, which taken away, " +
            "which moved - by each one's key, :key, a value different for every item that stays with it, such as its id. With " +
            "none, Vue reuses each element where it is and only changes what it shows.",
            "When the list is added to, sorted or filtered, what each element holds that the list does not - text typed into an " +
            "input, a component's own state - stays where it was and ends up with another item. Vue's documentation recommends " +
            "a key whenever possible, and eslint-plugin-vue's require-v-for-key rule reports one missing.",
            "Give the element with v-for a key from the item itself, such as its id. Its place in the list changes when items " +
            "are added, taken away or moved, so it does not stay with its item.",
            """
            <template>
              <ul>
                <li v-for="student in students" :key="student.id">{{ student.name }}</li>
              </ul>
            </template>

            <script setup>
            defineProps({ students: Array });
            </script>
            """),

        GuideFor(["vue-if-reads-for"], "A v-if that reads the v-for on its element",
            "When v-if and v-for are on one element, Vue 3 works the v-if out first, before the loop has started - so the v-if " +
            "cannot read the loop's variable. Vue's documentation says not to put them on one element.",
            "The variable is not there yet: Vue warns that the property \"was accessed during render but is not defined on " +
            "instance\", and reading anything from it stops the component with a TypeError, so the list is not drawn.",
            "Put the v-for on a <template> around the element, and the v-if on the element inside it - or work out the list to " +
            "draw first, in a computed property that filters it, and loop over that.",
            """
            <template>
              <ul>
                <template v-for="task in tasks" :key="task.id">
                  <li v-if="!task.done">{{ task.title }}</li>
                </template>
              </ul>
            </template>

            <script setup>
            defineProps({ tasks: Array });
            </script>
            """),

        GuideFor(["vue-prop-changed"], "A prop changed by the component given it",
            "A component's props are given to it by the component that draws it, and flow only one way, down: the component " +
            "given them reads them and never changes them. Vue's documentation calls this one-way data flow.",
            "Through this, in the Options API, Vue refuses the change - it warns, and the assignment stops with a TypeError, in " +
            "the built app too. In script setup the props are read-only while you develop, so Vue warns and leaves the prop as " +
            "it was; the built app makes the change, but only in this component - the parent still has its own value, and the " +
            "next time it changes it, the component's change is lost.",
            "Ask the parent to change it, by emitting an event it listens for - or, when the component only needs its own copy " +
            "to change, copy the prop into state of its own, with ref, and change that.",
            """
            <template>
              <button @click="emit('update:count', count + 1)">{{ count }}</button>
            </template>

            <script setup>
            defineProps({ count: Number });
            const emit = defineEmits(['update:count']);
            </script>
            """),

        GuideFor(["vue-data-not-a-function"], "A component's data written as an object",
            "In the Options API a component's data is a function that gives back a new object, data() { return { ... } }, so " +
            "every copy of the component drawn gets state of its own. Vue 2 let a root component's data be a plain object; Vue " +
            "3 does not.",
            "Vue 3 warns \"The data option must be a function. Plain object usage is no longer supported.\" and the component " +
            "is not drawn.",
            "Write data as a function that gives back the object: data() { return { ... } }.",
            """
            <template>
              <p>{{ greeting }}</p>
            </template>

            <script>
            export default {
              data() {
                return { greeting: 'Hello' };
              },
            };
            </script>
            """),

        GuideFor(["vue-component-not-used"], "A component imported and never drawn",
            "A component is imported or registered so the template can draw it with its tag. This one is never drawn: no tag " +
            "in the template names it. Most often it was replaced and left behind, or its tag was never written.",
            "It is built into the app for nothing, and when it was meant to be drawn, the part of the page it draws is missing. " +
            "eslint-plugin-vue's no-unused-components rule reports it.",
            "Draw it in the template with its tag where it was meant to be, or take out its import and its registration.",
            """
            <template>
              <section>
                <StudentCard v-for="student in students" :key="student.id" :student="student" />
              </section>
            </template>

            <script setup>
            import StudentCard from './StudentCard.vue';
            defineProps({ students: Array });
            </script>
            """),

        // ---- Angular ----

        GuideFor(["angular-file-not-there"], "A component's template or stylesheet that is not there",
            "An Angular component names the files that hold its template and its styles in its @Component decorator - " +
            "templateUrl and styleUrl - by addresses from the component's own file. One of those names a file that is not there: " +
            "it was renamed or moved, or the address is spelt differently.",
            AngularNotCompiled,
            "Give the address the file's name as it is, starting ./ from the component's folder - or write the template in the " +
            "decorator itself, with template: as this example does.",
            """
            import { Component } from '@angular/core';

            @Component({
              selector: 'app-greeting',
              template: '<p>Hello</p>',
            })
            export class GreetingComponent {}
            """),

        GuideFor(["angular-two-structural-directives"], "Two directives with a * on one element",
            "A directive written with a * - *ngIf, *ngFor - wraps its element in a template of its own, and an element can be " +
            "wrapped in only one. Angular says \"Can't have multiple template bindings on one element. Use only one attribute " +
            "prefixed with *\".",
            AngularNotCompiled,
            "Put one of them on an <ng-container> around the element, which adds nothing to the page - or use the built-in " +
            "@if and @for blocks, which nest.",
            """
            <ul>
              <ng-container *ngFor="let task of tasks">
                <li *ngIf="!task.done">{{ task.title }}</li>
              </ng-container>
            </ul>
            """),

        GuideFor(["angular-for-without-track"], "An @for loop with no track",
            "Angular's @for block draws a list, and tells its items apart from one draw to the next by what track gives - each " +
            "item's id, for one. Angular requires it: \"@for loop must have a \"track\" expression\".",
            AngularNotCompiled,
            "Add track and a value that is different for every item and stays with it, such as its id: @for (task of tasks; " +
            "track task.id). Use $index only for a list whose items are never added, taken away or moved.",
            """
            <ul>
              @for (task of tasks; track task.id) {
                <li>{{ task.title }}</li>
              }
            </ul>
            """),

        GuideFor(["angular-ngfor-in"], "*ngFor written with in",
            "*ngFor goes through a list with of, as JavaScript's for...of does: let task of tasks. Written with in, Angular reads " +
            "it as an input named ngForIn, which NgFor does not have, so NgFor does not take the element at all.",
            "Nothing is drawn for the list - not one item. In a standalone component Angular's compiler warns, NG8116, that a " +
            "structural directive ngForIn was used without a corresponding import; in a component an NgModule declares, it " +
            "says nothing, and the list is simply missing.",
            "Write of in place of in.",
            """
            <ul>
              <li *ngFor="let task of tasks">{{ task.title }}</li>
            </ul>
            """),

        GuideFor(["angular-name-not-in-component"], "A template using a name its component does not have",
            "A component's template can use what its class has - its properties and methods - and the variables the template " +
            "makes itself, with let, as or #. This name is neither: the class has no member of that name, often because it was " +
            "renamed in one place and not the other, or spelt differently.",
            "Angular's compiler checks the template against the class and stops with \"Property ... does not exist on type\" the " +
            "component's class, so the app is not built.",
            "Use the member's name as the class writes it, or add the member to the class.",
            ""),

        GuideFor(["angular-selector-used-twice"], "Two components given one selector",
            "A component's selector is the tag that draws it - app-header draws the component whose selector it is. Two " +
            "components are given the same one, so a tag of that name matches both.",
            "Where both are available to one template, Angular finds two components for one element, and its compiler stops with " +
            "error NG8023, \"Multiple components match node with tagname\" and the selector, so the app is not built.",
            "Give each component a selector of its own, and use the new one where that component is meant to be drawn.",
            ""),

        // ---- Tailwind ----

        GuideFor(["tailwind-classes-clash"], "Two Tailwind classes setting the same thing",
            "Each Tailwind class sets one thing - p-4 the padding, text-left the alignment. Two classes on one element that set " +
            "the same thing, for the same screen sizes and states, clash: the order they are written in the class attribute " +
            "does not decide which wins, the order of Tailwind's own stylesheet does.",
            "Only one of them has any effect, and which one is not the one written last - changing the order in the attribute " +
            "changes nothing. Tailwind CSS IntelliSense's cssConflict check, on unless it is switched off, reports it.",
            "Keep the one you mean and take out the other. For a different value at another size or state, write the prefix " +
            "on it - md:, hover: - so they no longer clash.",
            """
            <div class="p-4 md:p-8 text-left">Welcome</div>
            """),

        GuideFor(["tailwind-space-in-value"], "A space inside a Tailwind class's [ ]",
            "A Tailwind class can take a value of your own in square brackets - w-[320px], grid-cols-[1fr_2fr]. Classes in a " +
            "class attribute are separated by spaces, so a space inside the brackets splits the class in two, and neither half " +
            "is a class Tailwind makes.",
            "Tailwind makes no style for either half, so the element looks as if the class were not written.",
            "Write an underscore where the value has a space - Tailwind turns each into a space when it makes the class.",
            """
            <div class="grid grid-cols-[1fr_2fr] gap-4">Two columns</div>
            """),

        GuideFor(["tailwind-class-built-from-parts"], "A Tailwind class put together from parts",
            "Tailwind makes the style of each class it finds written in the project's files, reading them as plain text before " +
            "anything runs. A class put together while the app runs - a prefix joined to a value from a variable - is never " +
            "written whole anywhere, so Tailwind never finds it.",
            "Tailwind makes no style for the class, so the element is drawn without it. Tailwind's documentation on dynamic " +
            "class names says to write every class whole.",
            "Write each class in full and choose between them - from an object that maps each value to its whole class, or " +
            "with a ? : between two whole classes.",
            """
            <button class="bg-blue-500 text-white">Save</button>
            """),
    ];
}
