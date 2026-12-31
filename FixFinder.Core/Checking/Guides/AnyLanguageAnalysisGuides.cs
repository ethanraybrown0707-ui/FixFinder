using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// What following every value through a program finds, said so that it holds of any language: for a finding in a language that has
/// no guide of its own for it. None names a language's words, its errors or its library, and none has an example, which would have
/// to be written in one - so a program is never explained as if it were written in another language.
/// </summary>
internal static class AnyLanguageAnalysisGuides
{
    private static GuideEntry Guide(string id, string title, string explanation, string why, string fix) => GuideFor([id], title, explanation, why, fix, "");

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        Guide("analysis-always-true", "A condition that is always true",
            "A condition is meant to decide between two things. Axiom followed the values to this point and found it is true every time the program gets here, so it decides nothing.",
            "The check does nothing, and whatever should happen when it is false never does. It usually means the logic is not quite what was intended.",
            "Check the comparison and which variable it tests - or take the check out, when what it says is already certain."),

        Guide("analysis-never-true", "A condition that can never be true",
            "A condition's code runs only when the condition is true. Axiom followed the values to this point and found that, however the program gets here, the condition is false - so code that runs only when it is true never runs.",
            "Whatever such code was meant to handle is not handled.",
            "Check the comparison and which variable it tests; one of two tests is often the wrong way round."),

        Guide("analysis-loop-never-runs", "A loop that never runs",
            "A loop checks its condition before its first pass. Here the condition is already false the very first time, so the loop's body is skipped completely.",
            "Whatever the loop was meant to do - count, total, search - never happens.",
            "Check the starting value and the comparison: often one is the wrong way round, or the variable should start somewhere else."),

        Guide("analysis-loop-never-ends", "A loop that never ends",
            "A loop keeps going until its condition becomes false. Nothing inside this loop changes anything the condition checks, so if the condition is true once, it stays true for ever.",
            "The program stops at this loop and never gets any further: it looks frozen until it is closed.",
            "Change what the condition tests inside the loop, or leave the loop from inside it."),

        Guide("analysis-loop-can-get-stuck", "A loop that can come back round with nothing changed",
            "A loop ends when its variables move far enough - low and high meeting, say. Here there is a situation where going round once leaves them exactly where they were, so every time round after it is the same. Axiom made sure that situation fits everything the loop's own code always keeps true.",
            "The program hangs - often only for particular inputs, such as two items left in a binary search.",
            "Make every way through the loop move its variables closer to the end - one past the middle, rather than onto it."),

        Guide("analysis-recursion-never-ends", "A function that never stops calling itself",
            "A function that calls itself - recursion - needs a stopping point: a way through it that returns without calling itself again, and calls that get closer to it. This one has no such way, so each call makes another.",
            "The calls never end: the program is stopped when there is no room left for more of them.",
            "Give it a stopping point before the call, where it gives back an answer without calling itself, and make each call get closer to it."),

        Guide("analysis-assert-always-fails", "An assertion that always fails",
            "An assertion says something that should be true at that point. Axiom followed the values to this line and found it is false every time the line is reached.",
            "Wherever assertions are checked, the program is stopped here every time; where they are not, it carries on with a value the code says cannot be.",
            "Check what it asserts; if that describes what should be true, the code before it is setting the value wrongly."),

        Guide("analysis-property-broken", "An assertion that can fail",
            "An assertion is a promise the code makes about its values at that point. Axiom worked through every way to it exactly, the way a proof does, and found inputs for which it does not hold. The finding gives them.",
            "With those inputs the promise is broken: the code after it works with a value it was told it could not have.",
            "Run it with the inputs the finding gives. Then decide which is wrong - the code, or the promise - and change that one, or refuse those inputs where they come in."),

        Guide("analysis-below-zero", "A number taken below what its type holds",
            "Some types of whole number hold nothing below 0. Axiom followed the values along one way through the code and found this subtraction can go below it.",
            "The answer is not one the type can hold, so the program stops here, or carries on with a very large number in its place.",
            "Check that there is enough to take away before taking it."),

        Guide("analysis-division-by-zero", "Dividing by something that can be zero",
            "Nothing can be split into zero parts, so a number divided by 0 has no answer. Axiom followed the values along one way through the code and found the number on the bottom of the division can be 0 by this line.",
            "What it does depends on the language and the kind of number: it can stop the program, or give a value that is no real number and spreads through everything worked out from it.",
            "Check the divisor first, and decide what the answer should be when it is 0."),

        Guide("analysis-index-out-of-range", "Asking for a position that does not exist",
            "A list has only as many positions as it has items. Axiom knows how long this one is at this point in the code, and the position asked for is not one of them.",
            "There is nothing at that position, so the program is stopped, or goes on with something that was never put in the list.",
            "Check the position against the list's length first, or work it out from the length."),

        Guide("analysis-null-used", "Using something that is not there",
            "A variable that refers to an object can refer to none at all: it was never given one, or a search gave back nothing. On one way through the code this value is still nothing when the line asks it for a part of itself.",
            "Nothing has no parts, so the line cannot do what it is for, and in most languages the program stops there.",
            "Check that it is there before using it, or make sure every way through the code gives it a real value."),

        Guide("analysis-empty-collection", "Taking an item from something empty",
            "Taking an item out of a collection needs one to be there. On the way through the code named here, the collection has nothing in it when the line runs.",
            "There is nothing to give back, so the program is stopped, or goes on without the item it needs.",
            "Check that it has items first."),

        Guide("analysis-not-a-number", "Converting text that is not a number",
            "Text can be turned into a number only when it is written as one: \"42\" can, \"forty-two\" cannot. The text here can never be read as a number.",
            "The conversion fails every time the line runs.",
            "Convert text that holds digits, and check what was typed or read before converting it."),

        Guide("analysis-type-mismatch", "Combining values of the wrong kinds",
            "Some values do not go together: a number cannot be asked how long it is. Axiom followed the values through the code and found that at this line they are certainly of kinds that cannot be used this way.",
            "The line cannot do what it is for, and fails every time it runs.",
            "Convert one side to the other's kind first, or use the variable that was meant."),

        Guide("analysis-wrong-arguments", "A call with the wrong arguments",
            "A function's definition lists the values it needs. This call gives it a different set - one missing, one too many, or one by a name it does not have.",
            "The call cannot be made as it is written.",
            "Give exactly the arguments the definition lists."),

        Guide("analysis-changed-while-looping", "A collection changed while a loop goes through it",
            "A loop goes through a collection one item at a time. Here the collection is changed before the loop has finished with it - perhaps under another name, or inside a function the loop calls, where it is easy to miss.",
            "What the loop has left to go through changes under it, so items can be missed, or the loop can stop with an error part-way.",
            "Loop over a copy, or collect what to change and change it after the loop."),

        Guide("analysis-contract-broken", "A call that breaks what the function checks for",
            "Some functions start by checking what they have been given and refuse anything they cannot work with. This call gives the function something its own check refuses.",
            "The function refuses the call every time, and does none of its work.",
            "Give the function an argument it accepts, or check the value before calling it."),

        Guide("analysis-contract-impossible", "Requirements no call can meet",
            "A requirement says what a function needs from whoever calls it. Axiom found that this function's requirements contradict each other: no values meet all of them at once.",
            "Every call breaks one of them.",
            "Compare the requirements with each other - one is usually written the wrong way round, or names the wrong value - and keep only what it really needs."),

        Guide("analysis-contract-strengthened", "An override that asks more than the method it replaces",
            "Code written for a base class calls its methods knowing only what the base class's contracts ask. This override asks for more, so code that keeps every rule of the base class can still give it values it says it cannot take.",
            "Code that was right for the base class goes wrong when it is given an object of the subclass.",
            "Make the override ask no more than the method it overrides, and handle the extra values inside it."),

        Guide("analysis-contract-weakened", "An override that promises less than the method it replaces",
            "Code written for a base class relies on what its methods promise. This override allows results the base class's promise rules out.",
            "Code that was right for the base class can go wrong when it is given an object of the subclass, because a result it relied on is no longer promised.",
            "Make the override promise at least what the method it overrides promises, and make sure it keeps that promise."),

        Guide("analysis-override-breaks-call", "An override the base class calls the wrong way",
            "A method in the base class calls another of the object's methods, and a subclass replaces that one with a method that takes different arguments. For an object of the subclass the replacement is the one called - with the arguments written for the base class's.",
            "The arguments do not fit the replacement, so the call goes wrong for every object of the subclass.",
            "Give the replacement the same parameters as the method it replaces, or give it a name of its own, so it no longer replaces it."),

        Guide("analysis-changed-before-refusing", "Changing an object, then refusing the call",
            "This method changes one of the object's fields, and only afterwards checks whether the call was allowed, giving an error if not. The error says the call was refused - but by then the field has already been changed, and nothing puts it back.",
            "A caller that deals with the error carries on with an object left half-changed, so what it does next works from a wrong value.",
            "Check first, then change: work the new value out in a local variable, test it, and store it in the field only once the check has passed."),

        Guide("analysis-caller-unchecked", "A result most places check for nothing, not checked here",
            "Most places that call this function check whether it gave back nothing before using what it gave. Axiom counted them - the finding says how many - and this place uses the result without that check.",
            "When the function does give back nothing, this place goes wrong in exactly the case the others guard against.",
            "Check the result here too, as the other places that call it do, and decide what this place should do when there is nothing."),

        Guide("analysis-resource-not-closed", "A file that is never closed",
            "Opening a file is like borrowing it: it has to be given back by closing it. On this way out of the function nothing closes it.",
            "The file stays open for longer than it is needed, so other programs may be refused it, and what was written to it may not all be saved.",
            "Close it on every way out, with whatever the language has for running a line however a block is left."),

        Guide("analysis-used-after-close", "Using a file after it is closed",
            "A file has to be open to read from it or write to it. Every way to this line has already closed it.",
            "Reading or writing a closed file fails every time the line runs.",
            "Do everything the file is needed for before closing it, or open it again."),

        Guide("analysis-connection-not-closed", "A connection that is never closed",
            "A database connection or a socket holds on to something outside the program until it is closed. On this way out of the function nothing closes it.",
            "It keeps hold of what it is connected to, and a program that does this over and over runs out of connections.",
            "Close it on every way out, with whatever the language has for running a line however a block is left."),

        Guide("analysis-connection-used-after-close", "Using a connection after it is closed",
            "A database connection or a socket has to be open to use it. Every way to this line has already closed it.",
            "Using a closed connection fails every time the line runs.",
            "Do everything needed with it before closing it, or connect again."),

        Guide("analysis-used-before-connect", "Using a socket before connecting it",
            "A new socket is not connected to anything. It has to be connected to an address before anything can be sent on it or received from it.",
            "Sending or receiving on a socket that is not connected fails every time the line runs.",
            "Connect it first."),

        Guide("analysis-finally-overrides", "Leaving a finally block early",
            "The finally block always runs as the try block ends, even when it ended with an error. Leaving the block early ends things right there, so an error the try raised is thrown away, and its own return value is replaced.",
            "Errors disappear without a trace, and a function gives back something other than what its try block did.",
            "Keep finally for cleaning up, and return from the try block instead."),

        Guide("analysis-sql-injection", "SQL built from what the user typed",
            "A database reads the SQL it is given as instructions. Pasting what someone typed straight into those instructions means that if they type SQL, the database obeys it.",
            "Typing ' OR '1'='1 can show every row, and worse can change or delete data.",
            "Keep the SQL fixed and pass the values separately, as parameters."),

        Guide("analysis-command-injection", "Running a command built from what the user typed",
            "A command built from what someone typed runs whatever that text makes of it, which can be more than the command that was meant.",
            "Whoever types the text can choose what the program runs.",
            "Keep the command fixed and pass what was typed as a separate argument, or check it against the values the program means to allow."),

        Guide("analysis-code-injection", "Running what the user typed as code",
            "The text given here is run as part of the program, and it is whatever the person running the program typed.",
            "Anything typed runs: it can read or delete files, or do anything else the program is allowed to.",
            "Read the text as the value it is meant to be - a number, a name - and check it, rather than running it."),

        Guide("analysis-repeated-search", "Searching from the start on every pass",
            "Looking for something in a list, or in a piece of text, means going through it from the start until it turns up. Doing that inside a loop means doing it again on every pass, so when the loop and the list both get ten times longer, the work gets a hundred times bigger.",
            "It is correct either way, and stays quick while both are small. It is the pattern that gets slow first as real data arrives.",
            "If the collection does not change inside the loop, put its items once, before the loop, in a set or a map, which answers in about the same time however many items it holds."),

        Guide("analysis-sort-in-loop", "Sorting the same list again on every pass of a loop",
            "The list is sorted inside a loop that never changes it, so every pass sorts the same items into the same order.",
            "It gives the right answer, and is quick while the list is short. With a long list and many passes, sorting it again each time is most of what the loop does.",
            "Sort the list once, before the loop. If something inside the loop does change it, sort it again only after that."),

        Guide("analysis-list-front-in-loop", "Taking from or adding to the front of a list in a loop",
            "A list keeps its items one after another with no gaps, so taking out the first item, or putting one in front, moves every other item along one place. Inside a loop that happens on every pass.",
            "It gives the right answer either way, and is quick while the list is short. With thousands of items it can be the slowest line in the program.",
            "Use a queue, which takes from the front without moving the rest, or add to the end and reverse the list once afterwards."),

        Guide("analysis-overwritten-before-read", "A value worked out and then lost",
            "A variable holds one value at a time, so giving it a new value throws the old one away. Here the variable is given a value, and then - before any line reads it - given another, so the first value is never used.",
            "Nothing stops: the program runs, but the work done for the first value is thrown away, and whatever was meant to happen with it does not.",
            "Use the first value before giving the variable another, give the second line a variable of its own, or take out the line whose value is never used."),

        Guide("analysis-value-never-read", "A value nothing reads",
            "A variable is only useful when something reads it. Here the variable is given a value, but no line after it reads it before the function ends, so the work done for it changes nothing the function gives back or does.",
            "Nothing stops: the program runs, but whatever the value was worked out for does not happen.",
            "Use the value where it was meant to be used - give it back, show it, or pass it on - or take out the line when it is not needed."),

        Guide("analysis-parameter-ignored", "A value passed in and never used",
            "A parameter holds the value the caller passes. Here the function gives the parameter a new value before any line reads the one it was passed, so whatever the caller passes is thrown away.",
            "Every caller gets the same answer whatever it passes. Often the line is a value for testing left in, or was meant for another variable.",
            "Take the line out, so the value passed is used - or, if a stand-in is wanted only sometimes, give it inside an if that reads the parameter first."),

        Guide("analysis-parameter-change-lost", "A change to a parameter that the caller never sees",
            "A parameter is the function's own variable. Giving it a new value inside the function leaves the caller's as it was, so when nothing in the function reads it afterwards, the change is lost as soon as the function returns.",
            "Nothing stops, and the caller goes on with the value it had.",
            "Give the new value back from the function and assign it where the function is called."),

        Guide("analysis-total-replaced-each-time", "A total replaced each time round instead of added to",
            "A total starts at 0 and is meant to collect something from every time round a loop. Here the loop gives it a new value each time without using the value it had, so each time round throws the last one away.",
            "After the loop it holds only what the last time round gave - for 3, 4 and 5 it is 5, not 12 - and 0 when the loop never runs.",
            "Add to the value it had each time round, so every time round counts."),

        Guide("analysis-inner-loop-shares-counter", "An inner loop that counts with the outer loop's variable",
            "Two loops, one inside the other, are meant to count apart, but both use the same variable. The inner loop starts it again and leaves it wherever it stops, so the outer loop - or the lines after the inner loop - sees the inner loop's value, not its own.",
            "The outer loop runs the wrong number of times, or the lines after the inner loop work with the wrong value.",
            "Give the inner loop a variable of its own, and use it inside the inner loop."),

        Guide("analysis-declaration-hides-outer", "A variable declared again inside a block",
            "A line inside a block declares a variable with the name of one outside it, so it makes a new variable instead of giving the outer one a value. The new one is gone when the block ends.",
            "The lines after the block read the outer variable, which never changed.",
            "Write the line inside the block as an assignment, without declaring the variable again."),

        Guide("analysis-flag-never-set", "A flag a loop never sets",
            "A flag such as found starts false, and a loop is meant to set it when it finds what it looks for. Here nothing in the loop - or anywhere after it - sets it, so it is still false when it is tested after the loop.",
            "The test after the loop decides nothing: the program says it did not find what is there.",
            "Set the flag where the loop finds what it looks for, or test what the loop worked out instead."),

        Guide("analysis-count-out-of-step", "A count left out of step",
            "A class keeps a list and a number saying how many it holds. One method changes both, but this one changes only one of them, so afterwards the number no longer says how many items there are.",
            "Whatever trusts the number is wrong after this method runs: three pushes and a pop say 3 items where there are 2.",
            "Change both in every method that changes either, or work the count out from the list whenever it is asked for."),

        Guide("analysis-circular-import", "Files that load each other in a circle",
            "Two files each need the other to be loaded first, so one of them is used while it is only part way through being loaded, and does not have everything in it yet.",
            "The one used too early is missing what the other needs, so the program fails, or goes on with something that is not there.",
            "Put what both need in a file of its own that loads neither of them."),

        Guide("efficiency-repeated-calls", "Working out the same answer again and again",
            "A function that calls itself twice calls itself again from each of those calls, and so on down, and most of those calls are for values it has already worked out.",
            "It gives the right answer, but each step up multiplies the calls, so a value only a little bigger takes far longer.",
            "Keep each answer the first time it is worked out, and give that back when the same values come again. That is right only for a function that gives the same answer for the same values every time and changes nothing else."),

        Guide("analysis-data-race", "Shared data used without the lock that guards it",
            "One thread takes a lock while it changes a shared value, but another uses the value without taking it - so the lock stops nothing. A lock only helps if every piece of code that uses the value takes the same one.",
            "Changes can be lost and totals come out wrong - differently from one run to the next.",
            "Hold the same lock everywhere the data is used."),

        Guide("analysis-lost-update", "An update two threads can lose",
            "Changing a shared value takes steps: read it, work out the new one, store it. When two threads do this at once, both can read the same old value, and the second to store throws the first's change away.",
            "Counts and totals come out too low - differently from one run to the next, so it can pass every test and still go wrong.",
            "Do all the steps while holding one lock, or use a kind of value whose update is a single step."),

        Guide("analysis-lock-order", "Locks taken in opposite orders",
            "Two threads each need the same two locks, and take them in opposite orders. If each gets its first lock at the same moment, each waits for the other's for ever.",
            "The program freezes - a deadlock - and only sometimes, when the timing lines up.",
            "Always take the locks in the same order everywhere."),

        Guide("analysis-lock-cycle", "Locks waited for in a circle",
            "Several threads each hold one lock while waiting for the next, and the last waits for the first. If they all get that far at once, none can go on.",
            "The program freezes - a deadlock - and only sometimes, when the timing lines up.",
            "Put the locks in one order, and always take them in it."),

        Guide("analysis-lock-not-released", "A lock that is not given back",
            "A lock taken has to be given back on every way out. On this way nothing gives it back.",
            "The next thread to want it waits for ever, so the program freezes.",
            "Give it back however the block is left, with whatever the language has for that."),

        Guide("analysis-lock-released-twice", "A lock given back when it is not held",
            "A lock can be given back only while it is held. On this way through the code it has already been given back.",
            "Giving back a lock that is not held is an error, or lets another thread in while the lock is meant to keep it out.",
            "Give the lock back once for each time it is taken."),

        Guide("analysis-lock-reacquired", "Taking a lock that is already held",
            "The thread already holds this lock when it asks for it again. Unless it is a kind that can be taken twice, the thread waits for itself.",
            "It waits for ever, so the program freezes there every time.",
            "Take the lock once, in the outer function, or use a kind the same thread can take again."),

        Guide("analysis-join-before-start", "Waiting for a thread that was never started",
            "Waiting for a thread to finish only makes sense once it has been started. On this way through the code it has not been.",
            "The wait fails, or is over at once with none of the thread's work done.",
            "Start the thread before waiting for it."),

        Guide("analysis-read-before-join", "Reading a thread's result before it has finished",
            "The program starts a thread and reads what it is working out without waiting for it to finish.",
            "What is read may be the old value or half of the new one - differently from one run to the next.",
            "Wait for the thread to finish before reading what it worked out."),

        Guide("analysis-run-not-start", "Calling a thread's work instead of starting it",
            "The line calls the function the thread is meant to run, so the work is done there and then by the thread already running, and the new one is never started.",
            "Nothing happens at the same time as anything else: the program waits for the work to finish before going on.",
            "Start the thread, which runs the work on a thread of its own."),

        Guide("analysis-thread-started-twice", "Starting a thread twice",
            "A thread can be started only once. On this way through the code it has already been started.",
            "The second start is an error, and the work is not done again.",
            "Make a new thread for each time the work has to be done."),

        Guide("analysis-stale-read", "A value read without the lock its writers take",
            "One thread changes the value while holding a lock, and this line reads it without taking the lock.",
            "It can read an old value, or one that is part-way through being changed.",
            "Take the same lock to read the value."),

        Guide("analysis-wait-not-in-loop", "Waiting once for something that may not be so yet",
            "A thread waiting to be told something has changed can be woken when it has not. Here it checks once before waiting and not again after.",
            "It can go on as if the change had happened, and use something that is not there yet.",
            "Wait inside a loop that checks the condition again each time it wakes."),

        Guide("analysis-wait-without-lock", "Waiting on a lock that is not held",
            "Waiting to be told of a change, and telling others of one, can be done only while holding the lock it goes with. Here the lock is not held.",
            "The call fails every time it runs.",
            "Take the lock around both the wait and the change it waits for."),
    ];
}
