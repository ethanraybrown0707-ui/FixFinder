using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;

namespace FixFinder.Tests;

/// <summary>
/// The ways a JavaScript program asks whether it has something - ?., typeof, instanceof, a function of its own, a value's own
/// truth - each with what is said of a value used after asking, and of one used without.
/// </summary>
/// <remarks>Reduced from the code of Vue and Excalidraw, where each was once taken for a mistake.</remarks>
public class JavaScriptAsksAboutNothingTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>What the code is, the code, and what is found in it: a check and the line.</summary>
    public static TheoryData<string, string, string[]> Asked => new()
    {
        { "a member read after ?. gave something", """
            function used(options) {
              return options?.isDragging && options.startInside;
            }
            function when(options, updates) {
              if (options?.point !== undefined) updates.point = options.point;
              return [updates, options?.offsets.size ? options.offsets : null];
            }
            function same(hit, current) {
              return hit.id === current?.elementId && current.mode === "inside";
            }
            function listed(contents) {
              return ["a", "b"].includes(contents?.type) && contents.elements;
            }
            function not(options) {
              if (!options?.size) return 0;
              return options.size;
            }
            console.log(used, when, same, listed, not);
            """, [] },
        { "a member read after ?. whatever it gave", """
            function wrong(options) {
              const size = options?.size;
              return size + options.count;
            }
            console.log(wrong);
            """, ["analysis-null-used@3"] },
        { "a kind asked for", """
            const isList = (value) => Array.isArray(value);
            function each(hook = null) {
              if (isList(hook)) hook.forEach((each) => each());
            }
            function inside(target = null) {
              return target instanceof Element && target.dataset.type;
            }
            function text(seed = null) {
              if (typeof seed !== "number") return "";
              return seed.toString();
            }
            function chosen(container = null, other) {
              return (isList(container) ? container : other).length;
            }
            function needed(element = null) {
              if (!needsUpdate(element)) return;
              console.log(element.id);
            }
            console.log(each, inside, text, chosen, needed);
            """, [] },
        { "a kind asked for that null is not", """
            function named(seed = null) {
              if (typeof seed === "undefined") return "";
              return seed.toString();
            }
            console.log(named);
            """, ["analysis-null-used@3"] },
        { "a loop over an object's names, none of them null's", """
            function find(registry, wanted) {
              for (const key in registry) {
                if (registry[key] === wanted) return key;
              }
              return registry == null ? "nowhere" : "";
            }
            console.log(find);
            """, [] },
        { "a variable set by an object's method, a class's, and a function handed on", """
            it("is set by a method", () => {
              let seen = null;
              const shape = { draw() { seen = 3; } };
              shape.draw();
              expect(seen.toFixed()).toBe("3");
            });
            it("is set in a class", () => {
              let seen = null;
              class Shape { draw() { seen = 3; } }
              new Shape().draw();
              expect(seen.toFixed()).toBe("3");
            });
            it("keeps the error", async () => {
              let captured = null;
              const app = createApp({
                setup() {
                  onErrorCaptured((e) => {
                    captured = e;
                    return false;
                  });
                },
              });
              await render(app);
              expect(captured.message).toBe("no");
            });
            """, [] },
        { "a variable no method sets", """
            it("is never set", () => {
              let seen = null;
              const shape = { draw() { return 3; } };
              shape.draw();
              expect(seen.toFixed()).toBe("3");
            });
            """, ["analysis-null-used@5"] },
        { "a method whose name a function called by it has", """
            const component = {
              setup() {
                const { count } = setup();
                return count;
              },
            };
            console.log(component);
            """, [] },
        { "a class's own method calling the one it takes the place of", """
            class Kept extends Array {
              push(item) {
                this.changed = true;
                return super.push(item);
              }
            }
            console.log(new Kept());
            """, [] },
        { "the values and and or give", """
            function shown(user, fallback) {
              const name = user && user.name;
              if (!name) return fallback || "nobody";
              return name;
            }
            function first(text) {
              if (text[0] === undefined) return "empty";
              return text[0];
            }
            console.log(shown, first, first(""));
            """, [] },
        { "null and undefined as cases of a switch", """
            function said(value) {
              switch (value) {
                case undefined:
                  return "undefined";
                case null:
                  return "null";
                default:
                  return "something";
              }
            }
            console.log(said(null));
            """, [] },
        { "a browser's reader, and a list gone through by map", """
            let done = 0;
            function read(files) {
              return files.map((file) => {
                const reader = new FileReader();
                reader.onload = () => { done += 1; };
                reader.readAsText(file);
                return file.name;
              });
            }
            console.log(read, done);
            """, [] },
        { "a function that asserts what it is handed", """
            function shown(user) {
              invariant(user);
              return user.name;
            }
            console.log(shown(null));
            """, [] },
        { "templates within templates, for await, and set as a name", """
            const set = (name) => name;
            const each = [1].map(set => set + 1);
            async function all(chunks) {
              const parts = [];
              for await (const chunk of chunks) parts.push(`<${chunk ? `{${chunk}}` : "}"}>`);
              return parts.join("");
            }
            console.log(set("a"), each, all);
            """, [] },
    };

    [Theory]
    [MemberData(nameof(Asked))]
    public async Task OnlyAValueUsedWithoutAskingIsSaidToBeNothing(string what, string code, string[] expected)
    {
        var path = Path.Combine(_temp.Path, "app.js");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n") + "\n");

        var program = await JavaScriptFrontend.ReadAsync([path]);

        Assert.NotNull(program);
        Assert.Empty(program.Problems);
        var said = AbstractChecks.Run(program, new SourceText()).Select(finding => $"{finding.CheckId}@{finding.Span.Line}").Order().ToList();
        Assert.True(expected.SequenceEqual(said), $"{what}: {string.Join(", ", said)}");
    }
}
