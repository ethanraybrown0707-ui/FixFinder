using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Pairs of programs that differ in one thing: one right, which the deep analyses once said something false of, and one
/// with the mistake they are there to find. The right one draws nothing, and the wrong one draws exactly what it should.
/// </summary>
/// <remarks>
/// The right ones are the shapes of code in Python's own library that the analyses were wrong about when every claim they
/// made on its 1,093 files was read against the code.
/// </remarks>
public class RightAndWrongTwinsTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>What the program is about, its file, its code, and what is found in it: each check, without "analysis-", and its line.</summary>
    public static TheoryData<string, string, string, string> Programs => new()
    {
        // A parameter given a value that nothing reads is said once: that the caller never sees it.
        { "a parameter reset for the caller", "counts.py", """
            def reset(clicks):
                clicks = 0


            clicks = 4
            reset(clicks)
            print(clicks)
            """, "parameter-change-lost@2" },

        // What is left over from a division is below what it was divided by, so the pair of a greatest common divisor always moves.
        { "a greatest common divisor", "divisor.py", """
            def greatest(first, second):
                while second != 0:
                    kept = second
                    second = first % second
                    first = kept
                return first
            """, "" },
        { "a greatest common divisor in JavaScript", "divisor.js", """
            function greatest(first, second) {
              while (second !== 0) {
                const kept = second;
                second = first % second;
                first = kept;
              }
              return first;
            }

            console.log(greatest(12, 18));
            """, "" },

        // The same question asked twice on one way through a function has the same answer.
        { "what one instanceof found, a second finds too, in JavaScript", "sounds.js", """
            class Cat { purr() { return "purr"; } }

            function sound(animal) {
              let cat = null;
              if (animal instanceof Cat) {
                cat = animal;
              }
              if (animal instanceof Cat) {
                return cat.purr();
              }
              return "";
            }

            console.log(sound(new Cat()));
            """, "" },
        { "what one instanceof found, a second finds too, in Java", "Sounds.java", """
            public class Sounds {
                static class Cat { String purr() { return "purr"; } }

                static String sound(Object animal) {
                    Cat cat = null;
                    if (animal instanceof Cat) {
                        cat = (Cat) animal;
                    }
                    if (animal instanceof Cat) {
                        return cat.purr();
                    }
                    return "";
                }

                public static void main(String[] args) {
                    System.out.println(sound(new Cat()));
                }
            }
            """, "" },
        { "what one is found, a second finds too, in C#", "Sounds.cs", """
            class Cat { public string Purr() => "purr"; }

            static class Sounds
            {
                static string Sound(object animal)
                {
                    Cat cat = null;
                    if (animal is Cat)
                    {
                        cat = (Cat)animal;
                    }
                    if (animal is Cat)
                    {
                        return cat.Purr();
                    }
                    return "";
                }

                static void Main() => System.Console.WriteLine(Sound(new Cat()));
            }
            """, "" },
        { "another kind asked about second", "sounds.js", """
            class Cat { purr() { return "purr"; } }
            class Dog { bark() { return "woof"; } }

            function sound(animal) {
              let cat = null;
              if (animal instanceof Cat) {
                cat = animal;
              }
              if (animal instanceof Dog) {
                return cat.purr();
              }
              return "";
            }

            console.log(sound(new Dog()));
            """, "null-used@10" },

        // A step that is one number, worked out before the loop, is not any number at all, as one passed in is.
        { "a step worked out before the loop", "turns.py", """
            def within(angle):
                turn = 2.5 * 2
                while angle >= turn:
                    angle -= turn
                return angle
            """, "" },
        { "a step passed in, which can be 0", "turns.py", """
            def within(angle, turn):
                while angle > 0:
                    angle -= turn
                return angle
            """, "loop-can-get-stuck@2" },

        // Inside a loop over a list, a count of that list taken before the loop is no longer 0.
        { "a share of the count of what a loop goes through", "share.py", """
            def shares(names):
                count = len(names)
                for name in names:
                    print(name, 100 / count)
            """, "" },
        { "the same share worked out after the loop", "share.py", """
            def shares(names):
                count = len(names)
                for name in names:
                    print(name)
                return 100 / count
            """, "division-by-zero@5" },

        // A function of the program's own that always raises never comes back to the line after the call.
        { "a helper that always raises", "users.py", """
            def refuse(name):
                raise KeyError(name)


            def initial(users, name):
                user = users.get(name)
                if user is None:
                    refuse(name)
                return user.first
            """, "" },
        { "a helper that raises only sometimes", "users.py", """
            def refuse(name):
                if name.startswith("_"):
                    raise KeyError(name)


            def initial(users, name):
                user = users.get(name)
                if user is None:
                    refuse(name)
                return user.first
            """, "null-used@10" },
        { "a test that fails itself", "test_users.py", """
            import unittest


            class UserTests(unittest.TestCase):
                def test_first(self):
                    user = self.find("ada")
                    if user is None:
                        self.fail("no ada")
                    self.assertEqual(user.first, "Ada")
            """, "" },
        { "a Java helper that always throws", "Users.java", """
            import java.util.Map;

            public class Users {
                private static void refuse(String name) {
                    throw new IllegalArgumentException(name);
                }

                static int length(Map<String, String> users, String name) {
                    String user = null;
                    if (users.containsKey(name)) user = "found";
                    if (user == null) refuse(name);
                    return user.length();
                }
            }
            """, "" },
        { "a Java helper that only prints", "Users.java", """
            import java.util.Map;

            public class Users {
                private static void refuse(String name) {
                    System.out.println("no " + name);
                }

                static int length(Map<String, String> users, String name) {
                    String user = null;
                    if (users.containsKey(name)) user = "found";
                    if (user == null) refuse(name);
                    return user.length();
                }
            }
            """, "null-used@12" },
        { "a JavaScript helper that always throws", "users.js", """
            function refuse(name) {
              throw new Error(name);
            }

            function initial(users, name) {
              let user = null;
              if (users.has(name)) user = users.get(name);
              if (user === null) refuse(name);
              return user.first;
            }

            console.log(initial(new Map(), "ada"));
            """, "" },

        // What a call does to a list reaches the variable that holds it, wherever in a statement the call is.
        { "a stack emptied by the pop a value comes from", "stack.py", """
            def last(items):
                stack = [items]
                while stack:
                    top = stack.pop()
                    if isinstance(top, list):
                        stack.extend(top)
                    else:
                        return top
                return None
            """, "" },
        { "a list taken from through a method kept by name", "stack.py", """
            def total(items):
                stack = [1]
                pop = stack.pop
                push = stack.append
                push(items)
                pop()
                pop()
                return 10 / (len(stack) + 1)
            """, "" },
        { "an average of a list just made", "average.py", """
            def average():
                marks = []
                return sum(marks) / len(marks)


            print(average())
            """, "division-by-zero@3" },

        // Facts that go together: a value is nothing only on the ways where a flag says not to use it.
        { "a list made only where a flag says", "collect.py", """
            def collect(rows, keep):
                kept = None
                if keep:
                    kept = []
                for row in rows:
                    if keep:
                        kept.append(row)
                return kept
            """, "" },
        { "a list made where another flag says", "collect.py", """
            def collect(rows, keep, wanted):
                kept = None
                if wanted:
                    kept = []
                for row in rows:
                    if keep:
                        kept.append(row)
                return kept
            """, "null-used@7" },
        { "a JavaScript list made only where a flag says", "collect.js", """
            function collect(rows, keep) {
              let kept = null;
              if (keep) kept = [];
              for (const row of rows) {
                if (keep) kept.push(row);
              }
              return kept;
            }

            console.log(collect([1, 2], true));
            """, "" },
        { "a JavaScript list made where another flag says", "collect.js", """
            function collect(rows, keep, wanted) {
              let kept = null;
              if (wanted) kept = [];
              for (const row of rows) {
                if (keep) kept.push(row);
              }
              return kept;
            }

            console.log(collect([1, 2], true, false));
            """, "null-used@5" },

        // A test that a value is of a type, or in a collection, says it is there.
        { "a value tested to be of a type", "shapes.py", """
            def width(shape=None):
                if shape is None:
                    print("no shape")
                if isinstance(shape, tuple):
                    return shape[0]
                return 0
            """, "" },
        { "a value tested for nothing and used all the same", "shapes.py", """
            def width(shape=None):
                if shape is None:
                    print("no shape")
                return shape[0]
            """, "null-used@4" },

        // A pattern that matches no text at all is found in any text; one that asks for a digit is not.
        { "a pattern that matches anything", "indent.py", """
            import re


            def indent(line):
                return re.match(r"\s*", line).end()
            """, "" },
        { "a pattern that asks for a digit", "indent.py", """
            import re


            def number(line):
                return re.match(r"\d+", line).end()
            """, "null-used@5" },

        // A finally block that changes what the function gives back runs before the caller has it, and after it was worked out.
        { "a lock let go of in finally", "locks.py", """
            import threading

            lock = threading.Lock()


            def add(totals, name):
                lock.acquire()
                try:
                    totals[name] = totals.get(name, 0) + 1
                    return totals[name]
                finally:
                    lock.release()
            """, "" },
        { "a lock let go of only when nothing fails", "locks.py", """
            import threading

            lock = threading.Lock()


            def add(work, name):
                lock.acquire()
                work(name)
                lock.release()
            """, "lock-not-released@7" },

        // Whether a name has a value after an error is a matter of which line failed, not of the try it is in.
        { "a name given its value before anything can fail", "read.py", """
            def read(path):
                try:
                    size = 0
                    with open(path) as file:
                        size = len(file.read())
                except OSError:
                    print("read", size)
                return size
            """, "" },
        { "a name given its value by the line that can fail", "read.py", """
            def read(path):
                try:
                    text = open(path).read()
                except OSError:
                    print("could not read it")
                return len(text)
            """, "unassigned-after-error@6" },
        { "a handler for text that cannot be written", "encode.py", """
            def encoded(text, kinds):
                try:
                    name = kinds.first
                    return text.encode(name)
                except UnicodeEncodeError:
                    return name
            """, "" },

        // A collection every pass goes through anew, or that the code uses as a dictionary, is not the same search again.
        { "text searched as each line comes", "lines.py", """
            def with_colon(lines):
                found = 0
                for line in lines:
                    if ":" in line:
                        found += 1
                return found
            """, "" },
        { "a dictionary known by its use", "prices.py", """
            def total(basket, prices):
                paid = 0
                for name in basket:
                    if name in prices:
                        paid += prices[name]
                return paid
            """, "" },
        { "a set known by its use", "seen.py", """
            def fresh(basket, seen, extra):
                seen.add(extra)
                return [name for name in basket if name] if any(name in seen for name in basket) else []


            def count(basket, seen, extra):
                seen.add(extra)
                found = 0
                for name in basket:
                    if name in seen:
                        found += 1
                return found
            """, "" },
        { "a set made from two others", "allowed.py", """
            VOWELS = set("aeiou")
            ALLOWED = VOWELS | {"y"}


            def count(word):
                allowed = ALLOWED
                found = 0
                for letter in word:
                    if letter in allowed:
                        found += 1
                return found
            """, "" },
        { "a search of a short text written into the code", "vowels.py", """
            VOWELS = "aeiou"


            def count(words, marks):
                extra = "y"
                found = 0
                for letter in words:
                    if letter in VOWELS or letter in extra:
                        found += 1
                    if letter in marks:
                        found += 1
                return found
            """, "repeated-search@10" },
        { "a search of a text that grows", "seen.py", """
            def count(words, given):
                known = "a"
                if given:
                    known = "a" + given
                found = 0
                for letter in words:
                    if letter in known:
                        found += 1
                return found
            """, "repeated-search@7" },
        { "a search on a few passes written into the code", "flags.py", """
            def given(names):
                found = 0
                for flag in ["-v", "-q"]:
                    if flag in names:
                        found += 1
                return found
            """, "" },
        { "a list given another name", "allowed.py", """
            def count(words):
                stop_words = ["the", "a"]
                skipped = stop_words
                found = 0
                for word in words:
                    if word in skipped:
                        found += 1
                return found
            """, "repeated-search@6" },

        // One value given to two targets is worked out once, and used where either is.
        { "a button kept under two names", "window.py", """
            class Window:
                def __init__(self, make):
                    self.button = button = make("Close")
            """, "" },
        { "a button kept nowhere", "window.py", """
            class Window:
                def show(self, make):
                    button = make("Close")
                    self.shown = True
            """, "value-never-read@3" },
        { "a list linked on through its last node", "nodes.py", """
            class Node:
                def __init__(self):
                    self.next = None


            def chain(length):
                first = node = Node()
                for _ in range(length):
                    node.next = node = Node()
                return first
            """, "" },

        // A value handed to a call that may do something with it is used by the function.
        { "paths handed from one step to the next", "steps.py", """
            def install(run, start):
                paths = start()
                paths = run(paths)
                run(None)
            """, "value-never-read@3" },
        { "a total nothing reads", "steps.py", """
            def spent(prices):
                total = 0
                for price in prices:
                    total += price
                return len(prices)
            """, "value-never-read@4" },

        // A number compared with a constant of the program's own is as far from 0 as the constant is.
        { "a divisor kept above a constant", "wait.py", """
            MINIMUM_WAIT = 5


            def share(work, wait):
                if wait < MINIMUM_WAIT:
                    raise ValueError(wait)
                return work / wait
            """, "" },
        { "a divisor kept above a constant that allows 0", "wait.py", """
            MINIMUM_WAIT = 0


            def share(work, wait):
                if wait < MINIMUM_WAIT:
                    raise ValueError(wait)
                return work / wait
            """, "division-by-zero@7" },
        { "a divisor the function around it has settled", "spread.py", """
            def spread(data):
                n = len(data)
                if not n:
                    raise ValueError("no data")

                def share(value):
                    return value / n

                return [share(value) for value in data]
            """, "" },

        // Text checked to be one of the program's own is not text typed by the user.
        { "a command chosen from a list", "run.py", """
            import subprocess

            ALLOWED = ["dir", "ver"]


            def run():
                command = input("Command: ")
                if command in ALLOWED:
                    subprocess.run(command, shell=True)


            run()
            """, "" },
        { "a command typed in", "run.py", """
            import subprocess


            def run():
                command = input("Command: ")
                subprocess.run(command, shell=True)


            run()
            """, "command-injection@6" },
    };

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task TheRightOneDrawsNothingAndTheWrongOneItsMistake(string about, string file, string code, string expected)
    {
        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n") + "\n");
        if (await ReadAsync(path) is not { } program) return;

        Assert.Empty(program.Problems);
        var findings = AbstractChecks.Run(program, new SourceText()).OrderBy(finding => finding.Span.Line).ToList();
        foreach (var finding in findings) output.WriteLine($"{about}: line {finding.Span.Line} {finding.CheckId} [{finding.Confidence}] {finding.Message}");

        Assert.Equal(expected, string.Join(", ", findings.Select(finding => $"{finding.CheckId["analysis-".Length..]}@{finding.Span.Line}").Distinct()));
    }

    /// <summary>What is said of a mistake: when it happens, without saying again what the message has just said, and what it fails with.</summary>
    public static TheoryData<string, string, string> Messages => new()
    {
        { "share.py", """
            def share(work, wait):
                if wait < 0:
                    raise ValueError(wait)
                return work / wait
            """, "`wait` is 0 when it is passed 0, so `work / wait` fails with ZeroDivisionError" },
        { "shapes.py", """
            def width(shape=None):
                if shape is None:
                    print("no shape")
                return shape[0]
            """, "On one way through the code `shape` is always None here - for example when it is left out - so `shape[0]` fails with TypeError" },
        { "shapes.py", """
            def width(shape):
                if shape is None:
                    print("no shape")
                return shape.width
            """, "On one way through the code `shape` is always None here - for example when it is passed None - so `shape.width` fails with AttributeError" },

        // The code under a case that is not chosen still runs where the case above it goes on into it.
        { "sizes.js", """
            function price(size) {
              let kind = 2;
              if (size > 3) {
                kind = 3;
              }
              switch (kind) {
                case 2:
                  size += 1;
                case 1:
                  size += 2;
              }
              return size;
            }

            console.log(price(3));
            """, "`kind` is never `1` here, so this case is never chosen" },
        { "users.py", """
            def warn(name):
                print("no", name)


            def initial(users, name):
                user = users.get(name)
                if user is None:
                    warn(name)
                return user.first
            """, "`user` can be None here, and then `user.first` fails with AttributeError" },
        { "names.py", """
            def count(words, names):
                found = 0
                for word in words:
                    if names.index(word) > 0:
                        found += 1
                return found
            """, "If `names` is a list, a tuple or a string, `names.index(word)` looks through it from the start on every pass of the loop that begins on line 3, " +
                 "so the work grows with both. Axiom cannot see what `names` is here" },

        // A JavaScript Set has no includes, so a Set is no way out of the search it is said to be.
        { "names.js", """
            function count(words, names) {
              let found = 0;
              for (const word of words) {
                if (names.includes(word)) found += 1;
              }
              return found;
            }

            console.log(count(["a"], ["a"]));
            """, "If `names` is an array or a string, `names.includes(word)` looks through it from the start on every pass of the loop that begins on line 3, " +
                 "so the work grows with both. Axiom cannot see what `names` is here" },
        { "read.py", """
            def read(path):
                try:
                    text = open(path).read()
                except OSError:
                    print("could not read it")
                return len(text)
            """, "`text` has no value here if line 3 fails: the except block on line 4 carries on without giving it one - and reading it raises UnboundLocalError" },
    };

    [Theory]
    [MemberData(nameof(Messages))]
    public async Task WhatIsSaidIsWhatHappens(string file, string code, string said)
    {
        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n") + "\n");
        if (await ReadAsync(path) is not { } program) return;

        Assert.Equal(said, Assert.Single(AbstractChecks.Run(program, new SourceText())).Message);
    }

    private static async Task<IrProgram?> ReadAsync(string path) => Path.GetExtension(path) switch
    {
        ".py" => PythonFrontend.FindInterpreter() is { } python ? await PythonFrontend.ReadAsync([path], python) : null,
        ".java" => JavaFrontend.FindTools() is { } tools ? await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java) : null,
        ".js" => await JavaScriptFrontend.ReadAsync([path]),
        ".cs" => await CSharpFrontend.ReadAsync([path]),
        _ => null,
    };
}
