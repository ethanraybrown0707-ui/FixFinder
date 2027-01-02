using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>Guides for what following every value through a program proves or shows is possible.</summary>
internal static class AnalysisGuides
{
    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        GuideFor(["analysis-circular-import"], "Imports that go round in a circle",
            "Python runs a module's lines from its top the first time it is imported, and while it is part way through, the module is already there for other modules to import - holding only what its lines so far have defined. When two modules import each other, one of them asks the other for a name before the other has reached the line that defines it, and Python stops with ImportError. The file that is run is a module named __main__, so a module that imports it by its own name starts it again from its top. Python's message says it cannot import the name, and may add that the module is partially initialized, or that the file should be renamed if it has the name of a library; renaming it does not stop the imports going round.",
            "The program stops on its first lines, before it does anything it is for, every time it is run that way.",
            "Put what both modules need in a module of its own that imports neither of them, and import it from there in each - or move it into the module that uses it. Then no module imports the one that imported it, and the file that is run is imported by none of them.",
            """
            # settings.py - imports nothing of the program's
            TAX_RATE = 0.2

            # prices.py
            from settings import TAX_RATE

            # shop.py - the file that is run
            from prices import price_with_tax
            """),

        GuideFor(["analysis-division-by-zero"], "Dividing by something that can be zero",
            "Dividing splits something into equal parts, and there is no way to split something into zero parts - so Python gives up rather than answer. Axiom followed the values along one route through the code and found the number on the bottom of the division can be 0 by the time this line runs.",
            "Dividing by zero stops the program with an error, often only for the inputs nobody tried, like an empty list.",
            "Check the divisor first and decide what the answer should be when it is 0.",
            """
            if count == 0:
                return 0
            return total / count
            """),

        GuideFor(["analysis-null-used"], "Using something that can be None",
            "None is Python's way of saying there is nothing here - it is what a search gives back when it found no match. It has no attributes and no items, so asking it for one stops the program. Axiom found a route through the code where the value is still None when this line uses it.",
            "Reading an attribute of None, calling a method on it or taking an item from it stops the program with an error.",
            "Check for None before using it, or make sure every way through the code gives it a real value.",
            """
            found = re.match(pattern, text)
            if found is None:
                return ""
            return found.group(0)
            """),

        GuideFor(["analysis-type-mismatch"], "Combining values of the wrong types",
            "Some values just do not go together: you cannot add a number to a piece of text, or ask a number how long it is. Axiom followed the values through the code and found that at this line they are certainly of kinds that cannot be combined this way.",
            "Python stops with a TypeError as soon as the line runs.",
            "Convert one side first: str() to join a number to text, or int() to calculate with text.",
            """
            print("Age: " + str(age))
            """),

        GuideFor(["analysis-index-out-of-range"], "Asking for a position that does not exist",
            "Counting positions starts at 0, not 1, so a list of four things has positions 0, 1, 2 and 3 - there is no position 4. Axiom knows how long this list is at this point in the code, and the position being asked for is past its last one.",
            "Positions run from 0 to length - 1, so this stops the program with an IndexError.",
            "Use a position inside the list, such as -1 for the last item.",
            """
            points = [3, 5, 8]
            last = points[-1]
            """),

        GuideFor(["analysis-empty-collection"], "Taking an item from something empty",
            "pop() takes the last item off a list, and there has to be an item there to take. On the way through the code named here, the list has nothing in it when pop() runs, so there is nothing to take.",
            "pop() on an empty list stops the program with an IndexError.",
            "Check that it has items first.",
            """
            if stack:
                top = stack.pop()
            """),

        GuideFor(["analysis-not-a-number"], "Converting text that is not a number",
            "int() and float() turn text into a number, but only when the text looks like one - \"42\" works, \"forty-two\" does not. The text here can never look like a number, so the conversion always fails.",
            "The conversion stops the program with a ValueError.",
            "Convert text that holds digits, and check input with isdigit() or try/except before converting it.",
            """
            value = int("42")
            """),

        GuideFor(["analysis-never-true"], "A condition that can never be true",
            "An if runs its block only when its condition is true. Axiom followed the values to this point and found that, however the program gets here, the condition is false - so a block that runs only when it is true never runs.",
            "Whatever such a block was meant to handle is not handled.",
            "Check the comparison and which variable it tests; one of the two tests is usually the wrong way round.",
            """
            if mark > 100 or mark < 0:
                print("Out of range")
            """),

        GuideFor(["analysis-always-true"], "A condition that is always true",
            "A condition is meant to decide between two things. Here an earlier check has already made sure this one holds, so it is true every time and decides nothing.",
            "The check does nothing. It is harmless, but it usually means the logic is not quite what was intended.",
            "Use else instead of a test that can only be true, or remove the check.",
            """
            if mark >= 50:
                result = "pass"
            else:
                result = "fail"
            """),

        GuideFor(["analysis-loop-never-runs"], "A loop that never runs",
            "A loop checks its condition before its first pass. Here the condition is already false the very first time, so the loop's body is skipped completely.",
            "Whatever the loop was meant to do - count, total, search - never happens.",
            "Check the starting value and the comparison: often it should be < rather than >, or the variable should start somewhere else.",
            """
            n = 10
            while n > 0:
                n -= 1
            """),

        GuideFor(["analysis-loop-never-ends"], "A loop that never ends",
            "A loop keeps going until its condition becomes false. Nothing inside this loop changes anything the condition checks, so if the condition is true once, it stays true for ever.",
            "The program stops at this loop and never gets any further: it looks frozen until it is closed.",
            "Change what the condition tests inside the loop - count it down, read the next input into it - or leave the loop with break.",
            """
            n = 5
            while n > 0:
                print(n)
                n -= 1
            """),

        GuideFor(["analysis-assert-always-fails"], "An assert that always fails",
            "assert checks that something is true, and stops the program if it is not. Axiom followed the values to this line and found the condition is false every time it is reached - so the program always stops here.",
            "The program stops with an AssertionError here every time.",
            "Check the condition; if it describes what should be true, the code before it is setting the value wrongly.",
            """
            n = 10
            assert n > 5
            """),

        GuideFor(["analysis-contract-broken"], "A call that breaks what the function checks for",
            "Some functions start by checking what they have been given and refusing anything wrong by raising an error. This call gives the function something its own check refuses, so the error is certain.",
            "The function raises its error as soon as the call runs.",
            "Give the function an argument it accepts, or check the value before calling it.",
            """
            if x >= 0:
                print(root(x))
            """),

        GuideFor(["analysis-wrong-arguments"], "A call with the wrong arguments",
            "A function's def line lists the values it needs. This call gives it a different set - one missing, one too many, or one with a name the function does not have - so Python cannot match them up.",
            "Python stops with a TypeError when the call runs.",
            "Give exactly the arguments the definition lists, in order or by their names.",
            """
            def area(width, height):
                return width * height

            print(area(3, 4))
            """),

        GuideFor(["analysis-type-hint-broken"], "A value that does not match its type hint",
            "A type hint is a note saying what kind of value a function takes or gives back, like score: int. Python does not enforce the note, but here the value can never be the kind the note says.",
            "Python does not stop at a wrong hint, but the code that trusts the hint - or a type checker - will be wrong about it.",
            "Return or pass a value of the hinted type, or change the hint to say what really happens.",
            """
            def label(score: int) -> str:
                if score > 50:
                    return "pass"
                return "fail"
            """),

        GuideFor(["analysis-used-after-close"], "Using a file after it is closed",
            "A file has to be open to read from it or write to it. Leaving a with block closes the file automatically - and every way to this line has already closed it.",
            "Reading or writing a closed file stops the program with a ValueError.",
            "Use the file inside the with block, or open it again.",
            """
            with open(path) as handle:
                first = handle.readline()
            """),

        GuideFor(["analysis-lock-not-released"], "A lock that is not always released",
            "A lock lets only one thread at a time do something. Taking it with acquire() means giving it back with release(). On one way out of this function it is never given back, so every other thread that wants it waits for ever.",
            "Anything else that needs the lock waits for ever, so the program freezes.",
            "Use the lock in a with block, which always releases it.",
            """
            with lock:
                count += 1
            """),
        GuideFor(["analysis-lost-update"], "An update two threads can lose",
            "An update like count += 1 looks like one step, but the computer does it in three: read the value, add, write it back. If two threads do it at the same moment, both can read the same old value, and one of the additions is lost.",
            "The total comes out wrong - smaller than it should be - and differently each time, so the mistake is hard to reproduce.",
            "Hold a lock around the update, so only one thread does it at a time.",
            """
            with lock:
                counter += 1
            """),

        GuideFor(["analysis-lock-order"], "Locks taken in opposite orders",
            "Two threads each need the same two locks. One takes the first and then the second; the other takes them the other way round. If each gets its first lock at the same moment, each waits for the other's - for ever.",
            "The program freezes - a deadlock - and only sometimes, when the timing lines up.",
            "Always take the locks in the same order everywhere.",
            """
            with first_lock:
                with second_lock:
                    move(money)
            """),

        GuideFor(["analysis-lock-cycle"], "Locks taken round a circle",
            "Picture people round a table, each holding one fork and waiting for the fork of the person beside them. Nobody lets go, so nobody ever eats. Axiom found places in the program that take locks in an order that goes all the way round like that: each one holds a lock the next one is waiting for.",
            "The program freezes - a deadlock - and only when the threads' timing lines up, so it can pass every test and still hang.",
            "Give the locks one order and take them in that order everywhere - for example, always the lower-numbered one first.",
            """
            first, second = sorted([left, right], key=id)
            with first:
                with second:
                    eat()
            """),

        GuideFor(["analysis-lock-reacquired"], "A lock taken again by the thread holding it",
            "A Lock is like a key only one person can hold at a time. This thread already has the key, and then waits for it to be handed over - but the only one who could hand it over is the thread itself, so it waits for ever.",
            "The program hangs at this line whenever it gets here, with no error message.",
            "Use threading.RLock, which the thread holding it can take again, or arrange for the lock to be taken only once.",
            """
            self.lock = threading.RLock()
            """),

        GuideFor(["analysis-loop-can-get-stuck"], "A loop that can come back round with nothing changed",
            "A loop ends when its variables move far enough - lo and hi meeting, say. Here there is a situation where going round once leaves them exactly where they were, so the next time round is the same as the last, and so is every one after it. Axiom made sure that situation can really happen: it fits everything the loop's own code always keeps true.",
            "The program hangs - often only for particular inputs, such as a two-item list in a binary search.",
            "Make every way through the loop move its variables closer to the end - one past the middle, rather than onto it.",
            """
            while lo < hi:
                mid = (lo + hi) // 2
                if a[mid] < x:
                    lo = mid + 1
                else:
                    hi = mid
            """),

        GuideFor(["analysis-code-injection"], "Running what the user typed as code",
            "eval() treats the text it is given as a piece of Python and runs it. Here the text is whatever the person running the program typed - so they can type any Python at all, and it runs as if it were part of your program.",
            "Anything typed runs: it can read or delete files, or do anything else the program is allowed to.",
            "For a number use int() or float(); for a Python literal such as a list, ast.literal_eval().",
            """
            count = int(input("How many? "))
            """),

        GuideFor(["analysis-command-injection"], "Running a shell command built from what the user typed",
            "The shell reads a command as text, and some characters in it - like ; or | - mean 'and now run another command'. Building the command from what someone typed lets them add a command of their own.",
            "Whoever runs the program can make it run any command at all.",
            "Pass the command and its arguments as a list to subprocess.run, without shell=True.",
            """
            subprocess.run(["ls", folder])
            """),

        GuideFor(["analysis-sql-injection"], "SQL built from what the user typed",
            "A database reads the SQL it is given as instructions. Pasting what someone typed straight into those instructions means that if they type SQL, the database obeys it as if you had written it.",
            "Typing ' OR '1'='1 can show every row, and worse can change or delete data.",
            "Keep the SQL fixed and pass the values separately, with ? placeholders.",
            """
            connection.execute("SELECT * FROM orders WHERE customer = ?", (name,))
            """),

        GuideFor(["analysis-thread-started-twice"], "A thread started twice",
            "A Thread object is for one run of its work. Once start() has been called on it, it can never be started again - even after it has finished. Each new run needs a new Thread.",
            "The second start() stops the program with RuntimeError: threads can only be started once.",
            "Make a new Thread for each piece of work.",
            """
            for attempt in range(3):
                worker = threading.Thread(target=work)
                worker.start()
                worker.join()
            """),

        GuideFor(["analysis-join-before-start"], "Waiting for a thread that was never started",
            "join() means 'wait here until that thread has finished'. This thread has not been started yet, so there is nothing to wait for, and Python stops with an error.",
            "The program stops with RuntimeError: cannot join thread before it is started.",
            "Call start() before join().",
            """
            worker.start()
            worker.join()
            """),

        GuideFor(["analysis-finally-overrides"], "Leaving a finally block with return, break or continue",
            "The finally block always runs as the try block ends - even when it ended with an error. A return, break or continue in finally ends things right there, so an error the try raised is thrown away, and the try's own return value is replaced.",
            "Errors disappear without a trace, and a function returns something other than what its try block returned.",
            "Keep finally for cleaning up - closing, releasing - and return from the try block instead.",
            """
            try:
                return open(path).read()
            finally:
                print("done")
            """),

        GuideFor(["analysis-unassigned-after-error"], "A variable that may have no value after an error",
            "The variable is only given its value inside the try block. If the line that gives it fails, the program jumps straight to the except block - and the variable never gets a value at all, so reading it afterwards fails too.",
            "The program stops with UnboundLocalError - often hiding the error that caused it.",
            "Give the variable a value before the try, or in the except block, or leave the function in the except block.",
            """
            try:
                number = int(text)
            except ValueError:
                number = 0
            """),

        GuideFor(["analysis-resource-not-closed"], "A file that is never closed",
            "Opening a file is like borrowing it: it has to be given back by closing it. On this way out of the function nothing closes it, so it is left for Python to tidy up whenever it gets round to it - and until then the file stays open.",
            "Nothing closes the file on this way out, so it is left for Python to clean up: CPython closes it when the last reference goes, but other Pythons may keep it open, with what was written still unsaved, for as long as they like.",
            "Open it with with, which closes it however the function ends.",
            """
            with open(path) as handle:
                return handle.read()
            """),

        GuideFor(["analysis-changed-while-looping"], "A collection changed while a loop walks over it",
            "A for loop walks through a list one position at a time. Taking an item out moves everything after it back one place, so the loop steps over the item that moved into the gap - and here the change is made under another name for the same list, or inside a function the loop calls, where it is easy to miss.",
            "Items are missed without any error, or the loop stops with RuntimeError part-way through.",
            "Loop over a copy, made with list(), or collect what to change and change it after the loop.",
            """
            for mark in list(marks):
                if mark < 50:
                    drop(marks, mark)
            """),

        GuideFor(["analysis-read-before-join"], "Reading a result before the threads have finished",
            "Starting a thread is like asking someone to count a pile of coins while you get on with something else. Reading the total straight away gets whatever they have counted so far, not the final answer. join() is waiting for them to say they have finished.",
            "The program shows a value from part-way through - different on each run, and usually wrong.",
            "Read the result after join() has returned for every thread that changes it.",
            """
            worker.start()
            worker.join()
            print(total)
            """),

        GuideFor(["analysis-data-race"], "Shared data used without the lock that guards it",
            "A lock is like a talking stick: only whoever holds it may change the shared value. Here one thread holds the stick while it changes the value, but another changes it without the stick - so the stick stops nothing. A lock only helps if every piece of code that uses the value takes the same one - even code that only reads it.",
            "Changes can be lost and totals come out wrong - differently from one run to the next.",
            "Hold the same lock everywhere the data is used.",
            """
            with lock:
                total += 1
            """),

        GuideFor(["analysis-run-not-start"], "run() called instead of start()",
            "start() tells a thread to go and do its work alongside the rest of the program. run() is the work itself - calling it directly just does the work right here, the ordinary way, with no new thread at all.",
            "Nothing runs at the same time, so the program is slower than it should be and never actually uses the thread.",
            "Call start(), which runs the work on the new thread.",
            """
            worker = threading.Thread(target=work)
            worker.start()
            """),

        GuideFor(["analysis-list-front-in-loop"], "Taking from or adding to the front of a list in a loop",
            "A list keeps its items one after another from the very start, with no gaps. Taking out the first item leaves a gap at the front, so every other item moves along one place to fill it; putting an item in front means every item moves along one place to make room. Inside a loop that happens on every pass, so a list of ten thousand items means ten thousand moves each time round.",
            "It gives the right answer either way, and is quick while the list is short. A queue that grows to thousands of items - a breadth-first search of a big graph, say - makes it the slowest line in the program.",
            "Use a collections.deque for a list taken from at the front: popleft() takes the first item and appendleft puts one in " +
            "front, without moving the rest. A deque has no slices and prints as deque([...]), so check what else the program does with " +
            "the list first. If the loop only ever adds to the front and nothing reads the list until the loop is done, add to the end " +
            "instead and reverse the list once afterwards.",
            """
            from collections import deque

            queue = deque([start])
            while queue:
                node = queue.popleft()
                print(node)
            """),

        GuideFor(["analysis-sort-in-loop"], "Sorting the same list again on every pass of a loop",
            "sorted() makes a new list and sorts it every time it is called. Called inside a loop on a list the loop never changes, it sorts the same items into the same order on every pass, and throws the sorted list away until the next pass makes it again.",
            "It gives the right answer, and is quick while the list is short. With a long list and many passes, sorting it again each time is most of what the loop does.",
            "Sort the list once, before the loop, keep the sorted list in a name, and read that name inside the loop. If something inside the loop does change the list, sort it again only after that.",
            """
            ranked = sorted(scores)
            for name in names:
                print(name, ranked[-1])
            """),

        GuideFor(["analysis-connection-used-after-close"], "Using a connection after it is closed",
            "A database connection or a socket has to be open to use it. close() closes it - and so does the end of a with block, for a socket - and every way to this line has already closed it.",
            "Using a closed sqlite3 connection stops the program with sqlite3.ProgrammingError: Cannot operate on a closed database., and a closed socket with OSError.",
            "Do everything you need with it before closing it, or connect again.",
            """
            import sqlite3

            conn = sqlite3.connect("marks.db")
            tables = conn.execute("SELECT COUNT(*) FROM sqlite_master").fetchone()
            conn.close()
            print(tables)
            """),

        GuideFor(["analysis-connection-not-closed"], "A connection that is never closed",
            "A database connection or a socket holds on to something outside the program - the database file, or a connection over the network - until it is closed. On this way out of the function nothing closes it. with sqlite3.connect(...) does not either: its with block commits, and leaves the connection open.",
            "It stays open until Python gets round to tidying it up - CPython does when the last name for it goes, other Pythons may not - and until then it keeps hold of the file or the connection.",
            "Close it in a finally, or open it with contextlib.closing(sqlite3.connect(...)), which closes it however the function ends; " +
            "make a socket in a with statement, which closes it at the statement's end.",
            """
            import contextlib
            import sqlite3


            def count_tables(path):
                with contextlib.closing(sqlite3.connect(path)) as conn:
                    return conn.execute("SELECT COUNT(*) FROM sqlite_master").fetchone()[0]
            """),

        GuideFor(["analysis-used-before-connect"], "Sending on a socket before connecting it",
            "socket.socket() makes a socket that is not connected to anything. It has to be connected - s.connect((host, port)) - before anything can be sent on it or received from it.",
            "Sending or receiving on a socket that is not connected stops the program with OSError.",
            "Connect it first, or make it connected with socket.create_connection, given the host and port.",
            """
            import socket

            with socket.create_connection(("example.org", 80)) as connection:
                connection.sendall(b"HEAD / HTTP/1.0\r\n\r\n")
            """),

        GuideFor(["analysis-recursion-never-ends"], "A function that never stops calling itself",
            "A function that calls itself - recursion - needs a stopping point: a way through it that returns without calling itself again, and calls that get closer to it. This one has no such way: every way through it calls itself again, or calls a function that calls it back, so each call makes another.",
            "The calls never end: Python stops the program with RecursionError: maximum recursion depth exceeded, once a thousand calls are waiting.",
            "Give it a stopping point before the call, where it gives back an answer without calling itself, and make each call get " +
            "closer to it.",
            """
            def countdown(n):
                if n <= 0:
                    return 0
                print(n)
                return countdown(n - 1)
            """),

        GuideFor(["analysis-overwritten-before-read"], "A value worked out and then lost",
            "A variable holds one value at a time, so giving it a new value throws the old one away. Here the variable is given a value, and then - before any line reads it - given another, so the first value is never used. Most often the second line was meant for another variable, or the first value was meant to be used before it was replaced.",
            "Nothing stops: the program runs, but the work done for the first value is thrown away, and whatever was meant to happen with it does not.",
            "Use the first value before giving the variable another, give the second line a variable of its own, or take out the line whose value is never used.",
            """
            def area(width, height):
                result = width * height
                return result
            """),

        GuideFor(["analysis-value-never-read"], "A value nothing reads",
            "A variable is only useful when something reads it. Here the variable is given a value - or is only ever added to - but no line after it reads it before the function ends, so the work done for it changes nothing the function gives back or does. Most often the line that should use it uses another name, or the value was meant to be given back or shown.",
            "Nothing stops: the program runs, but whatever the value was worked out for does not happen - a total is added up and never given back, or a reduced price is worked out and the full one returned.",
            "Use the value where it was meant to be used - give it back, show it, or pass it on - or take out the line when it is not needed. When a call is kept only for what it does, call it without giving what it gives back a name.",
            """
            def discounted(price):
                reduced = price * 0.9
                return reduced
            """),

        GuideFor(["analysis-total-replaced-each-time"], "A total replaced each time round instead of added to",
            "A total starts at 0 and is meant to collect something from every time round a loop. Here the loop gives it a new value with = each time, without using the value it had, so each time round throws the last one away.",
            "After the loop it holds only what the last time round gave - for 3, 4 and 5 it is 5, not 12 - and 0 when the loop never runs.",
            "Add to it each time round with +=, so every time round counts.",
            """
            def order_total(prices):
                total = 0
                for price in prices:
                    total += price
                return total
            """),

        GuideFor(["analysis-inner-loop-shares-counter"], "An inner loop that counts with the outer loop's variable",
            "Two loops, one inside the other, are meant to count apart, but both use the same variable. The inner loop starts it again and leaves it wherever it stops, so the outer loop - or the lines after the inner loop - sees the inner loop's value, not its own.",
            "A counted outer loop carries on from where the inner loop stopped: for (i = 0; i < 3; i++) holding for (i = 0; i < 2; i++) runs its body once, not 3 times, and with i < 5 it never ends. In a loop over items, the lines after the inner loop read the inner loop's last value in place of the item.",
            "Give the inner loop a variable of its own - j for a counter, another name for an item - and use it inside the inner loop.",
            """
            def labels(rows):
                found = []
                for row in rows:
                    for part in row.split(","):
                        found.append(part)
                    print(row)
                return found
            """),

        GuideFor(["analysis-parameter-change-lost"], "A change to a parameter that the caller never sees",
            "A parameter holds a copy of what the caller passes. Giving it a new value inside the function changes only that copy, so when nothing in the function reads it afterwards, the change is lost as soon as the function returns.",
            "def swap(a, b) that gives a the value of b and b the value of a leaves the caller's variables as they were: x, y = 1, 2 then swap(x, y) still prints 1 2. text = text.strip() in a function that never gives text back leaves the caller's text with its spaces on.",
            "Give the new value back with return and assign it where the function is called.",
            """
            def tidy(text):
                return text.strip()


            name = tidy(" Ann ")
            """),

        GuideFor(["analysis-count-out-of-step"], "A count left out of step",
            "A class keeps a list and a number saying how many it holds. One method changes both - push puts an item in and adds 1 - but this one changes only one of them, so afterwards the number no longer says how many items there are.",
            "Whatever trusts the number - a size, a test for empty, a loop over that many items - is wrong after this method runs: three pushes and a pop say 3 items where there are 2.",
            "Change both in every method that changes either - take 1 off the count where an item is taken out - or work the count out from the list whenever it is asked for.",
            """
            def pop(self):
                top = self.items.pop()
                self.size -= 1
                return top
            """),

        GuideFor(["analysis-flag-never-set"], "A flag a loop never sets",
            "A flag such as found starts false, and a loop is meant to set it when it finds what it looks for. Here nothing in the loop - or anywhere after it - sets it, so it is still false when the if after the loop tests it.",
            "The test after the loop decides nothing: if found never runs its branch, and if not found always does, so the program says it did not find what is there.",
            "Set the flag where the loop finds what it looks for - inside the loop's if - or test what the loop worked out instead.",
            """
            found = False
            for mark in marks:
                if mark == wanted:
                    found = True
            if found:
                print("present")
            """),

        GuideFor(["analysis-parameter-ignored"], "A value passed in and never used",
            "A parameter holds the value the caller passes. Here the function gives the parameter a new value before any line reads the one it was passed, so whatever the caller passes is thrown away - the function works the same whatever it is given.",
            "Every caller gets the same answer whatever it passes: total_price(4, 3) gives 4, not 12. Often the line is a value for testing left in, or was meant for another variable.",
            "Take the line out, so the value passed is used - or, if a stand-in is wanted only sometimes, give it inside an if that reads the parameter first.",
            """
            def total_price(price, quantity):
                if quantity < 1:
                    quantity = 1
                return price * quantity
            """),
        GuideFor(["analysis-property-broken"], "An assert or contract that can fail",
            "An assert - or a contract such as icontract's @ensure - is a promise the code makes about its values at that point. Axiom worked through every way to it exactly, the way a proof does, and found inputs for which the promise does not hold. The finding gives them, so you can run the function with them and see for yourself.",
            "With those inputs the program stops with AssertionError, or the contract library's own error - and when Python runs with -O, asserts are left out, so the wrong value carries on unnoticed.",
            "Run it with the inputs the finding gives. Then decide which is wrong: the code, which should keep the promise for those inputs, or the promise, which claims more than the code does - and change that one, or refuse those inputs where it starts.",
            """
            def clamp(value, low, high):
                if low > high:
                    raise ValueError("low is above high")
                result = min(max(value, low), high)
                assert low <= result <= high
                return result
            """),

        GuideFor(["analysis-contract-impossible"], "Requirements no call can meet",
            "A requirement - icontract's @require, or deal's @pre - says what a function needs from whoever calls it. Axiom found that this function's requirements contradict each other: no values meet all of them at once.",
            "Every call breaks the contract, so the contract library refuses every call and the function never runs.",
            "Compare the requirements with each other - one is usually written the wrong way round, or names the wrong value - and keep only what it really needs.",
            """
            @icontract.require(lambda count: count > 0)
            @icontract.require(lambda count: count < 100)
            def take(count):
                return count
            """),

        GuideFor(["analysis-contract-strengthened"], "An override that asks more than the method it replaces",
            "Code written for a base class calls its methods knowing only what the base class's contracts ask. When a subclass overrides a method and asks for more - a stronger @require - code that keeps every rule of the base class can still give the override values it says it cannot take.",
            "Code that was right for the base class goes wrong when it is given a subclass object, because the override refuses the call - and in a class built on icontract.DBC, where the method overridden requires nothing, icontract raises TypeError as soon as the class is defined.",
            "Make the override ask no more than the method it overrides, and handle the extra values inside it - or, if it really cannot take them, it should not be a subclass that stands in for the base class.",
            """
            class Account:
                @icontract.require(lambda self, amount: amount > 0)
                def withdraw(self, amount):
                    return amount

            class Savings(Account):
                @icontract.require(lambda self, amount: amount > 0)
                def withdraw(self, amount):
                    return amount
            """),

        GuideFor(["analysis-contract-weakened"], "An override that promises less than the method it replaces",
            "Code written for a base class relies on what its methods promise - an @ensure about the result, say. When a subclass overrides a method with a weaker promise, it allows results the base class's promise rules out, so code relying on that promise can no longer count on it once it is given a subclass object.",
            "Code that was right for the base class can go wrong when it is given a subclass object, because a result it relied on is no longer promised.",
            "Make the override promise at least what the method it overrides promises, and make sure it keeps that promise.",
            """
            class Account:
                @icontract.ensure(lambda self, result: result >= 0)
                def fee(self, amount):
                    return abs(amount)

            class Premium(Account):
                @icontract.ensure(lambda self, result: result >= 0)
                def fee(self, amount):
                    return abs(amount) // 2
            """),

        GuideFor(["analysis-lock-released-twice"], "Releasing a lock that is not held",
            "A lock is taken with acquire() and given back with release(), once each. Here every way to this release() has already given the lock back, and nothing took it again, so there is nothing left to release.",
            "Python's threading raises RuntimeError - release unlocked lock for a Lock, cannot release un-acquired lock for an RLock - and the program stops there unless something catches it.",
            "Release the lock exactly once for each time it is taken - a with block does both for you.",
            """
            with lock:
                total += amount
            """),

        GuideFor(["analysis-override-breaks-call"], "An override the base class calls the wrong way",
            "A method in the base class calls another method on self, and a subclass replaces that method with one that takes different arguments. When the base class's method runs on a subclass object, self is that object, so the replacement is the one called - with the arguments written for the base class's version.",
            "Python stops with TypeError as soon as the base class's method runs on a subclass object, because the arguments do not fit the replacement.",
            "Give the replacement the same parameters as the method it replaces - an extra one can have a default value - or give it a name of its own, so it no longer replaces it.",
            """
            class Shape:
                def describe(self):
                    return "area " + str(self.area())

                def area(self):
                    return 0

            class Square(Shape):
                def __init__(self, side):
                    self.side = side

                def area(self):
                    return self.side * self.side
            """),

        GuideFor(["analysis-changed-before-refusing"], "Changing an object, then refusing the call",
            "This method changes one of the object's fields, and only afterwards checks whether the call was allowed, raising an error if not. The error says the call was refused - but by then the field has already been changed, and nothing puts it back.",
            "A caller that catches the error carries on with an object left half-changed - an amount already taken away, a count already moved - so what it does next works from a wrong value.",
            "Check first, then change: work the new value out in a local variable, test whether the call is allowed with it, and store it in the field only once the check has passed.",
            """
            def withdraw(self, amount):
                remaining = self.balance - amount
                if remaining < 0:
                    raise ValueError("not enough money")
                self.balance = remaining
            """),

        GuideFor(["analysis-caller-unchecked"], "A result most places check for None, not checked here",
            "Most places that call this function check whether it gave back None before using what it gave. Axiom counted them - the finding says how many - and this place uses the result without that check, so it goes wrong in exactly the case the others guard against.",
            "When the function does give back None, using the result here stops the program with AttributeError or TypeError - in a case the rest of the program knew could happen.",
            "Check the result here too, as the other places that call it do, and decide what this place should do when there is nothing.",
            """
            user = find_user(name)
            if user is None:
                return "unknown"
            return user.email
            """),
    ];

    /// <summary>What Go does when a program goes wrong, in Go's own words and code.</summary>
    public static IReadOnlyList<GuideEntry> Go { get; } =
    [
        GuideFor(["analysis-division-by-zero"], "Dividing by something that can be zero",
            "Dividing splits something into equal parts, and there is no way to split something into zero parts. Axiom followed the values along one route through the code and found the whole number being divided by can be 0 when this line runs.",
            "Dividing a whole number by zero panics with `integer divide by zero`, often only for the inputs nobody tried, like an empty slice.",
            "Check the divisor first and decide what the answer should be when it is 0.",
            """
            if count == 0 {
                return 0
            }
            return total / count
            """),

        GuideFor(["analysis-null-used"], "Reading something through a nil pointer",
            "A pointer holds the address of a value, and nil means it holds no address at all. On one route through the code this pointer is still nil when the line tries to read a field through it.",
            "Reading a field through a nil pointer panics with `invalid memory address or nil pointer dereference`. A nil slice or map is fine to measure, walk or read from; a pointer is not.",
            "Check for nil first, or give the pointer a value on every way through the code.",
            """
            if node == nil {
                return 0
            }
            return node.value
            """),

        GuideFor(["analysis-index-out-of-range"], "Asking for a position that does not exist",
            "Positions in a slice start at 0, so a slice of three things has positions 0, 1 and 2. Axiom knows how long this slice is here, and the position asked for is past its last one.",
            "Positions run from 0 to len(x)-1, so this panics with `index out of range`.",
            "Use a position inside the slice - its length less one for the last item.",
            """
            if len(points) > 0 {
                last := points[len(points)-1]
                fmt.Println(last)
            }
            """),

        GuideFor(["analysis-lock-not-released"], "A lock that is not always released",
            "A mutex lets one goroutine at a time into a part of the code: Lock() to go in, Unlock() to come out. On one way out of this function Unlock() is never reached - often because of a return in between - so everything waiting for the mutex waits for ever.",
            "Everything else that needs the lock waits for ever.",
            "Release it with defer, which runs on every way out of the function.",
            """
            c.mu.Lock()
            defer c.mu.Unlock()
            c.count += n
            """),

        GuideFor(["analysis-lost-update"], "An update two goroutines can lose",
            "count++ looks like one step, but the computer reads count, adds one and writes it back. If two goroutines do that at the same moment, both can read the same old value, and one of the additions disappears.",
            "Two goroutines can read the same old value, so one of the updates is lost.",
            "Hold a mutex around the update, or use sync/atomic.",
            """
            var mu sync.Mutex
            mu.Lock()
            count++
            mu.Unlock()
            """),

        GuideFor(["analysis-recursion-never-ends"], "A function that never stops calling itself",
            "A function that calls itself - recursion - needs a stopping point: a way through it that returns without calling itself again, and calls that get closer to it. This one has no such way: every way through it calls itself again, or calls a function that calls it back, so each call makes another.",
            "The calls never end: Go stops the program with fatal error: stack overflow.",
            "Give it a stopping point before the call, where it gives back an answer without calling itself, and make each call get " +
            "closer to it.",
            """
            func countdown(n int) int {
            	if n <= 0 {
            		return 0
            	}
            	fmt.Println(n)
            	return countdown(n - 1)
            }
            """),

        GuideFor(["analysis-integer-overflow"], "A sum too big for an int32",
            "An int32 holds whole numbers from -2,147,483,648 to 2,147,483,647. Arithmetic on int32s is worked out as an int32, so a result past those limits does not fit: Go wraps it round, starting again from the other end, and gives no error.",
            "The number is wrong, and nothing says so: days * 24 * 60 * 60 * 1000, with days an int32 of 365, gave 1471228928, not 31536000000 - and neither go vet nor go build said anything.",
            "Work it out as an int64 from its first number, turning that number into an int64 before multiplying - or make it an int, " +
            "which is 64 bits on a 64-bit computer.",
            """
            package main

            import "fmt"

            func main() {
                var days int32 = 365
                millis := int64(days) * 24 * 60 * 60 * 1000
                fmt.Println(millis)
            }
            """),

        GuideFor(["analysis-overwritten-before-read"], "A value worked out and then lost",
            "A variable holds one value at a time, so giving it a new value throws the old one away. Here the variable is given a value, and then - before any line reads it - given another, so the first value is never used. Most often the second line was meant for another variable, or the first value was meant to be used before it was replaced.",
            "Nothing stops: the program runs, but the work done for the first value is thrown away, and whatever was meant to happen with it does not.",
            "Use the first value before giving the variable another, give the second line a variable of its own, or take out the line whose value is never used.",
            """
            func area(width int, height int) int {
            	result := width * height
            	return result
            }
            """),

        GuideFor(["analysis-value-never-read"], "A value nothing reads",
            "A variable is only useful when something reads it. Here the variable is given a value - or is only ever added to - but no line after it reads it before the function ends, so the work done for it changes nothing the function gives back or does. Most often the line that should use it uses another name, or the value was meant to be given back or shown.",
            "Nothing stops: the program runs, but whatever the value was worked out for does not happen - a total is added up and never given back, or a reduced price is worked out and the full one returned.",
            "Use the value where it was meant to be used - give it back, show it, or pass it on - or take out the line when it is not needed. When a call is kept only for what it does, call it without giving what it gives back a name.",
            """
            func discounted(price float64) float64 {
            	reduced := price * 0.9
            	return reduced
            }
            """),

        GuideFor(["analysis-total-replaced-each-time"], "A total replaced each time round instead of added to",
            "A total starts at 0 and is meant to collect something from every time round a loop. Here the loop gives it a new value with = each time, without using the value it had, so each time round throws the last one away.",
            "After the loop it holds only what the last time round gave - for 3, 4 and 5 it is 5, not 12 - and 0 when the loop never runs.",
            "Add to it each time round with +=, so every time round counts.",
            """
            func orderTotal(prices []int) int {
            	total := 0
            	for _, price := range prices {
            		total += price
            	}
            	return total
            }
            """),

        GuideFor(["analysis-inner-loop-shares-counter"], "An inner loop that counts with the outer loop's variable",
            "Two loops, one inside the other, are meant to count apart, but both use the same variable. The inner loop starts it again and leaves it wherever it stops, so the outer loop - or the lines after the inner loop - sees the inner loop's value, not its own.",
            "A counted outer loop carries on from where the inner loop stopped: for (i = 0; i < 3; i++) holding for (i = 0; i < 2; i++) runs its body once, not 3 times, and with i < 5 it never ends. In a loop over items, the lines after the inner loop read the inner loop's last value in place of the item.",
            "Give the inner loop a variable of its own - j for a counter, another name for an item - and use it inside the inner loop.",
            """
            func pairs(count int) int {
            	total := 0
            	for i := 0; i < count; i++ {
            		for j := 0; j < count; j++ {
            			total++
            		}
            	}
            	return total
            }
            """),

        GuideFor(["analysis-declaration-hides-outer"], "A variable declared again inside a block",
            "A line inside a block declares a variable with the name of one outside it, so it makes a new variable instead of giving the outer one a value. The new one is gone when the block ends, and the lines after the block read the outer one, which never changed.",
            "total := total + price inside a loop makes a new total each time round, worked out from the outer total, which stays 0: given 3, 4 and 5 the loop prints 3, 4 and 5, and the line after it prints 0, not 12.",
            "Give the outer variable its value with = in place of := on the line inside the block; when := also declares a new name there, declare that name first with var.",
            """
            func sum(prices []int) int {
            	total := 0
            	for _, price := range prices {
            		total = total + price
            	}
            	return total
            }
            """),

        GuideFor(["analysis-parameter-change-lost"], "A change to a parameter that the caller never sees",
            "A parameter holds a copy of what the caller passes. Giving it a new value inside the function changes only that copy, so when nothing in the function reads it afterwards, the change is lost as soon as the function returns.",
            "A function that gives its int parameter a new value changes only its own copy: the caller's variable still holds what it held before the call.",
            "Give the new value back with return and assign it where the function is called, or take a pointer and set what it points to.",
            """
            func reset(count *int) {
            	*count = 0
            }
            """),

        GuideFor(["analysis-count-out-of-step"], "A count left out of step",
            "A class keeps a list and a number saying how many it holds. One method changes both - push puts an item in and adds 1 - but this one changes only one of them, so afterwards the number no longer says how many items there are.",
            "Whatever trusts the number - a size, a test for empty, a loop over that many items - is wrong after this method runs: three pushes and a pop say 3 items where there are 2.",
            "Change both in every method that changes either - take 1 off the count where an item is taken out - or work the count out from the list whenever it is asked for.",
            """
            func (stack *Stack) Pop() int {
                top := stack.items[len(stack.items)-1]
                stack.items = stack.items[:len(stack.items)-1]
                stack.size--
                return top
            }
            """),

        GuideFor(["analysis-flag-never-set"], "A flag a loop never sets",
            "A flag such as found starts false, and a loop is meant to set it when it finds what it looks for. Here nothing in the loop - or anywhere after it - sets it, so it is still false when the if after the loop tests it.",
            "The test after the loop decides nothing: if found never runs its branch, and if not found always does, so the program says it did not find what is there.",
            "Set the flag where the loop finds what it looks for - inside the loop's if - or test what the loop worked out instead.",
            """
            found := false
            for _, mark := range marks {
                if mark == wanted {
                    found = true
                }
            }
            if found {
                fmt.Println("present")
            }
            """),

        GuideFor(["analysis-parameter-ignored"], "A value passed in and never used",
            "A parameter holds the value the caller passes. Here the function gives the parameter a new value before any line reads the one it was passed, so whatever the caller passes is thrown away - the function works the same whatever it is given.",
            "Every caller gets the same answer whatever it passes: total_price(4, 3) gives 4, not 12. Often the line is a value for testing left in, or was meant for another variable.",
            "Take the line out, so the value passed is used - or, if a stand-in is wanted only sometimes, give it inside an if that reads the parameter first.",
            """
            func totalPrice(price int, quantity int) int {
                if quantity < 1 {
                    quantity = 1
                }
                return price * quantity
            }
            """),
        GuideFor(["analysis-lock-released-twice"], "Unlocking a mutex that is not locked",
            "A sync.Mutex is locked with Lock() and unlocked with Unlock(), once each. Here every way to this Unlock() has already unlocked it, and nothing locked it again, so there is nothing left to unlock.",
            "Go stops the whole program with fatal error: sync: unlock of unlocked mutex (RUnlock of unlocked RWMutex for a read lock) - a fatal error, which recover cannot catch.",
            "Unlock exactly once for each Lock() - writing defer with Unlock() straight after Lock() makes sure of it.",
            """
            mu.Lock()
            defer mu.Unlock()
            total += amount
            """),
    ];

    /// <summary>What JavaScript does when a program goes wrong, in JavaScript's own words and code.</summary>
    public static IReadOnlyList<GuideEntry> JavaScript { get; } =
    [
        GuideFor(["efficiency-repeated-calls"], "Working out the same answer again and again",
            "A function that calls itself twice - fib(n - 1) + fib(n - 2) - calls itself again from each of those calls, and so on down, and most of those calls are of numbers it has already worked out: the same answer is worked out over and over, and the calls grow faster than the number does.",
            "It gives the right answer, but each step up in the number multiplies the calls, so a number only a little bigger takes far longer - long enough, soon, that the program seems to hang.",
            "Keep each answer the first time it is worked out, and give that back when the same number comes again: a Map made once, outside the function, that the function looks in first. That is right only for a function that gives back the same answer for the same number every time and changes nothing else.",
            """
            const kept = new Map();

            function fib(n) {
                if (kept.has(n)) return kept.get(n);
                const answer = n < 2 ? n : fib(n - 1) + fib(n - 2);
                kept.set(n, answer);
                return answer;
            }
            """),

        GuideFor(["analysis-circular-import"], "Requires that go round in a circle",
            "Node runs a module's top level the first time it is required, and while it is part way through, the module is already there for others to require - handing over its exports object as it stands, holding only what its lines so far have put in it. When two modules require each other, one of them gets the other's exports before the other has exported what it needs. A const that takes a name out of them - const { TAX_RATE } = require(\"./shop\") - holds undefined from then on; a const that keeps the whole object sees what is put in it later, unless the module replaces it with module.exports = ..., which leaves the object it kept behind. The file that is run is never started again. Node says only Accessing non-existent property, as a warning, and the program goes on - printing NaN, or failing later with is not a function.",
            "Nothing stops the program, so it gives a wrong answer - NaN, undefined - or fails somewhere far from the require that caused it.",
            "Put what both modules need in a module of its own that requires neither of them, and require it from there in each - or move it into the module that uses it, or require the other module inside the function that needs it, which runs once both have finished.",
            """
            // settings.js - requires nothing of the program's
            module.exports = { TAX_RATE: 0.2 };

            // prices.js
            const { TAX_RATE } = require("./settings");

            // shop.js - the file that is run
            const { priceWithTax } = require("./prices");
            """),

        GuideFor(["analysis-null-used"], "Using something that is null or undefined",
            "null and undefined both mean 'no value'. On one route through the code this value is still null or undefined when the line asks it for one of its parts - and a no-value has no parts. It happens with a variable declared without a value, a search that found nothing, or a field that is only sometimes set.",
            "Reading a property of null or undefined stops the program with a TypeError.",
            "Check it first, or reach it with ?. so the whole chain gives undefined instead of failing.",
            """
            const found = people.find((p) => p.id === id);
            if (!found) {
              return '';
            }
            return found.name;
            """),

        GuideFor(["analysis-loop-never-ends"], "A loop that never ends",
            "A loop keeps going until its condition becomes false. Nothing inside this loop changes anything the condition checks, so if the condition is true once, it stays true for ever.",
            "The program hangs, using the processor and answering nothing.",
            "Change the value the condition reads inside the loop, or break out of it.",
            """
            let left = items.length;
            while (left > 0) {
              left -= 1;
            }
            """),

        GuideFor(["analysis-recursion-never-ends"], "A function that never stops calling itself",
            "A function that calls itself - recursion - needs a stopping point: a way through it that returns without calling itself again, and calls that get closer to it. This one has no such way: every way through it calls itself again, or calls a function that calls it back, so each call makes another.",
            "The calls never end: Node.js stops the program with RangeError: Maximum call stack size exceeded.",
            "Give it a stopping point before the call, where it gives back an answer without calling itself, and make each call get " +
            "closer to it.",
            """
            function countdown(n) {
              if (n <= 0) {
                return 0;
              }
              console.log(n);
              return countdown(n - 1);
            }
            """),

        GuideFor(["analysis-overwritten-before-read"], "A value worked out and then lost",
            "A variable holds one value at a time, so giving it a new value throws the old one away. Here the variable is given a value, and then - before any line reads it - given another, so the first value is never used. Most often the second line was meant for another variable, or the first value was meant to be used before it was replaced.",
            "Nothing stops: the program runs, but the work done for the first value is thrown away, and whatever was meant to happen with it does not.",
            "Use the first value before giving the variable another, give the second line a variable of its own, or take out the line whose value is never used.",
            """
            function area(width, height) {
              const result = width * height;
              return result;
            }
            """),

        GuideFor(["analysis-value-never-read"], "A value nothing reads",
            "A variable is only useful when something reads it. Here the variable is given a value - or is only ever added to - but no line after it reads it before the function ends, so the work done for it changes nothing the function gives back or does. Most often the line that should use it uses another name, or the value was meant to be given back or shown.",
            "Nothing stops: the program runs, but whatever the value was worked out for does not happen - a total is added up and never given back, or a reduced price is worked out and the full one returned.",
            "Use the value where it was meant to be used - give it back, show it, or pass it on - or take out the line when it is not needed. When a call is kept only for what it does, call it without giving what it gives back a name.",
            """
            function discounted(price) {
                const reduced = price * 0.9;
                return reduced;
            }
            """),

        GuideFor(["analysis-total-replaced-each-time"], "A total replaced each time round instead of added to",
            "A total starts at 0 and is meant to collect something from every time round a loop. Here the loop gives it a new value with = each time, without using the value it had, so each time round throws the last one away.",
            "After the loop it holds only what the last time round gave - for 3, 4 and 5 it is 5, not 12 - and 0 when the loop never runs.",
            "Add to it each time round with +=, so every time round counts.",
            """
            function orderTotal(prices) {
                let total = 0;
                for (const price of prices) {
                    total += price;
                }
                return total;
            }
            """),

        GuideFor(["analysis-inner-loop-shares-counter"], "An inner loop that counts with the outer loop's variable",
            "Two loops, one inside the other, are meant to count apart, but both use the same variable. The inner loop starts it again and leaves it wherever it stops, so the outer loop - or the lines after the inner loop - sees the inner loop's value, not its own.",
            "A counted outer loop carries on from where the inner loop stopped: for (i = 0; i < 3; i++) holding for (i = 0; i < 2; i++) runs its body once, not 3 times, and with i < 5 it never ends. In a loop over items, the lines after the inner loop read the inner loop's last value in place of the item.",
            "Give the inner loop a variable of its own - j for a counter, another name for an item - and use it inside the inner loop.",
            """
            function pairs(count) {
                let total = 0;
                for (var i = 0; i < count; i++) {
                    for (var j = 0; j < count; j++) {
                        total++;
                    }
                }
                return total;
            }
            """),

        GuideFor(["analysis-declaration-hides-outer"], "A variable declared again inside a block",
            "A line inside a block declares a variable with the name of one outside it, so it makes a new variable instead of giving the outer one a value. The new one is gone when the block ends, and the lines after the block read the outer one, which never changed.",
            "let total = 0 before a loop and let total = ... inside it are two variables, so the one read after the loop is still 0. When the inner declaration reads its own name - let total = total + price - the line throws ReferenceError: Cannot access 'total' before initialization.",
            "Take let or const off the line inside the block, so it gives the outer variable its value.",
            """
            function sum(prices) {
                let total = 0;
                for (const price of prices) {
                    total = total + price;
                }
                return total;
            }
            """),

        GuideFor(["analysis-parameter-change-lost"], "A change to a parameter that the caller never sees",
            "A parameter holds a copy of what the caller passes. Giving it a new value inside the function changes only that copy, so when nothing in the function reads it afterwards, the change is lost as soon as the function returns.",
            "A function that gives its parameter a new value changes only its own copy: let clicks = 4; reset(clicks) still leaves clicks at 4.",
            "Give the new value back with return and assign it where the function is called.",
            """
            function reset(count) {
                return 0;
            }

            let clicks = reset(4);
            """),

        GuideFor(["analysis-count-out-of-step"], "A count left out of step",
            "A class keeps a list and a number saying how many it holds. One method changes both - push puts an item in and adds 1 - but this one changes only one of them, so afterwards the number no longer says how many items there are.",
            "Whatever trusts the number - a size, a test for empty, a loop over that many items - is wrong after this method runs: three pushes and a pop say 3 items where there are 2.",
            "Change both in every method that changes either - take 1 off the count where an item is taken out - or work the count out from the list whenever it is asked for.",
            """
            pop() {
              if (this.items.length > 0) {
                this.size -= 1;
              }
              return this.items.pop();
            }
            """),

        GuideFor(["analysis-flag-never-set"], "A flag a loop never sets",
            "A flag such as found starts false, and a loop is meant to set it when it finds what it looks for. Here nothing in the loop - or anywhere after it - sets it, so it is still false when the if after the loop tests it.",
            "The test after the loop decides nothing: if found never runs its branch, and if not found always does, so the program says it did not find what is there.",
            "Set the flag where the loop finds what it looks for - inside the loop's if - or test what the loop worked out instead.",
            """
            let found = false;
            for (const mark of marks) {
              if (mark === wanted) {
                found = true;
              }
            }
            if (found) {
              console.log("present");
            }
            """),

        GuideFor(["analysis-parameter-ignored"], "A value passed in and never used",
            "A parameter holds the value the caller passes. Here the function gives the parameter a new value before any line reads the one it was passed, so whatever the caller passes is thrown away - the function works the same whatever it is given.",
            "Every caller gets the same answer whatever it passes: total_price(4, 3) gives 4, not 12. Often the line is a value for testing left in, or was meant for another variable.",
            "Take the line out, so the value passed is used - or, if a stand-in is wanted only sometimes, give it inside an if that reads the parameter first.",
            """
            function totalPrice(price, quantity) {
              if (quantity < 1) {
                quantity = 1;
              }
              return price * quantity;
            }
            """),
        GuideFor(["analysis-property-broken"], "An assertion that can fail",
            "console.assert - or Node's assert - states something the code promises about its values at that point. Axiom worked through every way to it exactly, the way a proof does, and found inputs for which it does not hold. The finding gives them, so you can call the function with them and see for yourself.",
            "console.assert only prints \"Assertion failed\" and the program carries on with the wrong value; Node's assert throws AssertionError and stops it.",
            "Run it with the inputs the finding gives. Then decide which is wrong: the code, which should keep the promise for those inputs, or the promise, which claims more than the code does - and change that one, or refuse those inputs where it starts.",
            """
            function clamp(value, low, high) {
                if (low > high) throw new RangeError("low is above high");
                const result = Math.min(Math.max(value, low), high);
                console.assert(low <= result && result <= high);
                return result;
            }
            """),

        GuideFor(["analysis-changed-before-refusing"], "Changing an object, then refusing the call",
            "This method changes one of the object's fields, and only afterwards checks whether the call was allowed, throwing an error if not. The error says the call was refused - but by then the field has already been changed, and nothing puts it back.",
            "A caller that catches the error carries on with an object left half-changed - an amount already taken away, a count already moved - so what it does next works from a wrong value.",
            "Check first, then change: work the new value out in a local variable, test whether the call is allowed with it, and store it in the field only once the check has passed.",
            """
            withdraw(amount) {
                const remaining = this.balance - amount;
                if (remaining < 0) throw new Error("not enough money");
                this.balance = remaining;
            }
            """),

        GuideFor(["analysis-caller-unchecked"], "A result most places check for null, not checked here",
            "Most places that call this function check whether it gave back null or undefined before using what it gave. Axiom counted them - the finding says how many - and this place uses the result without that check, so it goes wrong in exactly the case the others guard against.",
            "When the function does give back null or undefined, using the result here throws TypeError - in a case the rest of the program knew could happen.",
            "Check the result here too, as the other places that call it do, and decide what this place should do when there is nothing.",
            """
            const user = findUser(name);
            if (user === null) return "unknown";
            return user.email;
            """),
    ];

    /// <summary>What C and C++ do when a program goes wrong, and what the memory checks find.</summary>
    public static IReadOnlyList<GuideEntry> Native { get; } =
    [
        GuideFor(["analysis-division-by-zero"], "Dividing by something that can be zero",
            "Dividing splits something into equal parts, and there is no way to split something into zero parts. Axiom followed the values along one route through the code and found the whole number being divided by can be 0 when this line runs.",
            "Dividing a whole number by zero is undefined behaviour: an Intel or AMD processor stops the program with a floating point exception, and an Arm one, as in a newer Mac, gives 0 and carries on with that wrong answer.",
            "Check the divisor first and decide what the answer should be when it is 0.",
            """
            if (count == 0) {
                return 0;
            }
            return total / count;
            """),

        GuideFor(["analysis-null-used"], "Going through a pointer that can be NULL",
            "A pointer holds the address of some memory, and NULL means it holds none. malloc gives back NULL when there is no memory to give, and a pointer set only on some branches may still be NULL. On one route through the code, this one is NULL here.",
            "Reading or writing through a null pointer is undefined behaviour: it usually stops the program with a segmentation fault.",
            "Check what you were given before using it.",
            """
            int *numbers = malloc(count * sizeof(int));
            if (numbers == NULL) {
                return 1;
            }
            numbers[0] = 1;
            """),

        GuideFor(["analysis-index-out-of-range"], "Asking for a position that does not exist",
            "An array of three places has positions 0, 1 and 2. Axiom knows this array's size here, and the position asked for is past the end - and C does not stop you: it just reads or writes whatever memory lies beyond.",
            "C does not check positions, so this reads or writes memory that belongs to something else - undefined behaviour, and often a crash or a security hole.",
            "Use a position inside the array, such as size - 1 for the last item.",
            """
            int marks[3] = {1, 2, 3};
            int last = marks[2];
            """),

        GuideFor(["analysis-use-after-free"], "Memory used after it is freed",
            "free gives memory back so it can be reused. Afterwards the pointer still holds the old address, but the memory is not yours any more - and this line uses it anyway.",
            "The memory may already belong to something else, so this reads or writes whatever is there now: undefined behaviour, and a common security hole.",
            "Take what you need before freeing, and set the pointer to NULL afterwards.",
            """
            struct node *next = n->next;
            free(n);
            n = next;
            """),

        GuideFor(["analysis-double-free"], "Memory freed twice",
            "Each block of memory from malloc has to be given back with free exactly once. This line frees memory that has already been freed.",
            "Freeing memory twice corrupts what the allocator keeps about it: the program usually stops, and it can be exploited.",
            "Free once, and set the pointer to NULL so a second free does nothing.",
            """
            free(buffer);
            buffer = NULL;
            """),

        GuideFor(["analysis-memory-leak"], "Memory nobody frees",
            "Memory from malloc stays yours until you give it back with free. This function gets some, then finishes without freeing it, returning it or storing it anywhere - so nothing can ever free it.",
            "The program keeps hold of memory it can never use again; in something long-running it grows until it stops.",
            "Free it before every way out of the function, or return it so the caller can.",
            """
            int *numbers = malloc(count * sizeof(int));
            /* ... */
            free(numbers);
            """),

        GuideFor(["analysis-dangling-pointer"], "The address of something that is about to go",
            "A function's own variables only exist while it runs. Giving back the address of one of them is like giving someone the address of a room that is about to be knocked down: by the time they get there, something else is in its place.",
            "Whatever is written through that address later lands on memory that is now something else's: undefined behaviour.",
            "Ask for memory that outlives the function, or let the caller pass memory in.",
            """
            int *counter(void)
            {
                int *count = malloc(sizeof(int));
                *count = 0;
                return count;
            }
            """),

        GuideFor(["analysis-uninitialised-read"], "A value read before it is given one",
            "A variable declared inside a C function does not start at 0 - it starts with whatever was left in that memory. Nothing has been stored in this one on any way to this line, so its value is leftover junk.",
            "The value is whatever happened to be in that memory, so the program does something different each time it runs.",
            "Give it a value where it is declared.",
            """
            int total = 0;
            printf("%d\n", total);
            """),

        GuideFor(["analysis-integer-overflow"], "A sum too big for an int",
            "An int holds whole numbers from -2,147,483,648 to 2,147,483,647. Arithmetic on ints is worked out as an int, so a result past those limits does not fit. Storing it in a long long afterwards does not help, as it was worked out as an int first.",
            "C and C++ leave what happens then undefined, and nothing says so: days * 24 * 60 * 60 * 1000, with days 365, gave 1471228928 built with gcc, not 31536000000, with no warning.",
            "Make the arithmetic a long long from its first number - (long long) before it, or LL after a number written out - so every " +
            "step after it is worked out as a long long. A long is not enough on Windows, where it is 32 bits, like an int.",
            """
            int days = 365;
            long long millis = (long long) days * 24 * 60 * 60 * 1000;
            printf("%lld\n", millis);
            """),

        GuideFor(["analysis-overwritten-before-read"], "A value worked out and then lost",
            "A variable holds one value at a time, so giving it a new value throws the old one away. Here the variable is given a value, and then - before any line reads it - given another, so the first value is never used. Most often the second line was meant for another variable, or the first value was meant to be used before it was replaced.",
            "Nothing stops: the program runs, but the work done for the first value is thrown away, and whatever was meant to happen with it does not.",
            "Use the first value before giving the variable another, give the second line a variable of its own, or take out the line whose value is never used.",
            """
            int area(int width, int height) {
                int result = width * height;
                return result;
            }
            """),

        GuideFor(["analysis-value-never-read"], "A value nothing reads",
            "A variable is only useful when something reads it. Here the variable is given a value - or is only ever added to - but no line after it reads it before the function ends, so the work done for it changes nothing the function gives back or does. Most often the line that should use it uses another name, or the value was meant to be given back or shown.",
            "Nothing stops: the program runs, but whatever the value was worked out for does not happen - a total is added up and never given back, or a reduced price is worked out and the full one returned.",
            "Use the value where it was meant to be used - give it back, show it, or pass it on - or take out the line when it is not needed. When a call is kept only for what it does, call it without giving what it gives back a name.",
            """
            double discounted(double price) {
                double reduced = price * 0.9;
                return reduced;
            }
            """),

        GuideFor(["analysis-total-replaced-each-time"], "A total replaced each time round instead of added to",
            "A total starts at 0 and is meant to collect something from every time round a loop. Here the loop gives it a new value with = each time, without using the value it had, so each time round throws the last one away.",
            "After the loop it holds only what the last time round gave - for 3, 4 and 5 it is 5, not 12 - and 0 when the loop never runs.",
            "Add to it each time round with +=, so every time round counts.",
            """
            int order_total(const int *prices, int count) {
                int total = 0;
                for (int i = 0; i < count; i++) {
                    total += prices[i];
                }
                return total;
            }
            """),

        GuideFor(["analysis-inner-loop-shares-counter"], "An inner loop that counts with the outer loop's variable",
            "Two loops, one inside the other, are meant to count apart, but both use the same variable. The inner loop starts it again and leaves it wherever it stops, so the outer loop - or the lines after the inner loop - sees the inner loop's value, not its own.",
            "A counted outer loop carries on from where the inner loop stopped: for (i = 0; i < 3; i++) holding for (i = 0; i < 2; i++) runs its body once, not 3 times, and with i < 5 it never ends. In a loop over items, the lines after the inner loop read the inner loop's last value in place of the item.",
            "Give the inner loop a variable of its own - j for a counter, another name for an item - and use it inside the inner loop.",
            """
            int pairs(int count) {
                int i, j, total = 0;
                for (i = 0; i < count; i++) {
                    for (j = 0; j < count; j++) {
                        total++;
                    }
                }
                return total;
            }
            """),

        GuideFor(["analysis-declaration-hides-outer"], "A variable declared again inside a block",
            "A line inside a block declares a variable with the name of one outside it, so it makes a new variable instead of giving the outer one a value. The new one is gone when the block ends, and the lines after the block read the outer one, which never changed.",
            "int i = 0; followed by for (int i = 0; i < count; i++) leaves the outer i at 0, so a line after the loop that reads i to see where the loop stopped always reads 0. A declaration that reads its own name - int total = total + price; - reads a variable that has no value yet.",
            "Take the type off the line inside the block, so it gives the outer variable its value.",
            """
            int first_pass(const int *marks, int count) {
                int i = 0;
                for (i = 0; i < count; i++) {
                    if (marks[i] > 70) break;
                }
                return i;
            }
            """),

        GuideFor(["analysis-parameter-change-lost"], "A change to a parameter that the caller never sees",
            "A parameter holds a copy of what the caller passes. Giving it a new value inside the function changes only that copy, so when nothing in the function reads it afterwards, the change is lost as soon as the function returns.",
            "void swap(int a, int b) swaps its own copies, so after swap(x, y) the caller's x and y are as they were and print 1 2.",
            "Take a pointer, set what it points to, and pass the variable's address - or, in C++, take the parameter by reference.",
            """
            void swap(int *a, int *b) {
                int held = *a;
                *a = *b;
                *b = held;
            }
            """),

        GuideFor(["analysis-contract-broken"], "A call that breaks what the function checks for",
            "Some functions start by checking what they have been given - with assert, or in C++ by throwing an exception - and refuse anything wrong. This call gives the function something its own check refuses, so the check certainly fails.",
            "A failed assert prints the condition and stops the program (unless NDEBUG is defined, which leaves asserts out); a C++ exception nothing catches ends the program too.",
            "Give the function an argument it accepts, or check the value before calling it.",
            """
            if (count > 0) {
                printf("%d\n", halve(count));
            }
            """),

        GuideFor(["analysis-count-out-of-step"], "A count left out of step",
            "A class keeps a list and a number saying how many it holds. One method changes both - push puts an item in and adds 1 - but this one changes only one of them, so afterwards the number no longer says how many items there are.",
            "Whatever trusts the number - a size, a test for empty, a loop over that many items - is wrong after this method runs: three pushes and a pop say 3 items where there are 2.",
            "Change both in every method that changes either - take 1 off the count where an item is taken out - or work the count out from the list whenever it is asked for.",
            """
            int pop() {
                int top = items.back();
                items.pop_back();
                size--;
                return top;
            }
            """),

        GuideFor(["analysis-flag-never-set"], "A flag a loop never sets",
            "A flag such as found starts false, and a loop is meant to set it when it finds what it looks for. Here nothing in the loop - or anywhere after it - sets it, so it is still false when the if after the loop tests it.",
            "The test after the loop decides nothing: if found never runs its branch, and if not found always does, so the program says it did not find what is there.",
            "Set the flag where the loop finds what it looks for - inside the loop's if - or test what the loop worked out instead.",
            """
            int found = 0;
            for (int index = 0; index < count; index++) {
                if (marks[index] == wanted) {
                    found = 1;
                }
            }
            if (found) {
                printf("present\n");
            }
            """),

        GuideFor(["analysis-parameter-ignored"], "A value passed in and never used",
            "A parameter holds the value the caller passes. Here the function gives the parameter a new value before any line reads the one it was passed, so whatever the caller passes is thrown away - the function works the same whatever it is given.",
            "Every caller gets the same answer whatever it passes: total_price(4, 3) gives 4, not 12. Often the line is a value for testing left in, or was meant for another variable.",
            "Take the line out, so the value passed is used - or, if a stand-in is wanted only sometimes, give it inside an if that reads the parameter first.",
            """
            int total_price(int price, int quantity) {
                if (quantity < 1) {
                    quantity = 1;
                }
                return price * quantity;
            }
            """),
        GuideFor(["analysis-property-broken"], "An assert that can fail",
            "assert states something the code promises about its values at that point. Axiom worked through every way to it exactly, the way a proof does, and found inputs for which it does not hold. The finding gives them, so you can call the function with them and see for yourself.",
            "With those inputs assert prints the condition that failed and stops the program with abort() - unless NDEBUG is defined, which leaves asserts out, so the wrong value carries on.",
            "Run it with the inputs the finding gives. Then decide which is wrong: the code, which should keep the promise for those inputs, or the promise, which claims more than the code does - and change that one, or refuse those inputs where it starts.",
            """
            int clamp(int value, int low, int high) {
                int result = value < low ? low : value > high ? high : value;
                assert(low > high || (low <= result && result <= high));
                return result;
            }
            """),
    ];

    public static IReadOnlyList<GuideEntry> Java { get; } =
    [
        GuideFor(["analysis-division-by-zero"], "Dividing by something that can be zero",
            "Dividing splits something into equal parts, and there is no way to split something into zero parts. Axiom followed the values along one route through the code and found the whole number being divided by can be 0 when this line runs.",
            "Dividing a whole number by zero stops the program with an ArithmeticException, often only for the inputs nobody tried, like an empty array.",
            "Check the divisor first and decide what the answer should be when it is 0.",
            """
            if (count == 0) {
                return 0;
            }
            return total / count;
            """),

        GuideFor(["analysis-null-used"], "Using something that can be null",
            "A variable for an object holds a reference - an arrow to the object - and null means the arrow points at nothing. On one route through the code this one is still null when the line uses it.",
            "Calling a method on null or reading a field of it stops the program with a NullPointerException.",
            "Check for null before using it, or make sure every way through the code gives it a real value.",
            """
            String message = "none";
            if (score > 90) {
                message = "top";
            }
            return message.toUpperCase();
            """),

        GuideFor(["analysis-index-out-of-range"], "Asking for a position that does not exist",
            "Positions in an array or a list start at 0, so one of three things has positions 0, 1 and 2. Axiom knows how many things there are here, and the position asked for is past the last one.",
            "Positions run from 0 to length - 1, so this stops the program with an IndexOutOfBoundsException - an ArrayIndexOutOfBoundsException for an array.",
            "Use a position inside it, such as length - 1 - or size() - 1 for a list - for the last item.",
            """
            int[] points = {3, 5, 8};
            int last = points[points.length - 1];

            List<String> names = List.of("Ada", "Alan");
            String lastName = names.get(names.size() - 1);
            """),

        GuideFor(["analysis-empty-collection"], "Taking an item from something empty",
            "pop() and remove() take an item out of a stack or a queue, and there has to be an item there to take. On the way through the code named here, the collection has nothing in it at this line.",
            "Taking an item from an empty stack or queue stops the program with an exception.",
            "Check that it has items first.",
            """
            if (!stack.isEmpty()) {
                int top = stack.pop();
            }
            """),

        GuideFor(["analysis-not-a-number"], "Converting text that is not a number",
            "Integer.parseInt turns text into a number, but only when the text is written as a number - \"42\" works, \"forty-two\" does not. The text here can never be read as a number, so the conversion always fails.",
            "The conversion stops the program with a NumberFormatException.",
            "Convert text that holds digits, and catch NumberFormatException around text that comes from outside the program.",
            """
            int value = Integer.parseInt("42");
            """),

        GuideFor(["analysis-never-true"], "A condition that can never be true",
            "An if runs its block only when its condition is true. Axiom followed the values to this point and found that, however the program gets here, the condition is false - so a block that runs only when it is true never runs.",
            "Whatever such a block was meant to handle is not handled.",
            "Check the comparison and which variable it tests; one of the two tests is usually the wrong way round.",
            """
            if (mark > 100 || mark < 0) {
                System.out.println("Out of range");
            }
            """),

        GuideFor(["analysis-always-true"], "A condition that is always true",
            "A condition is meant to decide between two things. Here an earlier check has already made sure this one holds, so it is true every time and decides nothing.",
            "The check does nothing. It is harmless, but it usually means the logic is not quite what was intended.",
            "Use else instead of a test that can only be true, or remove the check.",
            """
            if (mark >= 50) {
                result = "pass";
            } else {
                result = "fail";
            }
            """),

        GuideFor(["analysis-loop-never-runs"], "A loop that never runs",
            "A loop checks its condition before its first pass. Here the condition is already false the very first time, so the loop's body is skipped completely.",
            "Whatever the loop was meant to do - count, total, search - never happens.",
            "Check the starting value and the comparison: often it should be < rather than >, or the variable should start somewhere else.",
            """
            int n = 10;
            while (n > 0) {
                n--;
            }
            """),

        GuideFor(["analysis-loop-never-ends"], "A loop that never ends",
            "A loop keeps going until its condition becomes false. Nothing inside this loop changes anything the condition checks, so if the condition is true once, it stays true for ever.",
            "The program stops at this loop and never gets any further: it looks frozen until it is closed.",
            "Change what the condition tests inside the loop - count it down, read the next input into it - or leave the loop with break.",
            """
            for (int i = 0; i < 10; i++) {
                System.out.println(i);
            }
            """),

        GuideFor(["analysis-assert-always-fails"], "An assert that always fails",
            "assert checks that something is true, and stops the program if it is not. The condition here is false every time the line is reached - though Java only checks asserts when it is run with -ea.",
            "With assertions turned on (java -ea) the program stops with an AssertionError here every time.",
            "Check the condition; if it describes what should be true, the code before it is setting the value wrongly.",
            """
            int n = 10;
            assert n > 5;
            """),

        GuideFor(["analysis-contract-broken"], "A call that breaks what the method checks for",
            "Some methods start by checking what they have been given and throwing an exception if it is wrong. This call gives the method something its own check refuses, so the exception is certain.",
            "The method throws its exception as soon as the call runs.",
            "Give the method an argument it accepts, or check the value before calling it.",
            """
            if (n >= 0) {
                System.out.println(half(n));
            }
            """),

        GuideFor(["analysis-used-after-close"], "Using a stream after it is closed",
            "A stream has to be open to read from it or write to it. Every way to this line has already closed it - try-with-resources closes it at the end of its block.",
            "Reading or writing a closed stream throws an IOException.",
            "Finish using the stream before closing it - try-with-resources closes it at the right time.",
            """
            try (BufferedReader reader = new BufferedReader(new FileReader(path))) {
                String first = reader.readLine();
            }
            """),

        GuideFor(["analysis-lock-not-released"], "A lock that is not always released",
            "A lock lets one thread at a time into a part of the code: lock() to go in, unlock() to come out. On one way out of this method - a return, or an exception - unlock() is never reached, so every other thread waiting for the lock waits for ever.",
            "Every other thread that needs the lock waits for ever, so the program freezes.",
            "Unlock in a finally block, straight after the try that follows lock().",
            """
            lock.lock();
            try {
                count++;
            } finally {
                lock.unlock();
            }
            """),
        GuideFor(["analysis-lost-update"], "An update two threads can lose",
            "An update like count += 1 looks like one step, but the computer does it in three: read the value, add, write it back. If two threads do it at the same moment, both can read the same old value, and one of the additions is lost.",
            "The total comes out wrong - smaller than it should be - and differently each time, so the mistake is hard to reproduce.",
            "Make the update synchronized, or use an AtomicInteger.",
            """
            private final AtomicInteger count = new AtomicInteger();

            public void run() {
                count.incrementAndGet();
            }
            """),

        GuideFor(["analysis-stale-read"], "A flag a thread may never see change",
            "To run fast, each thread may keep its own copy of a value instead of looking it up every time. Without volatile, a thread looping on this flag may keep using the copy it read at the start - and never see another thread change it.",
            "The thread may never stop, even after the flag is set.",
            "Declare the field volatile, so every thread sees each write.",
            """
            private volatile boolean running = true;
            """),

        GuideFor(["analysis-lock-order"], "Locks taken in opposite orders",
            "Two threads each need the same two locks. One takes the first and then the second; the other takes them the other way round. If each gets its first lock at the same moment, each waits for the other's - for ever.",
            "The program freezes - a deadlock - and only sometimes, when the timing lines up.",
            "Always take the locks in the same order everywhere.",
            """
            synchronized (first) {
                synchronized (second) {
                    move(money);
                }
            }
            """),

        GuideFor(["analysis-lock-cycle"], "Locks taken round a circle",
            "Picture people round a table, each holding one fork and waiting for the fork of the person beside them. Nobody lets go, so nobody ever eats. These places take locks in an order that goes all the way round like that: each one holds a lock the next one is waiting for.",
            "The program freezes - a deadlock - and only when the threads' timing lines up, so it can pass every test and still hang.",
            "Give the locks one order and take them in that order everywhere - for example, by an id each object has.",
            """
            Account first = a.id < b.id ? a : b;
            Account second = a.id < b.id ? b : a;
            synchronized (first) {
                synchronized (second) {
                    move(money);
                }
            }
            """),

        GuideFor(["analysis-loop-can-get-stuck"], "A loop that can come back round with nothing changed",
            "A loop ends when its variables move far enough - lo and hi meeting, say. There is a situation where going round once leaves them exactly where they were, so the next pass is the same as the last, and so is every one after it. Axiom made sure that situation can really happen: it fits everything the loop's own code always keeps true.",
            "The program hangs - often only for particular inputs, such as a two-item array in a binary search.",
            "Make every way through the loop move its variables closer to the end - one past the middle, rather than onto it.",
            """
            while (lo < hi) {
                int mid = (lo + hi) / 2;
                if (a[mid] < x) {
                    lo = mid + 1;
                } else {
                    hi = mid;
                }
            }
            """),

        GuideFor(["analysis-command-injection"], "Running a command built from outside text",
            "A command is a program's name followed by its arguments. Building it as one piece of text from what someone typed lets them slip in arguments, or a different program, of their own.",
            "Whoever runs the program can change what the command does.",
            "Pass the command and each argument separately, as a String[] or to a ProcessBuilder.",
            """
            new ProcessBuilder("ls", folder).start();
            """),

        GuideFor(["analysis-sql-injection"], "SQL built from outside text",
            "A database reads the SQL it is given as instructions. Joining what someone typed into those instructions means that if they type SQL, the database obeys it as if you had written it.",
            "Typing ' OR '1'='1 can show every row, and worse can change or delete data.",
            "Use a PreparedStatement with ? placeholders, and set each value with setString.",
            """
            PreparedStatement query = connection.prepareStatement("SELECT * FROM orders WHERE customer = ?");
            query.setString(1, customer);
            """),

        GuideFor(["analysis-thread-started-twice"], "A thread started twice",
            "A Thread object is for one run of its work. Once start() has been called on it, it can never be started again - even after it has finished.",
            "The second start() throws an IllegalThreadStateException.",
            "Make a new Thread for each piece of work.",
            """
            for (int i = 0; i < 3; i++) {
                Thread worker = new Thread(task);
                worker.start();
                worker.join();
            }
            """),

        GuideFor(["analysis-join-before-start"], "Waiting for a thread that was never started",
            "join() means 'wait here until that thread has finished'. This thread has not been started, so Java does not wait at all - join() returns straight away, and the code after it runs as if the work were done.",
            "The code after join() runs as if the thread's work were done, when it has not even begun.",
            "Call start() before join().",
            """
            worker.start();
            worker.join();
            """),

        GuideFor(["analysis-finally-overrides"], "Leaving a finally block with return, break or continue",
            "The finally block always runs as the try block ends - even when it ended with an exception. A return, break or continue in finally ends things right there, so an exception the try threw is thrown away, and the try's own return value is replaced.",
            "Exceptions disappear without a trace, and a method returns something other than what its try block returned.",
            "Keep finally for cleaning up - closing, releasing - and return from the try block instead.",
            """
            try {
                return Integer.parseInt(text);
            } finally {
                System.out.println("done");
            }
            """),

        GuideFor(["analysis-resource-not-closed"], "A file or stream that is never closed",
            "Opening a file or a stream is like borrowing it: it has to be given back by closing it. On one way out of this method it is never closed - and a writer that is never closed may never save what it was given.",
            "A writer that is never closed may never write out what it holds, so the file is left empty or cut short; any stream left open holds on to the file.",
            "Open it in a try-with-resources, which closes it however the method ends.",
            """
            try (FileWriter writer = new FileWriter("report.txt")) {
                writer.write("total: " + total);
            }
            """),

        GuideFor(["analysis-changed-while-looping"], "A collection changed while a loop walks over it",
            "A for-each loop walks through a collection with a hidden helper that remembers where it is. Here the collection is changed while the loop is going - under another name for the same collection, or in a method the loop calls - so Java stops the loop.",
            "The loop can stop with a ConcurrentModificationException, often only for some data.",
            "Loop over a copy, or remove through the iterator with its remove(), or collect what to remove and call removeAll after the " +
            "loop.",
            """
            for (String item : new ArrayList<>(items)) {
                discard(item);
            }
            """),

        GuideFor(["analysis-read-before-join"], "Reading a result before the threads have finished",
            "Starting work on another thread is like asking someone to count a pile of coins while you get on with something else. Reading the total straight away gets whatever they have counted so far, not the final answer; waiting for them to finish is what join does.",
            "The program shows a value from part-way through - different on each run, and usually wrong.",
            "Read the result after join() has returned for every thread that changes it.",
            """
            worker.start();
            worker.join();
            System.out.println(total);
            """),

        GuideFor(["analysis-data-race"], "Shared data used without the lock that guards it",
            "A lock is like a talking stick: only whoever holds it may use the shared value. Here one place holds the stick while it uses the value, but another uses it without the stick - so the stick protects nothing. A lock only helps if every piece of code that uses the value takes the same one - even code that only reads it.",
            "Changes can be lost, and a thread can read an out-of-date value - differently from one run to the next.",
            "Hold the same lock everywhere the data is used - for example, make the method that reads it synchronized too.",
            """
            public synchronized int getBalance() {
                return balance;
            }
            """),

        GuideFor(["analysis-wait-without-lock"], "wait or notify without its lock",
            "wait() and notify() let threads signal each other about an object, and they only work while the thread holds that object's lock - inside synchronized on that object. Here the lock is not held.",
            "The call throws an IllegalMonitorStateException every time.",
            "Call it inside synchronized (that object), or from a synchronized method of it.",
            """
            synchronized void take() throws InterruptedException {
                while (!full) {
                    wait();
                }
            }
            """),

        GuideFor(["analysis-wait-not-in-loop"], "wait() not in a loop",
            "wait() puts a thread to sleep until it is told something has changed. But it can wake up without being told, or find that another thread has already used what it was waiting for. Checking again in a loop makes sure the condition really holds.",
            "The code after wait() can run while the condition it needs is still false.",
            "Wait in a while loop that checks the condition again each time it wakes.",
            """
            while (!full) {
                wait();
            }
            """),

        GuideFor(["analysis-run-not-start"], "run() called instead of start()",
            "start() tells a thread to go and do its work alongside the rest of the program. run() is the work itself - calling it directly just does the work right here, the ordinary way, with no new thread at all.",
            "Nothing runs at the same time, so the program is slower than it should be and never actually uses the thread.",
            "Call start(), which runs the work on the new thread.",
            """
            Thread worker = new Thread(task);
            worker.start();
            """),

        GuideFor(["analysis-text-built-in-loop"], "Building text a piece at a time in a loop",
            "A String in Java can never be changed once it is made. So text += piece does not add to the text you have - it makes a brand new String, copies all the text so far into it, then adds the piece. Inside a loop that copying happens on every pass, and each copy is longer than the one before.",
            "It gives the right text either way and is quick for a few pieces. With thousands of pieces the copying dominates, and the program slows down far more than the amount of text would suggest.",
            "Collect the pieces in a StringBuilder, which adds each one to the end of the text it already holds, and turn it into a String once the loop is done.",
            """
            StringBuilder report = new StringBuilder();
            for (String name : names) {
                report.append(name).append('\n');
            }
            String text = report.toString();
            """),

        GuideFor(["analysis-list-front-in-loop"], "Taking from or adding to the front of a list in a loop",
            "An ArrayList keeps its items one after another in a block of memory, with no gaps. remove(0) takes out the first item and then moves every other item along one place to fill the gap; add(0, x) moves every item along one place to make room. Inside a loop that happens on every pass, so a list of ten thousand items means ten thousand moves each time round.",
            "It gives the right answer either way, and is quick while the list is short. A queue that grows to thousands of items - a breadth-first search of a big graph, say - makes it the slowest line in the program.",
            "Use an ArrayDeque for a list taken from at the front: poll() takes the first item and addFirst puts one in front, without " +
            "moving the rest, and add still adds to the end. An ArrayDeque cannot hold null and cannot be read by position with get, so " +
            "check what else the program does with the list first.",
            """
            Deque<Integer> queue = new ArrayDeque<>();
            queue.add(start);
            while (!queue.isEmpty()) {
                int node = queue.poll();
                System.out.println(node);
            }
            """),

        GuideFor(["analysis-connection-used-after-close"], "Using a socket after it is closed",
            "A socket has to be open to use it. close() closes it - and so does the end of its try-with-resources - and every way to this line has already closed it.",
            "Using a closed socket throws a SocketException: Socket is closed.",
            "Finish with the socket before closing it, or connect a new one.",
            """
            import java.io.IOException;
            import java.io.OutputStream;
            import java.net.Socket;

            public class Ping {
                public static void main(String[] args) throws IOException {
                    try (Socket socket = new Socket("example.org", 80)) {
                        OutputStream out = socket.getOutputStream();
                        out.write("HEAD / HTTP/1.0\r\n\r\n".getBytes());
                    }
                }
            }
            """),

        GuideFor(["analysis-connection-not-closed"], "A socket that is never closed",
            "A socket holds a connection over the network until it is closed. On one way out of this method it is never closed, and nothing else was given it to close.",
            "The connection stays open until the program ends.",
            "Make it in a try-with-resources, which closes it however the method ends.",
            """
            import java.io.IOException;
            import java.net.Socket;

            public class Ping {
                static boolean reachable(String host) throws IOException {
                    try (Socket socket = new Socket(host, 80)) {
                        return socket.isConnected();
                    }
                }
            }
            """),

        GuideFor(["analysis-used-before-connect"], "Using a socket before connecting it",
            "new Socket() makes a socket that is not connected to anything. It has to be connected - socket.connect(new InetSocketAddress(host, port)) - before its streams can be used.",
            "getOutputStream() or getInputStream() on a socket that is not connected throws a SocketException: Socket is not connected.",
            "Connect it first, or make it connected by giving new Socket the host and port.",
            """
            import java.io.IOException;
            import java.net.InetSocketAddress;
            import java.net.Socket;

            public class Ping {
                public static void main(String[] args) throws IOException {
                    try (Socket socket = new Socket()) {
                        socket.connect(new InetSocketAddress("example.org", 80));
                        socket.getOutputStream().write("HEAD / HTTP/1.0\r\n\r\n".getBytes());
                    }
                }
            }
            """),

        GuideFor(["analysis-recursion-never-ends"], "A method that never stops calling itself",
            "A method that calls itself - recursion - needs a stopping point: a way through it that returns without calling itself again, and calls that get closer to it. This one has no such way: every way through it calls itself again, or calls a method that calls it back, so each call makes another.",
            "The calls never end: Java stops the program with a StackOverflowError.",
            "Give it a stopping point before the call, where it gives back an answer without calling itself, and make each call get " +
            "closer to it.",
            """
            public class Countdown {
                static int countdown(int n) {
                    if (n <= 0) {
                        return 0;
                    }
                    System.out.println(n);
                    return countdown(n - 1);
                }
            }
            """),

        GuideFor(["analysis-integer-overflow"], "A sum too big for an int",
            "An int holds whole numbers from -2,147,483,648 to 2,147,483,647. Arithmetic on ints is worked out as an int, so a result past those limits does not fit: it wraps round, starting again from the other end. Storing it in a long afterwards does not help, as it has wrapped already.",
            "The number is wrong, with no error: days * 24 * 60 * 60 * 1000, with days 365, gave 1471228928, not 31536000000.",
            "Make the arithmetic a long from its first number - (long) before it, or an L after a number written out - so every step " +
            "after it is worked out as a long.",
            """
            public class Year {
                public static void main(String[] args) {
                    int days = 365;
                    long millis = (long) days * 24 * 60 * 60 * 1000;
                    System.out.println(millis);
                }
            }
            """),

        GuideFor(["analysis-overwritten-before-read"], "A value worked out and then lost",
            "A variable holds one value at a time, so giving it a new value throws the old one away. Here the variable is given a value, and then - before any line reads it - given another, so the first value is never used. Most often the second line was meant for another variable, or the first value was meant to be used before it was replaced.",
            "Nothing stops: the program runs, but the work done for the first value is thrown away, and whatever was meant to happen with it does not.",
            "Use the first value before giving the variable another, give the second line a variable of its own, or take out the line whose value is never used.",
            """
            public class Area {
                static int area(int width, int height) {
                    int result = width * height;
                    return result;
                }
            }
            """),

        GuideFor(["analysis-value-never-read"], "A value nothing reads",
            "A variable is only useful when something reads it. Here the variable is given a value - or is only ever added to - but no line after it reads it before the function ends, so the work done for it changes nothing the function gives back or does. Most often the line that should use it uses another name, or the value was meant to be given back or shown.",
            "Nothing stops: the program runs, but whatever the value was worked out for does not happen - a total is added up and never given back, or a reduced price is worked out and the full one returned.",
            "Use the value where it was meant to be used - give it back, show it, or pass it on - or take out the line when it is not needed. When a call is kept only for what it does, call it without giving what it gives back a name.",
            """
            static double discounted(double price) {
                double reduced = price * 0.9;
                return reduced;
            }
            """),

        GuideFor(["analysis-total-replaced-each-time"], "A total replaced each time round instead of added to",
            "A total starts at 0 and is meant to collect something from every time round a loop. Here the loop gives it a new value with = each time, without using the value it had, so each time round throws the last one away.",
            "After the loop it holds only what the last time round gave - for 3, 4 and 5 it is 5, not 12 - and 0 when the loop never runs.",
            "Add to it each time round with +=, so every time round counts.",
            """
            static int orderTotal(int[] prices) {
                int total = 0;
                for (int price : prices) {
                    total += price;
                }
                return total;
            }
            """),

        GuideFor(["analysis-inner-loop-shares-counter"], "An inner loop that counts with the outer loop's variable",
            "Two loops, one inside the other, are meant to count apart, but both use the same variable. The inner loop starts it again and leaves it wherever it stops, so the outer loop - or the lines after the inner loop - sees the inner loop's value, not its own.",
            "A counted outer loop carries on from where the inner loop stopped: for (i = 0; i < 3; i++) holding for (i = 0; i < 2; i++) runs its body once, not 3 times, and with i < 5 it never ends. In a loop over items, the lines after the inner loop read the inner loop's last value in place of the item.",
            "Give the inner loop a variable of its own - j for a counter, another name for an item - and use it inside the inner loop.",
            """
            static int pairs(int count) {
                int i, j, total = 0;
                for (i = 0; i < count; i++) {
                    for (j = 0; j < count; j++) {
                        total++;
                    }
                }
                return total;
            }
            """),

        GuideFor(["analysis-parameter-change-lost"], "A change to a parameter that the caller never sees",
            "A parameter holds a copy of what the caller passes. Giving it a new value inside the function changes only that copy, so when nothing in the function reads it afterwards, the change is lost as soon as the function returns.",
            "Java passes a copy of each int, double or reference, so a static void swap(int a, int b) leaves the caller's variables as they were: after swap(x, y) they still print 1 2.",
            "Give the new value back with return and assign it where the method is called, or keep the values in an array and change its elements.",
            """
            static void swap(int[] pair) {
                int held = pair[0];
                pair[0] = pair[1];
                pair[1] = held;
            }
            """),

        GuideFor(["analysis-count-out-of-step"], "A count left out of step",
            "A class keeps a list and a number saying how many it holds. One method changes both - push puts an item in and adds 1 - but this one changes only one of them, so afterwards the number no longer says how many items there are.",
            "Whatever trusts the number - a size, a test for empty, a loop over that many items - is wrong after this method runs: three pushes and a pop say 3 items where there are 2.",
            "Change both in every method that changes either - take 1 off the count where an item is taken out - or work the count out from the list whenever it is asked for.",
            """
            int pop() {
                int top = items.remove(items.size() - 1);
                size--;
                return top;
            }
            """),

        GuideFor(["analysis-flag-never-set"], "A flag a loop never sets",
            "A flag such as found starts false, and a loop is meant to set it when it finds what it looks for. Here nothing in the loop - or anywhere after it - sets it, so it is still false when the if after the loop tests it.",
            "The test after the loop decides nothing: if found never runs its branch, and if not found always does, so the program says it did not find what is there.",
            "Set the flag where the loop finds what it looks for - inside the loop's if - or test what the loop worked out instead.",
            """
            boolean found = false;
            for (int mark : marks) {
                if (mark == wanted) {
                    found = true;
                }
            }
            if (found) {
                System.out.println("present");
            }
            """),

        GuideFor(["analysis-parameter-ignored"], "A value passed in and never used",
            "A parameter holds the value the caller passes. Here the function gives the parameter a new value before any line reads the one it was passed, so whatever the caller passes is thrown away - the function works the same whatever it is given.",
            "Every caller gets the same answer whatever it passes: total_price(4, 3) gives 4, not 12. Often the line is a value for testing left in, or was meant for another variable.",
            "Take the line out, so the value passed is used - or, if a stand-in is wanted only sometimes, give it inside an if that reads the parameter first.",
            """
            static int totalPrice(int price, int quantity) {
                if (quantity < 1) {
                    quantity = 1;
                }
                return price * quantity;
            }
            """),
        GuideFor(["analysis-property-broken"], "An assert or JML contract that can fail",
            "An assert - or a JML clause such as ensures - is a promise the code makes about its values at that point. Axiom worked through every way to it exactly, the way a proof does, and found inputs for which the promise does not hold. The finding gives them, so you can call the method with them and see for yourself.",
            "With those inputs an assert throws AssertionError when Java runs with -ea; without -ea Java skips asserts, so the wrong value carries on unnoticed. javac treats JML as comments, so a broken JML clause stops the run only under a JML tool such as OpenJML's runtime checking.",
            "Run it with the inputs the finding gives. Then decide which is wrong: the code, which should keep the promise for those inputs, or the promise, which claims more than the code does - and change that one, or refuse those inputs where it starts.",
            """
            static int clamp(int value, int low, int high) {
                if (low > high) throw new IllegalArgumentException("low is above high");
                int result = Math.min(Math.max(value, low), high);
                assert low <= result && result <= high;
                return result;
            }
            """),

        GuideFor(["analysis-contract-impossible"], "Requirements no call can meet",
            "A JML requires clause says what a method needs from whoever calls it. Axiom found that this method's requires clauses contradict each other: no values meet all of them at once.",
            "No call can keep the contract. javac treats JML as comments, so the mistake goes unnoticed until a JML tool such as OpenJML checks it - and then every call breaks it.",
            "Compare the requirements with each other - one is usually written the wrong way round, or names the wrong value - and keep only what it really needs.",
            """
            //@ requires count > 0;
            //@ requires count < 100;
            static int take(int count) {
                return count;
            }
            """),

        GuideFor(["analysis-lock-released-twice"], "Unlocking a lock that is not held",
            "A lock such as ReentrantLock is taken with lock() and given back with unlock(), once each. Here every way to this unlock() has already given the lock back, and nothing took it again, so there is nothing left to give back.",
            "unlock() on a lock the thread does not hold throws IllegalMonitorStateException.",
            "Unlock exactly once for each lock() - the usual shape is lock() followed by try, with unlock() in its finally block.",
            """
            lock.lock();
            try {
                total += amount;
            } finally {
                lock.unlock();
            }
            """),

        GuideFor(["analysis-changed-before-refusing"], "Changing an object, then refusing the call",
            "This method changes one of the object's fields, and only afterwards checks whether the call was allowed, throwing an error if not. The error says the call was refused - but by then the field has already been changed, and nothing puts it back.",
            "A caller that catches the error carries on with an object left half-changed - an amount already taken away, a count already moved - so what it does next works from a wrong value.",
            "Check first, then change: work the new value out in a local variable, test whether the call is allowed with it, and store it in the field only once the check has passed.",
            """
            void withdraw(int amount) {
                int remaining = balance - amount;
                if (remaining < 0) throw new IllegalArgumentException("not enough money");
                balance = remaining;
            }
            """),

        GuideFor(["analysis-caller-unchecked"], "A result most places check for null, not checked here",
            "Most places that call this function check whether it gave back null before using what it gave. Axiom counted them - the finding says how many - and this place uses the result without that check, so it goes wrong in exactly the case the others guard against.",
            "When the method does give back null, using the result here throws NullPointerException - in a case the rest of the program knew could happen.",
            "Check the result here too, as the other places that call it do, and decide what this place should do when there is nothing.",
            """
            User user = findUser(name);
            if (user == null) return "unknown";
            return user.email();
            """),
    ];

    public static IReadOnlyList<GuideEntry> CSharp { get; } =
    [
        GuideFor(["analysis-division-by-zero"], "Dividing by something that can be zero",
            "Dividing splits something into equal parts, and there is no way to split something into zero parts. Axiom followed the values along one route through the code and found the whole number being divided by can be 0 when this line runs.",
            "Dividing a whole number by zero stops the program with a DivideByZeroException, often only for the inputs nobody tried, like an empty list.",
            "Check the divisor first and decide what the answer should be when it is 0.",
            """
            if (count == 0)
                return 0;
            return total / count;
            """),

        GuideFor(["analysis-null-used"], "Using something that can be null",
            "A variable for an object holds a reference - an arrow to the object - and null means it points at nothing. On one route through the code this one is still null when the line uses it.",
            "Calling a method on null or reading a property of it stops the program with a NullReferenceException.",
            "Check for null before using it, give a default with ??, or make sure every way through the code gives it a real value.",
            """
            string? message = null;
            if (score > 90) message = "top";
            return (message ?? "none").ToUpper();
            """),

        GuideFor(["analysis-index-out-of-range"], "Asking for a position that does not exist",
            "Positions start at 0, so a collection of three things has positions 0, 1 and 2. Axiom knows this one's length here, and the position asked for is past its last one.",
            "Positions run from 0 to Length - 1, so this stops the program with an IndexOutOfRangeException (ArgumentOutOfRangeException for a List).",
            "Use a position inside the collection, such as ^1 for the last item.",
            """
            int[] points = { 3, 5, 8 };
            int last = points[^1];
            """),

        GuideFor(["analysis-empty-collection"], "Taking an item from something empty",
            "Pop, Dequeue and First take an item out, and there has to be one there to take. On the way through the code named here, the collection is empty at this line.",
            "Pop, Dequeue, Peek, First, Last and Single on an empty collection stop the program with an InvalidOperationException.",
            "Check Count first, or use TryPop, TryDequeue or FirstOrDefault.",
            """
            if (stack.TryPop(out var top))
                Console.WriteLine(top);
            """),

        GuideFor(["analysis-not-a-number"], "Converting text that is not a number",
            "int.Parse turns text into a number, but only when the text is written as a number. The text here can never be read as one, so the conversion always fails.",
            "The conversion stops the program with a FormatException.",
            "Convert text that holds digits, and use int.TryParse for text that comes from outside the program.",
            """
            if (int.TryParse(text, out var value))
                Console.WriteLine(value);
            """),

        GuideFor(["analysis-never-true"], "A condition that can never be true",
            "An if runs its block only when its condition is true. Axiom followed the values to this point and found that, however the program gets here, the condition is false - so a block that runs only when it is true never runs.",
            "Whatever such a block was meant to handle is not handled.",
            "Check the comparison and which variable it tests; one of the two tests is usually the wrong way round.",
            """
            if (mark > 100 || mark < 0)
                Console.WriteLine("Out of range");
            """),

        GuideFor(["analysis-always-true"], "A condition that is always true",
            "A condition is meant to decide between two things. Here an earlier check has already made sure this one holds, so it is true every time and decides nothing.",
            "The check does nothing. It is harmless, but it usually means the logic is not quite what was intended.",
            "Use else instead of a test that can only be true, or remove the check.",
            """
            var result = mark >= 50 ? "pass" : "fail";
            """),

        GuideFor(["analysis-loop-never-runs"], "A loop that never runs",
            "A loop checks its condition before its first pass. Here the condition is already false the very first time, so the loop's body is skipped completely.",
            "Whatever the loop was meant to do - count, total, search - never happens.",
            "Check the starting value and the comparison: often it should be < rather than >, or the variable should start somewhere else.",
            """
            int n = 10;
            while (n > 0)
                n--;
            """),

        GuideFor(["analysis-loop-never-ends"], "A loop that never ends",
            "A loop keeps going until its condition becomes false. Nothing inside this loop changes anything the condition checks, so if the condition is true once, it stays true for ever.",
            "The program stops at this loop and never gets any further: it looks frozen until it is closed.",
            "Change what the condition tests inside the loop - count it down, read the next input into it - or leave the loop with break.",
            """
            for (int i = 0; i < 10; i++)
                Console.WriteLine(i);
            """),

        GuideFor(["analysis-contract-broken"], "A call that breaks what the method checks for",
            "Some methods start by checking what they have been given and throwing an exception if it is wrong. This call gives the method something its own check refuses, so the exception is certain.",
            "The method throws its exception as soon as the call runs.",
            "Give the method an argument it accepts, or check the value before calling it.",
            """
            if (n >= 0)
                Console.WriteLine(Half(n));
            """),

        GuideFor(["analysis-used-after-close"], "Using a stream after it is disposed",
            "A stream has to be open to use it. Leaving a using block disposes of the stream - closes it - and every way to this line has already done that.",
            "Using a disposed stream throws an ObjectDisposedException.",
            "Use the stream inside the using block, or open it again.",
            """
            using (var reader = new StreamReader(path))
            {
                var first = reader.ReadLine();
            }
            """),

        GuideFor(["analysis-lock-not-released"], "A lock that is not always released",
            "A lock lets one thread at a time into a part of the code. Monitor.Enter takes it and Monitor.Exit gives it back; on one way out of this method Exit is never reached, so every other thread that wants the lock waits for ever.",
            "Every other thread that needs the lock waits for ever, so the program freezes.",
            "Use a lock statement, which always releases it.",
            """
            lock (gate)
            {
                count++;
            }
            """),
        GuideFor(["analysis-lost-update"], "An update two threads can lose",
            "An update like count += 1 looks like one step, but the computer does it in three: read the value, add, write it back. If two threads do it at the same moment, both can read the same old value, and one of the additions is lost.",
            "The total comes out wrong - smaller than it should be - and differently each time, so the mistake is hard to reproduce.",
            "Use Interlocked.Add or Interlocked.Increment, or a lock statement around the update.",
            """
            Parallel.For(0, values.Length, i => Interlocked.Add(ref total, values[i]));
            """),

        GuideFor(["analysis-stale-read"], "A flag a thread may never see change",
            "To run fast, a thread may keep its own copy of a value instead of looking it up each time. Without volatile, a thread looping on this flag may keep using the copy it read first - and never see another thread change it.",
            "The thread may never stop, even after the flag is set.",
            "Declare the field volatile, or use a CancellationToken.",
            """
            private volatile bool running = true;
            """),

        GuideFor(["analysis-lock-order"], "Locks taken in opposite orders",
            "Two threads each need the same two locks. One takes the first and then the second; the other takes them the other way round. If each gets its first lock at the same moment, each waits for the other's - for ever.",
            "The program freezes - a deadlock - and only sometimes, when the timing lines up.",
            "Always take the locks in the same order everywhere.",
            """
            lock (first)
            {
                lock (second)
                {
                    Move(money);
                }
            }
            """),

        GuideFor(["analysis-lock-cycle"], "Locks taken round a circle",
            "Picture people round a table, each holding one fork and waiting for the fork of the person beside them. Nobody lets go, so nobody ever eats. These places take locks in an order that goes all the way round like that: each one holds a lock the next one is waiting for.",
            "The program freezes - a deadlock - and only when the threads' timing lines up, so it can pass every test and still hang.",
            "Give the locks one order and take them in that order everywhere - for example, by an Id each object has.",
            """
            var first = a.Id < b.Id ? a : b;
            var second = a.Id < b.Id ? b : a;
            lock (first)
            {
                lock (second)
                {
                    Move(money);
                }
            }
            """),

        GuideFor(["analysis-loop-can-get-stuck"], "A loop that can come back round with nothing changed",
            "A loop ends when its variables move far enough - lo and hi meeting, say. There is a situation where going round once leaves them exactly where they were, so the next pass is the same as the last, and so is every one after it. Axiom made sure that situation can really happen: it fits everything the loop's own code always keeps true.",
            "The program hangs - often only for particular inputs, such as a two-item array in a binary search.",
            "Make every way through the loop move its variables closer to the end - one past the middle, rather than onto it.",
            """
            while (lo < hi)
            {
                var mid = (lo + hi) / 2;
                if (a[mid] < x) lo = mid + 1;
                else hi = mid;
            }
            """),

        GuideFor(["analysis-command-injection"], "Starting a program named by outside text",
            "Process.Start runs another program, chosen by the text it is given. Here that text comes from whoever runs the program, so they get to choose which program runs.",
            "Whoever runs the program can make it start a program of their choosing.",
            "Check the text against the commands the program means to run before starting one.",
            """
            if (allowed.Contains(tool)) Process.Start(tool);
            """),

        GuideFor(["analysis-sql-injection"], "SQL built from outside text",
            "A database reads SQL as instructions. Building the SQL from what someone typed means that if they type SQL, the database obeys it as if you had written it.",
            "Typing ' OR '1'='1 can show every row, and worse can change or delete data.",
            "Keep the SQL fixed and pass the values as parameters.",
            """
            var command = new SqlCommand("SELECT * FROM Orders WHERE Customer = @name", connection);
            command.Parameters.AddWithValue("@name", name);
            """),

        GuideFor(["analysis-thread-started-twice"], "A thread started twice",
            "A Thread object is for one run of its work. Once Start() has been called on it, it can never be started again - even after it has finished.",
            "The second Start() throws a ThreadStateException.",
            "Make a new Thread for each piece of work - or use Task.Run.",
            """
            for (var i = 0; i < 3; i++)
            {
                var worker = new Thread(Work);
                worker.Start();
                worker.Join();
            }
            """),

        GuideFor(["analysis-join-before-start"], "Waiting for a thread that was never started",
            "Join() means 'wait here until that thread has finished'. This thread has not been started yet, and .NET refuses to wait for a thread that has not started.",
            "Join() throws a ThreadStateException.",
            "Call Start() before Join().",
            """
            worker.Start();
            worker.Join();
            """),

        GuideFor(["analysis-resource-not-closed"], "A file or stream that is never disposed of",
            "Opening a file with a stream is like borrowing it: it has to be given back by disposing of it. On one way out of this method it is never disposed of - and a writer that is not may never save what it was given.",
            "A writer that is never disposed of may never write out what it holds, so the file is left empty or cut short; any stream left open holds on to the file.",
            "Declare it with using, which disposes of it however the method ends.",
            """
            using var writer = new StreamWriter("report.txt");
            writer.Write($"total: {total}");
            """),

        GuideFor(["analysis-changed-while-looping"], "A collection changed while a loop walks over it",
            "A foreach loop walks through a collection with a hidden helper that remembers where it is. Here the collection is changed while the loop is going - under another name, or in a method the loop calls - so .NET stops the loop.",
            "The next step of the loop throws InvalidOperationException: the collection was modified.",
            "Loop over a copy with ToList(), or collect what to change and change it after the loop.",
            """
            foreach (var name in names.ToList())
            {
                alias.Add(name + "!");
            }
            """),

        GuideFor(["analysis-read-before-join"], "Reading a result before the threads have finished",
            "Starting work on another thread is like asking someone to count a pile of coins while you get on with something else. Reading the total straight away gets whatever they have counted so far, not the final answer; waiting for them to finish is what join does.",
            "The program shows a value from part-way through - different on each run, and usually wrong.",
            "Read the result after the thread's Join() or the task's Wait() - or after awaiting it.",
            """
            task.Wait();
            Console.WriteLine(total);
            """),

        GuideFor(["analysis-data-race"], "Shared data used without the lock that guards it",
            "A lock is like a talking stick: only whoever holds it may use the shared value. Here one place holds the stick while it uses the value, but another uses it without the stick - so the stick protects nothing. A lock only helps if every piece of code that uses the value takes the same one - even code that only reads it.",
            "Changes can be lost, and a thread can read an out-of-date value - differently from one run to the next.",
            "Take the same lock everywhere the data is used.",
            """
            lock (gate)
            {
                total += amount;
            }
            """),

        GuideFor(["analysis-wait-without-lock"], "Monitor.Wait or Pulse without its lock",
            "Monitor.Wait and Pulse let threads signal each other about an object, and they only work while the thread holds that object's lock - inside lock on that object. Here the lock is not held.",
            "The call throws a SynchronizationLockException every time.",
            "Call it inside lock (that object).",
            """
            lock (gate)
            {
                while (!ready)
                    Monitor.Wait(gate);
            }
            """),

        GuideFor(["analysis-wait-not-in-loop"], "Monitor.Wait not in a loop",
            "Monitor.Wait puts a thread to sleep until it is told something changed. By the time it wakes and gets the lock back, another thread may already have used what it was waiting for. Checking again in a loop makes sure the condition really holds.",
            "The code after the wait can run while the condition it needs is still false.",
            "Wait in a while loop that checks the condition again each time it wakes.",
            """
            while (!ready)
                Monitor.Wait(gate);
            """),

        GuideFor(["analysis-text-built-in-loop"], "Building text a piece at a time in a loop",
            "A string in C# can never be changed once it is made. So text += piece does not add to the text you have - it makes a brand new string, copies all the text so far into it, then adds the piece. Inside a loop that copying happens on every pass, and each copy is longer than the one before.",
            "It gives the right text either way and is quick for a few pieces. With thousands of pieces the copying dominates, and the program slows down far more than the amount of text would suggest.",
            "Collect the pieces in a StringBuilder, which adds each one to the end of the text it already holds, and turn it into a string once the loop is done.",
            """
            var report = new StringBuilder();
            foreach (var name in names)
            {
                report.Append(name).Append('\n');
            }
            var text = report.ToString();
            """),

        GuideFor(["analysis-list-front-in-loop"], "Taking from or adding to the front of a list in a loop",
            "A List keeps its items one after another in a block of memory, with no gaps. RemoveAt(0) takes out the first item and then moves every other item along one place to fill the gap; Insert(0, x) moves every item along one place to make room. Inside a loop that happens on every pass, so a list of ten thousand items means ten thousand moves each time round.",
            "It gives the right answer either way, and is quick while the list is short. A queue that grows to thousands of items - a breadth-first search of a big graph, say - makes it the slowest line in the program.",
            "Use a Queue<T> for a list taken from at the front: Dequeue() takes the first item without moving the rest, and Enqueue adds " +
            "one to the end. To put items in front, a LinkedList<T> does it with AddFirst. Neither can be read by position with [ ], so " +
            "check what else the program does with the list first.",
            """
            var queue = new Queue<int>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                Console.WriteLine(node);
            }
            """),

        GuideFor(["analysis-connection-used-after-close"], "Using a socket after it is closed",
            "A Socket or a TcpClient has to be open to use it. Close() or Dispose() closes it - and so does the end of its using block - and every way to this line has already closed it.",
            "Using a closed socket throws an ObjectDisposedException.",
            "Finish with it before closing it, or connect a new one.",
            """
            using System.Net.Sockets;
            using System.Text;

            using var client = new TcpClient("example.org", 80);
            var stream = client.GetStream();
            stream.Write(Encoding.ASCII.GetBytes("HEAD / HTTP/1.0\r\n\r\n"));
            """),

        GuideFor(["analysis-connection-not-closed"], "A socket that is never disposed of",
            "A Socket or a TcpClient holds a connection over the network until it is disposed of. On one way out of this method it never is, and nothing else was given it to dispose of.",
            "The connection stays open until the program ends.",
            "Declare it with using, which disposes of it however the method ends.",
            """
            using System.Net.Sockets;

            static bool Reachable(string host)
            {
                using var client = new TcpClient(host, 80);
                return client.Connected;
            }
            """),

        GuideFor(["analysis-used-before-connect"], "Using a socket before connecting it",
            "new TcpClient() and new Socket(...) make a socket that is not connected to anything. It has to be connected - client.Connect(host, port) - before anything can be sent or received on it.",
            "GetStream() on a TcpClient that is not connected throws an InvalidOperationException, and Send or Receive on a Socket that is not, a SocketException.",
            "Connect it first, or make it connected by giving new TcpClient the host and port.",
            """
            using System.Net.Sockets;
            using System.Text;

            using var client = new TcpClient();
            client.Connect("example.org", 80);
            client.GetStream().Write(Encoding.ASCII.GetBytes("HEAD / HTTP/1.0\r\n\r\n"));
            """),

        GuideFor(["analysis-recursion-never-ends"], "A method that never stops calling itself",
            "A method that calls itself - recursion - needs a stopping point: a way through it that returns without calling itself again, and calls that get closer to it. This one has no such way: every way through it calls itself again, or calls a method that calls it back, so each call makes another.",
            "The calls never end: .NET ends the whole program with Stack overflow. - a try and catch around the call does not catch it.",
            "Give it a stopping point before the call, where it gives back an answer without calling itself, and make each call get " +
            "closer to it.",
            """
            static int Countdown(int n)
            {
                if (n <= 0)
                {
                    return 0;
                }
                Console.WriteLine(n);
                return Countdown(n - 1);
            }
            """),

        GuideFor(["analysis-integer-overflow"], "A sum too big for an int",
            "An int holds whole numbers from -2,147,483,648 to 2,147,483,647. Arithmetic on ints is worked out as an int, so a result past those limits does not fit: it wraps round, starting again from the other end. Storing it in a long afterwards does not help, as it has wrapped already.",
            "The number is wrong, with no error: days * 24 * 60 * 60 * 1000, with days 365, gave 1471228928, not 31536000000.",
            "Make the arithmetic a long from its first number - (long) before it, or an L after a number written out - so every step " +
            "after it is worked out as a long. Or put it in a checked block, which throws an OverflowException instead of wrapping.",
            """
            int days = 365;
            long millis = (long)days * 24 * 60 * 60 * 1000;
            Console.WriteLine(millis);
            """),

        GuideFor(["analysis-overwritten-before-read"], "A value worked out and then lost",
            "A variable holds one value at a time, so giving it a new value throws the old one away. Here the variable is given a value, and then - before any line reads it - given another, so the first value is never used. Most often the second line was meant for another variable, or the first value was meant to be used before it was replaced.",
            "Nothing stops: the program runs, but the work done for the first value is thrown away, and whatever was meant to happen with it does not.",
            "Use the first value before giving the variable another, give the second line a variable of its own, or take out the line whose value is never used.",
            """
            public static class Area
            {
                static int Measure(int width, int height)
                {
                    var result = width * height;
                    return result;
                }
            }
            """),

        GuideFor(["analysis-value-never-read"], "A value nothing reads",
            "A variable is only useful when something reads it. Here the variable is given a value - or is only ever added to - but no line after it reads it before the function ends, so the work done for it changes nothing the function gives back or does. Most often the line that should use it uses another name, or the value was meant to be given back or shown.",
            "Nothing stops: the program runs, but whatever the value was worked out for does not happen - a total is added up and never given back, or a reduced price is worked out and the full one returned.",
            "Use the value where it was meant to be used - give it back, show it, or pass it on - or take out the line when it is not needed. When a call is kept only for what it does, call it without giving what it gives back a name.",
            """
            static double Discounted(double price)
            {
                double reduced = price * 0.9;
                return reduced;
            }
            """),

        GuideFor(["analysis-total-replaced-each-time"], "A total replaced each time round instead of added to",
            "A total starts at 0 and is meant to collect something from every time round a loop. Here the loop gives it a new value with = each time, without using the value it had, so each time round throws the last one away.",
            "After the loop it holds only what the last time round gave - for 3, 4 and 5 it is 5, not 12 - and 0 when the loop never runs.",
            "Add to it each time round with +=, so every time round counts.",
            """
            static int OrderTotal(int[] prices)
            {
                int total = 0;
                foreach (int price in prices)
                {
                    total += price;
                }
                return total;
            }
            """),

        GuideFor(["analysis-inner-loop-shares-counter"], "An inner loop that counts with the outer loop's variable",
            "Two loops, one inside the other, are meant to count apart, but both use the same variable. The inner loop starts it again and leaves it wherever it stops, so the outer loop - or the lines after the inner loop - sees the inner loop's value, not its own.",
            "A counted outer loop carries on from where the inner loop stopped: for (i = 0; i < 3; i++) holding for (i = 0; i < 2; i++) runs its body once, not 3 times, and with i < 5 it never ends. In a loop over items, the lines after the inner loop read the inner loop's last value in place of the item.",
            "Give the inner loop a variable of its own - j for a counter, another name for an item - and use it inside the inner loop.",
            """
            static int Pairs(int count)
            {
                int i, j, total = 0;
                for (i = 0; i < count; i++)
                {
                    for (j = 0; j < count; j++)
                    {
                        total++;
                    }
                }
                return total;
            }
            """),

        GuideFor(["analysis-parameter-change-lost"], "A change to a parameter that the caller never sees",
            "A parameter holds a copy of what the caller passes. Giving it a new value inside the function changes only that copy, so when nothing in the function reads it afterwards, the change is lost as soon as the function returns.",
            "C# passes a copy of each parameter that is not ref or out, so a Reset(int count) that sets count = 0 leaves the caller's variable as it was.",
            "Give the new value back with return and assign it where the method is called, or make the parameter ref and pass the variable with ref.",
            """
            static void Reset(ref int count)
            {
                count = 0;
            }
            """),

        GuideFor(["analysis-count-out-of-step"], "A count left out of step",
            "A class keeps a list and a number saying how many it holds. One method changes both - push puts an item in and adds 1 - but this one changes only one of them, so afterwards the number no longer says how many items there are.",
            "Whatever trusts the number - a size, a test for empty, a loop over that many items - is wrong after this method runs: three pushes and a pop say 3 items where there are 2.",
            "Change both in every method that changes either - take 1 off the count where an item is taken out - or work the count out from the list whenever it is asked for.",
            """
            public int Pop()
            {
                var top = items[items.Count - 1];
                items.RemoveAt(items.Count - 1);
                size--;
                return top;
            }
            """),

        GuideFor(["analysis-flag-never-set"], "A flag a loop never sets",
            "A flag such as found starts false, and a loop is meant to set it when it finds what it looks for. Here nothing in the loop - or anywhere after it - sets it, so it is still false when the if after the loop tests it.",
            "The test after the loop decides nothing: if found never runs its branch, and if not found always does, so the program says it did not find what is there.",
            "Set the flag where the loop finds what it looks for - inside the loop's if - or test what the loop worked out instead.",
            """
            bool found = false;
            foreach (var mark in marks)
            {
                if (mark == wanted)
                {
                    found = true;
                }
            }
            if (found)
            {
                Console.WriteLine("present");
            }
            """),

        GuideFor(["analysis-parameter-ignored"], "A value passed in and never used",
            "A parameter holds the value the caller passes. Here the function gives the parameter a new value before any line reads the one it was passed, so whatever the caller passes is thrown away - the function works the same whatever it is given.",
            "Every caller gets the same answer whatever it passes: total_price(4, 3) gives 4, not 12. Often the line is a value for testing left in, or was meant for another variable.",
            "Take the line out, so the value passed is used - or, if a stand-in is wanted only sometimes, give it inside an if that reads the parameter first.",
            """
            static int TotalPrice(int price, int quantity)
            {
                if (quantity < 1)
                {
                    quantity = 1;
                }
                return price * quantity;
            }
            """),
        GuideFor(["analysis-property-broken"], "An assert or contract that can fail",
            "Debug.Assert - or a Code Contracts clause such as Contract.Ensures - is a promise the code makes about its values at that point. Axiom worked through every way to it exactly, the way a proof does, and found inputs for which the promise does not hold. The finding gives them, so you can call the method with them and see for yourself.",
            "Debug.Assert is checked only in a Debug build - a Release build leaves it out, so the wrong value carries on unnoticed - while Trace.Assert is checked in both. Code Contracts' clauses are checked as the program runs only once the Code Contracts rewriter, ccrewrite, has processed it.",
            "Run it with the inputs the finding gives. Then decide which is wrong: the code, which should keep the promise for those inputs, or the promise, which claims more than the code does - and change that one, or refuse those inputs where it starts.",
            """
            static int Clamp(int value, int low, int high)
            {
                if (low > high) throw new ArgumentException("low is above high");
                int result = Math.Min(Math.Max(value, low), high);
                Debug.Assert(low <= result && result <= high);
                return result;
            }
            """),

        GuideFor(["analysis-contract-impossible"], "Requirements no call can meet",
            "Contract.Requires says what a method needs from whoever calls it. Axiom found that this method's requirements contradict each other: no values meet all of them at once.",
            "No call can keep the contract - and nothing says so while the program runs unless the Code Contracts rewriter, ccrewrite, has processed it.",
            "Compare the requirements with each other - one is usually written the wrong way round, or names the wrong value - and keep only what it really needs.",
            """
            static int Take(int count)
            {
                Contract.Requires(count > 0);
                Contract.Requires(count < 100);
                return count;
            }
            """),

        GuideFor(["analysis-lock-released-twice"], "Exiting a lock that is not held",
            "Monitor.Enter takes a lock and Monitor.Exit gives it back, once each. Here every way to this Monitor.Exit has already given the lock back, and nothing took it again, so there is nothing left to give back.",
            "Monitor.Exit on a lock the thread does not hold throws SynchronizationLockException.",
            "Give the lock back exactly once for each time it is taken - a lock block does both for you, even when an exception is thrown.",
            """
            lock (gate)
            {
                total += amount;
            }
            """),

        GuideFor(["analysis-changed-before-refusing"], "Changing an object, then refusing the call",
            "This method changes one of the object's fields, and only afterwards checks whether the call was allowed, throwing an error if not. The error says the call was refused - but by then the field has already been changed, and nothing puts it back.",
            "A caller that catches the error carries on with an object left half-changed - an amount already taken away, a count already moved - so what it does next works from a wrong value.",
            "Check first, then change: work the new value out in a local variable, test whether the call is allowed with it, and store it in the field only once the check has passed.",
            """
            void Withdraw(int amount)
            {
                int remaining = balance - amount;
                if (remaining < 0) throw new InvalidOperationException("not enough money");
                balance = remaining;
            }
            """),

        GuideFor(["analysis-caller-unchecked"], "A result most places check for null, not checked here",
            "Most places that call this function check whether it gave back null before using what it gave. Axiom counted them - the finding says how many - and this place uses the result without that check, so it goes wrong in exactly the case the others guard against.",
            "When the method does give back null, using the result here throws NullReferenceException - in a case the rest of the program knew could happen.",
            "Check the result here too, as the other places that call it do, and decide what this place should do when there is nothing.",
            """
            User user = FindUser(name);
            if (user == null) return "unknown";
            return user.Email;
            """),
    ];
}
