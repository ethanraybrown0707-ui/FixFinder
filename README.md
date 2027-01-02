# Axiom

[![tests](https://github.com/ethanraybrown0707-ui/FixFinder/actions/workflows/tests.yml/badge.svg)](https://github.com/ethanraybrown0707-ui/FixFinder/actions/workflows/tests.yml)
[![test count](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fethanraybrown0707-ui%2FFixFinder%2Fmain%2F.github%2Fbadges%2Ftests.json)](https://github.com/ethanraybrown0707-ui/FixFinder/actions/workflows/tests.yml)
[![Licence: MIT](https://img.shields.io/badge/licence-MIT-blue.svg)](LICENSE)

Axiom was called FixFinder until version 6.3. Its code, its projects and this repository keep that name.

Axiom checks a program's **syntax and logic at the same time** and explains every mistake it finds, this program
first: what happened and on which line, its cause in this program, the most likely fix and how sure Axiom is of it,
the exact code to change, why Axiom thinks so - and only then what this kind of mistake is in general.

There is no AI in it. Every check is ordinary code you can read: compiler and interpreter output, rules that work a fix
out from an error message, patterns that recognise mistakes in the code itself, and a search that tries small changes
until the program prints what it should. Axiom changes none of your code unless you press **Apply fix** on a
finding, and it offers that only for a small fix it is certain of - one that made a copy of the program print what you
said it should - keeping the file as it was first. The only other thing it writes into a project is what restoring the
project's libraries writes, when you turn that on.

Axiom is for Windows, Linux and macOS, with one window and one engine for all three: *On Linux and macOS* says what is
different there.

## Using it

1. **Choose a program.** In **Analyse**, drop the file on the window, or press **Open file** and pick it, and it is
   analysed straight away, as the language its name says - `.py` as Python, `.java` as Java, and so on; a file whose name
   says no language Axiom checks is run as its kind of file is run. **Findings** opens when it is done, and
   **Analyse again**, in **Analyse**, analyses it again after a change. When the file is hard to find, press **Paste code**,
   paste the program's code into the box and press **Analyse code**: its language is worked out from what only that
   language writes - `System.out.println`, `#include <iostream>`, a `def` line ending in `:` - and when the code shows no
   language more than another, Axiom asks for it in the box above the code rather than guessing. **Open folder**, or a
   folder dropped on the window, analyses every program in a folder, and **Clone repository** clones a git repository and then
   analyses its folder. How far an analysis goes is the **Depth** under them - see *The pages*, below.
2. **Both checks run at once.** The program is compiled if it needs to be, and run, while its code is read for logic
   mistakes. Which version of its language it needs is worked out from its project and its own code - there is nothing
   to choose.
3. **Optionally, say what it should print.** Arguments, the input to type and the expected output go in the boxes under
   **Test inputs and expected output**, and **Add another test** adds more. With them, a program that runs but prints the wrong thing is caught
   too, and the change that makes it right is searched for.
4. **Read the report.** It has two tabs, laid out the same way. **Problems** lists what is wrong, and its filters show
   every problem, or only the errors, warnings or suggestions. **Speed** lists ways the program could do less work
   as its data grows - none of them is a mistake. Every finding is explained for someone new to programming, in plain
   words, and always in the same order, this program first: the **summary**; the **cause**, in the program's own names
   and lines; the **most likely fix**, with its **fix confidence** - how sure Axiom is of the change, which is not
   how sure it is of the finding - said in the program's own names too: when no change was worked out for the code
   and the fix is general advice for the kind of mistake, it follows the line it is for, as written - *Line 2 is
   `print(grades[2])`.* - and the advice itself names nothing the program may not have (a test checks that no guide's
   fix writes, as code, a name its example made up); the exact code to change; **why Axiom thinks this**, as a list
   of what it saw, each marked - with, for a Python program that stopped, or a Java, Kotlin, Scala, JavaScript, TypeScript, C#, Go, PHP, Dart, Lua,
   Ruby, Perl, Rust or C program that stopped on a missing value, or a PowerShell script that printed an error on $null,
   a **variable timeline** of what each variable held, line by line; and then
   **Learn more** - what this kind of mistake is, why it matters, and **step by step**: the file and line to go to, with
   the code on it, what happened there, making the change and checking it again. Where the language said something about it,
   **what it said** is shown as it said it, with how to read a message of that kind, part by part; the programming words
   the finding uses - index, exception, divisor - are each explained in a sentence; and **Next time** gives a habit that
   stops this kind of mistake happening again. The corrected code waits behind **Show the corrected code**, so
   the fix can be tried first and compared after - the lines it changes side by side, as they are now beside as the fix
   leaves them - with **Copy code** above it. That is **Learn**, at the top of **Fix Studio**; **Fix**, beside
   it, shows the corrected code of each finding straight away, for when the fix is what is wanted. The explanations are
   the same in both, a finding's own Show and Hide still work, and the choice is kept for next time. Under the lines a
   fix changes, **Apply fix** writes it into the file - offered after a full check of a program chosen as a
   file, and only for a fix Axiom is certain of, which its **Fix confidence** says only when a copy of the
   program with it printed what you said the program should print, under **Test inputs and expected output** - running
   without the error is only likely, as the program may still go wrong after it - and that takes out 3 lines or fewer
   and puts in 3 or fewer. Not for pasted code or a notebook, nor for a change that only stops the failure.
   The file is written as the copy that worked was, with its own line endings; first, the file as it was is kept in
   Axiom's data folder, under `backups\fixes`. Where the fix engine made the exact change when the program was checked,
   a file changed since then is still fixed if the change's own code is found again round it - moved by lines added
   above, say - and otherwise left alone; without one, a file changed since the check began is left alone. The program
   is then checked again, and the notes say what was applied and where the old file is kept. **Undo last fix**, at the
   top of **Fix Studio**, puts every file the last applied fix wrote back as it was - only while each is still as the fix
   left it - and checks the program again. Where the same misspelt name is written in more of the program's files,
   **Apply it in all N files** changes every one together, once that change was checked in a copy of the whole program -
   see [How a fix is checked](#how-a-fix-is-checked). Under it, the idea
   behind the mistake is named and spelled out. **More detail** holds how it was found, the lines that decide it, what
   calls the function it is in, how the fix was checked and where it came from. **Search online** looks the error up on GitHub and Stack Overflow,
   and in the official Python, Microsoft and Java documentation, and **Show in folder** opens the program's folder. In **History**, under **Reports**, **Copy as text** copies every finding as plain text,
   and **Web page** saves the whole report as a web page to keep, print or hand in: every finding with all the window
   shows of it, the notes, how the program was built and run, what it printed, and how this check compares with the last
   one. The page holds everything it shows, runs no script and fetches nothing, so it opens the same on any computer;
   anything taken from the program is shown as text, never run.
   When a program is checked again, the report says how this check compares with the last one of it - how many of the
   last check's findings are fixed, and how many of this check's are new or still there - and marks each finding **New**
   or **Still there**. A finding is known again by what it is, its file and the code of its line, so lines put in above it
   leave it the same finding, and changing its line fixes it or makes it another. A crash or a wrong answer is found only
   by running the program, so when it did not run this time, those found last time are said not to have been looked
   for, rather than fixed. Axiom's history keeps a fingerprint of each finding - a hash, never the code - so the fixed
   ones are named only for a check made since Axiom was opened; after that, they are counted.
   A finding still there says, when its mark is pointed at, how many checks in a row have found it, from the history -
   *Found by each of the last 4 checks of this program, since 2 days ago* - a check in which the program did not run
   neither counting for a crash nor ending its row; and once a program has been checked three times, the report gives
   its problems over its last checks, up to eight, oldest first - *Problems in the last 5 checks of this program,
   oldest first: 7, 5, 5, 3, 2.* The saved report says both.
   A kind of mistake this check found that you keep making is said too - one made three times or more in the last 30
   days, or in another program as well as this one - at most three, those made most often first, with the habit that
   stops it: *Where a statement ends has turned up 4 times in this program in the
   last 30 days. What stops it: End each statement with its semicolon as you finish typing it...* A mistake counts
   once however many checks found it - the same unfixed `;` seen by five checks is one - while a `;` missed on another
   line, or missed again after it was put right, is another. Small slips are each given their kind: an unclosed
   bracket or quote, a missing `;`, `:` or `}`, a name in the wrong case or misspelt, `=` where `==` was meant. For
   this the history keeps the idea behind each finding - `OFFBYONE`, `DIVZERO` - never the finding or its code; a
   mistake taught only as reading what went wrong is not said, and the saved report says it under *What keeps turning
   up*.
   The report also gives the code's **health**, out of 100: 100 with no problem found, and less for each problem - an
   error 20, 15 or 10, a warning 8, 6 or 4, and a suggestion 2, 2 or 1, as Axiom is certain of it, thinks it likely
   or thinks it possible - never below 0, with efficiency findings taking nothing off, and with what each kind took
   off: *Health 67 out of 100: 1 error Axiom is certain of took off 20; 2 warnings Axiom thinks likely took off
   12, 6 each; 1 suggestion Axiom thinks possible took off 1.* The points are Axiom's own choice, not worked out
   from any study of programs. They follow what each severity means: an error - the program fails, or gives the wrong
   answer - takes off most, a warning - it works, but not reliably, or not as intended - two fifths of that, and a
   suggestion - it works, and there is a better way - a tenth; a finding thought likely takes off three quarters of
   what a certain one does and one thought possible half, rounded to whole points; five certain errors take a program
   to 0. It is given after a full check, not when the code is only read again on a save, and in the saved report and
   on the command line, as a `health:` line, too.
5. **Keep working on it.** Once a program chosen as a file has been checked, Axiom reads its code again every time it
   is saved - the logic patterns and every analysis - and updates the report. It does not compile or run the program
   then, and the report says so; press **Analyse again** to do that. Code that does not read as its language at all is
   noted rather than reported as having no mistakes.

**Restoring a project's libraries** is off unless you turn it on, in **Settings**, under **Storage and libraries**, as **Restore
a project's missing libraries**: **Never** - the choice for anybody who has not made one - **Ask me first**, or
**Automatically**. A check itself never downloads anything. When it is on, and the project's `requirements.txt`,
`package.json`, `go.mod` or `pubspec.yaml` - in the program's folder, or one above it up to the project's own - names
libraries that are not on this computer, they are restored before the program is checked, with the project's own tool.
Asking says which are missing, which tool would download them from where, where they would go, the commands it would
run, and that a package can run its own install or build scripts on this computer while it is installed - so restore
only a project you trust. Each was run here, and the program then ran with what it restored: pip installs into the
project's own environment, and when it has none makes one, `.venv`, beside `requirements.txt`, which can also use what
the Python on this computer has installed; npm installs into `node_modules`, with `npm ci` when there is a
`package-lock.json` and otherwise `npm install`, told not to write one; `go mod download all` fills Go's module cache
and writes the checksums into `go.sum`; and `dart pub get` fills pub's cache and writes `.dart_tool\package_config.json`
and `pubspec.lock`. Which are missing is worked out first: a requirement Python's `importlib.metadata` cannot find, a
package with no folder in `node_modules`, a module not in Go's module cache or not in `go.sum`, a package not in
`package_config.json`. A note in the report says what was done - restored, with what the tool said; not restored, and
why, quoting the tool's error; or what is missing while restoring is off. A `.venv` made for a restore whose pip then
failed is left in place, and used from then on, as it can still use what the Python on this computer has. From a
folder's check, each project is asked about once. From the command line, `--restore never|ask|auto` chooses for one
check, and `ask` with nobody at the terminal to answer - an editor running it - downloads nothing. A Ruby `Gemfile` is
not restored, as `bundle install` would put the gems into the Ruby on this computer, for every program; nor are Rust's
crates or C#'s NuGet packages, as Axiom builds Rust with `rustc` and C# with `csc`, which would not use them; nor
Maven, Gradle or Composer projects, as none of those tools was here to try it with.

**Try these inputs**, under the notes, shows what each way through a program does: for a Python, Java or C# program
whose first code - a Python or C# file's top-level code, a Java `main` or a C# `Main` - goes different ways on what is
typed, Axiom follows each way, works out answers that take it, and runs the program with each - as the check runs it, in
its own folder, a Java or C# program once it has built - showing what each printed, and what stopped it. For `score =
int(input())` and `if score >= 70` ... `elif score >= 50` the answers are 70, 50 and 0, and the three runs printed A, B
and Fail; for `total // people`, people 0 stopped with ZeroDivisionError and -1 printed a share. A Java `main` that
reads both with a Scanner's `nextInt()` and prints `total / people` gets the same two: 0 then 0 stopped with
ArithmeticException: / by zero, and 0 then -1 printed `Each gets 0`. Then it tries the edges between the ways: for each
whole number of a way's answers, the one below it and the one above it, when the answers with it take another way - by
the ways' own conditions - and are not tried already, at most 6. The grades are tried with 69 and 49 as well - *69 - one
below 70, where the way changes* - which printed B and Fail; and written `score > 70` where `>=` was meant, the way to A
starts at 71, so 70 is tried as the edge one below it, and printed B - which is what shows the line out by one. What is
typed is what `input()`, `Console.ReadLine()` and a Scanner's or a reader's `next`, `nextInt`, `nextDouble`, `nextLine`
or `readLine` give. It is closed until opened, and in a saved report and on the command line too. It is only for a
program that asks all its questions in straight-line first code - asked in a loop, a branch or another function, an
answer could go to the wrong question - and it is left out when nothing typed decides the way, or every input printed
the same. A run Windows would not start, or one that asked for more than it was given, is left out as well.

**What the code looks like**, under the notes too, says which algorithm a function is written as, read from the
shape of its code in Python, Java, JavaScript, C#, C, C++ and Go: a binary search, a linear search, a bubble sort,
a selection sort, an insertion sort, a search for the largest or the smallest item, a reversal, a prime test, a
leap-year test, a factorial, Euclid's greatest common divisor, the Fibonacci numbers, a merge of two lists in
order, a test of whether a list is in order, a palindrome test, an average or a test of whether a number is even or
odd - those two by their names as well - each said in the code's own names - a Java list's `get`, `set` and
`equals` and a string's `charAt` read as an array's indexing and `==`, and `Collections.swap` as a swap, and said
as they are written - with what that kind of code needs or costs - *`find` looks like a binary search: it keeps a
range from `low` to `high`, looks at its middle, `mid`, compares `items[mid]` with what it looks for, and moves
`low` or `high` past the middle, halving the range each time round. A binary search looks at no more than about
log2(n) items of n, but finds what it looks for only in a list that is in order.* It is closed until opened, and in
a saved report and on the command line, as `algorithm:` lines, too. In a Python or JavaScript program each one is
tried as well, from a copy of its file's definitions alone, and in a Java program a static method over an `int[]`,
a `List<Integer>` or an `ArrayList<Integer>` - or a `String`, for a palindrome test - from a small class compiled
beside a copy of its file: a sort is called with 10 lists of Axiom's own - empty, of one item, in order, in reverse
order, with repeats and below zero - and has to give each back as the same items in order, smallest or largest
first; a search is called with 6 lists in order - a linear search with one out of order too - and every value in
them and some that are not, and has to find each that is there and none that is not, a binary search that misses
being tried again on the lists in reverse order, which it may be written for; a search for the largest or smallest
is called with 9 lists, never empty - all below zero, all above zero, with repeats - and has to give back each
one's largest, or smallest, item; and a prime test is called with every number from 0 to 30, and has to say rightly
which are prime - its first wrong answer shown with why, *4 is 2 times 2* - and a leap-year test, one asking
whether 4 divides a year and whether 100 or 400 does, or one named for leap years asking whether 4 does, is called,
when every answer it gives back is a yes or a no, with 10 years - 2024, 2023, 2000, 1900, 2100, 2400, 1996, 2019,
1600 and 1800 - and has to say rightly which are leap years: *100 divides 1900 and 400 does not, so it is not a
leap year* - and a factorial, a function of one number that multiplies a product by each number up to it, or gives
back the number times itself called with one less, is called with every number from 1 to 10, and then 0, and has to
give back each one's factorial: *Called with 0, `factorial` stopped with RecursionError: maximum recursion depth
exceeded - but 0 factorial is 1, the product of no numbers at all.* - and a reversal, in place by swapping the
items at the two ends of a list and moving in, or into a new list given back, is called with 10 lists - empty, of
one item, of odd and even lengths, with repeats and below zero - and has to give each back in the opposite order:
*Called with [1, 2], `reverse` gave back [1, 2] - reversed, it is [2, 1].* - and Euclid's greatest common divisor
of two numbers, taking the remainder of one divided by the other until there is none, is called with 10 pairs -
each way round, with a divisor in common and with none, the same number twice, and with 0 - and has to give back
the greatest number dividing both: *Called with 12 and 18, `gcd` gave 0 - but the greatest number dividing both 12
and 18 is 6.* - and the Fibonacci numbers, kept as a pair whose sum is the next, or worked out by calling itself
with one less and two less, are called with every number from 1 to 10 and, as courses start them in different
places, have to start as one of them does - 0 and 1, 1 and 1, or 1 and 2 - and give back each after as the two
before it added: *Called with 3, `fib` gave 4 - but it gave 1 for 1 and 2 for 2, and each Fibonacci number is the
two before it added, so it should be 3.* - and a merge of two lists in order, which compares the item it is at in
each and puts one in a result while both have items left, is called with 11 pairs of lists in order - empty, of one
item, one running out before the other either way round, with the same item in both and below zero - and has to
give back every item of both, in order: *Called with [1] and [], `merge` gave back [] - [1] is left out; merged in
order, it is [1].* - and a test of whether a list is in order, comparing each item with the next and saying no at
the first pair its comparison calls out of order, is called with 12 lists - empty, of one item, in order, and out
of order at the start, in the middle and at the very end - and has to say which are in order by that comparison of
its own, > for never going down, >= for always going up: *Called with [2, 1], `is_sorted` gave True - but in it 2
is followed by 1, and 2 > 1 is what its own test calls out of order.* - and a palindrome test, comparing the
letters at the two ends of a word in towards its middle and saying no at the first pair that differ, is called with
12 words - of one letter up to seven, palindromes of odd and even lengths, and words that differ at their ends or
only in towards the middle, the empty word left out, as whether it is one is a course's choice - and has to say
which read the same backwards: *Called with 'ab', `is_palindrome` gave True - but 'ab' backwards is 'ba', so it is
not a palindrome.* A call stopped by a position past the end of the word is wrong too; one stopped any other way -
code written for a list it adds to, given a word - is not judged. And an average - a function whose name says it
gives one, with average, mean or avg among its words, but not a geometric, harmonic, weighted, moving or rolling
mean, a median or a mode - of one list whose items it adds up, with `sum` in Python or a loop adding each to a
total, is called with 7 lists, never empty - of one item and more, with averages with a fraction and without, below
zero, and last the largest int with 1, whose total a Java int cannot hold - and has to give back each one's
average, its items added up and divided by how many there are: *Called with [2, 4], `average_mark` gave 6 - the
items added up, not divided by how many there are - but the average of [2, 4] is 3*, or, for one dividing whole
numbers, *Called with [7, 8], `mean` gave 7 - the average with its fraction dropped - but the average of [7, 8] is
7.5*, or, for a Java one keeping its total in an int, *Called with [2147483647, 1], `Stats.mean` gave -1073741824 -
its total went past the largest an int holds, 2147483647, and wrapped round to -2147483648 - but the average of
[2147483647, 1] is 1073741824.* A Java one is called only when it is declared to give back a `double` or a `float`;
one declared to give back an `int` was written to give the whole number. And a test of whether a number is even, or
odd - named for one, with even or odd among its words and not both, of one number whose remainder after dividing by
2 it takes, every answer a yes or a no - is called with the numbers from 0 to 10 and from -1 to -5, and has to say
rightly which are: *Called with -1, `isOdd` gave false - but -1 is odd, and in JavaScript -1 % 2 is -1, not 1.* In
Java and JavaScript the remainder of a number below zero is below zero too, so an odd test of `n % 2 == 1` is wrong
for every odd number below zero there, and right in Python, where -1 % 2 is 1. What happened is said under it, and
a list it gets wrong is a finding, certain as it was seen, with the shortest such list and what came back - *Called
with [2, 1], `bubble` gave back [2, 1], which is not in order - in order it is [1, 2].* A Python sort that gives
every list back in order is called again with lists of 8, 16, 32, 64 and 128 items, in reverse order, already in
order and shuffled - by a Fisher-Yates of a fixed seed, so the order is the same on every run - each item counting
every comparison made with it, and the counts are said beside what its trials showed, with the formula of the
length n they all fit - n(n-1)/2, (n-1)^2, n^2, n(n+1)/2, n-1, n or 2(n-1) - or else how many times as many the
last doubling took: *Its comparisons counted, with lists in reverse order of 8, 16, 32, 64 and 128 items it
compared items 28, 120, 496, 2,016 and 8,128 times - n(n-1)/2 each time, so 499,500 for 1,000 items and
499,999,500,000 for 1,000,000 items if it keeps to it, with lists already in order 7, 15, 31, 63 and 127 times -
n-1 each time, so 999 for 1,000 items and 999,999 for 1,000,000 items if it keeps to it, and with the same lengths
shuffled in an order of Axiom's own 18, 86, 273, 1,017 and 3,754 times - about 3.7 times as many each time the list
doubled.* Then Python's own `sorted` is counted on the same lists, the same way, and said after it - what a sort
Python itself makes does with them: *Python's own sorted, given the same lists, compared items in reverse order 7,
15, 31, 63 and 127 times - n-1 each time, ..., in order 7, 15, 31, 63 and 127 times - ..., and shuffled 15, 48,
122, 303 and 743 times - about 2.5 times as many each time the list doubled.* sorted's counts are those of the
Python that runs it: those are Python 3.13's, and Python 3.12, on GitHub's runner, made 14, 46, 120, 300 and 736
for the same shuffled lists. They are the counts for those lists, not a proof for every list, and what a formula
gives for 1,000 and 1,000,000 items is worked out from the formula, not counted. A Python linear or binary search
the trials found right is counted the same way, looking in lists in order of 8 to 128 items for a value none of
them holds, with log2(n) and its multiples among the formulas, worked out for 1,024 and 1,048,576 items, where log2
is a whole number: *it compared items 8, 10, 12, 14 and 16 times - 2(log2(n)+1) each time, so 22 for 1,024 items
and 42 for 1,048,576 items if it keeps to it*; counts no formula here fits that grow by the same each time the list
doubles say by how much; a JavaScript or Java sort is not counted. A Python or Java call still going after 2
seconds ends the trial, as does a JavaScript run still going after 10, and nothing is said of it; a JavaScript ES
module is not tried. Recognising is not checking: code that looks like a binary search can still be a wrong one,
which is what the logic checks look for. Code of a similar shape that is none of them - a times table, a count, a
square root found by halving, the days in February worked out by the leap-year rule, a product of a list's items, a
power, a product of every second number, a partition swapping from both ends, a rotation, a copy shifted by one, a
least common multiple, a total of remainders, a number cut down by remainders alone, a sum of digits, a running
total, a number doubled, a sum counted down, the items two lists have in common, the larger of each pair, two lists
zipped together, a test for an item the same as the next, the position of the first drop, a test of the gaps
between items, a word compared with another backwards, a count of the pairs in a word that differ, a test that
every letter is the same as the next, a mean of another kind - geometric, weighted, moving - a median, a mean
squared error, a function named for an average that adds nothing up, and one named for both even and odd - is
recognised as nothing.

**Pairs that undo each other** are said there too: two functions in the same file, and in the same class or both outside
any, whose names are written there once and start with as many underscores, named for one thing and its undoing -
`encrypt` and `decrypt`, `encode` and `decode`, `encipher` and `decipher`, `compress` and `decompress`, `serialize` and
`deserialize`, `pack` and `unpack`, `escape` and `unescape`, `to_roman` and `from_roman`, or `int_to_roman` and
`roman_to_int` - read from their names, not their code. In a Python or JavaScript program each pair is tried as well,
from a copy of its file's definitions alone, and in a Java program a pair of static methods of one class taking and
giving back an `int` or a `String`: the first is called with 9 words of Axiom's own - lower-case letters alone, from
one letter to the whole alphabet, one of them a letter twelve times over - each with the key 3 and then 25, or with the
word key, when both take a key by the same name, or else with the words and then 10 numbers from 1 to 3999; and the
second is called with what the first gave back, and has to give back what the first was given. A kind of input on which
at least three came back, and none came back wrong, is the kind the pair is written for, and nothing is found; only when
no kind came back right is the first input that came back wrong a finding, certain as it was seen: *Called with 'a' and
3, `encrypt` gave back 'd', and given that and 3, `decrypt` gave back 'g' - not 'a', what `encrypt` was given.* An input
the first stops on, or gives back nothing for - or anything but a word, a number or a list of them, as a pair written
for objects or bytes does - is passed over, as is an answer of that kind, or one that differs only in its letters' case,
and a pair named each for turning one thing into the other is tried either way round.

**How the files use each other**, under the notes as well, is for a Python, JavaScript or TypeScript program of more
than one file: a line for each of its own files that uses others of them - *`main.py` uses `grades.py`,
`stats/__init__.py` and `stats/average.py`* - each named from the folder of the file checked. A file uses another when it
names it in an import or a require that is code: `import grades`, or one inside a function, run when the function is
called; `from stats import average`, which names the package's `__init__.py` and its module `average.py` both, as
Python runs the one to load the other; `require("./grades")`; or `import { mean } from "./stats.ts"`. One in a comment,
a docstring or text the program prints is not code, and is left out. Only the files the logic checks read are in it - at
most 200 - and a library the program gets from pip or npm is none of its own files. It is closed until opened, and in a
saved report and on the command line, as `uses:` lines, too. A program of one file, one none of whose files uses
another, and a program in any other language have none.

**How complex each function is**, under the notes too, lists the most complex functions of the file checked - at most 5,
most complex first - by McCabe's cyclomatic complexity: 1 for the function, and 1 more for each place in it where the
way it goes is decided. That is each `if`, and each `else if` or `elif`; each loop; each `case` of a switch, its
`default` left out; each `catch` or `except`; each conditional expression, `a ? b : c` or Python's `b if a else c`; and
each `&&` and `||`, or `and` and `or` in Python - a chained comparison, `0 <= mark <= 100`, being the `and` Python reads
it as, `0 <= mark and mark <= 100`: *`grade` on line 1: 10 - 3 `if`s, 2 loops, 1 catch, 1 conditional expression and 2
`and`s and `or`s*. A Python `match` counts as the `if` and `elif` it does the work of: 1 for each `case` that can fail
to match, and 1 more for each `|` in its pattern and for its guard. The code outside any function is counted as a
function of its own, and a function that decides nothing is not listed. It is counted from the same reading of the code
as the analyses, in Python, Java, C#, JavaScript, Go, C and C++: a function written inside another is counted on its
own, not into the one around it; a lambda is not counted; a `for (;;)` with no condition decides nothing; and a Python
comprehension's own `for` and `if` are not counted. Over Python 3.13's own library, read a file at a time, Axiom
read all 22,798 functions a count made with Python's own `ast` module to the same rule found, and counted 22,643 of them
exactly alike; the other 155 differed only by their chained comparisons, which that count left as comparisons. It is
closed until opened, and in a saved report and on the command line, as `complexity:` lines, too.

**How critical each function is**, under the notes too, scores the functions of the file checked out of 100 - at most 5,
the most critical first - from what can be measured of each, each part's points beside it: *`average` on line 1: 31 of
100, low - called from 2 places (6 of 15), connected by calls to 2 functions (6 of 15), reached by 3 callers out to 4
calls away (12 of 20), complexity 3 (2 of 10), no names that say it handles money, credentials, medical records,
permissions or personal details (0 of 10), no names that say it handles logins, authorisation, sessions, encryption or
tokens (0 of 15)*. Each part's most is its share of the score as the V8 plan gives them - impact 20, dependency 15,
centrality 15, security 15, data sensitivity 10, complexity 10, runtime 10 and historical risk 5 - so the points are
added up and never weighted again: how many places call it, 3 points each, up to 15; how many
functions it calls or is called by, 3 each, up to 15; how many callers reach it, out to four calls away, 4 each, up to
20; its complexity less 1, up to 10; what kinds of sensitive data its names say it handles - money, credentials, medical
records, permissions and personal details, read from its own name, its parameters', the names in it, the fields it reads
or sets and the text keys it looks up, each split into its words, so `password_hash` says credentials and `compass` says
nothing - 2 points a kind, up to 10, in every language: *names that say it handles money (`deposit`), credentials
(`password_hash`) and personal details (`owner_email`)*, read from the names alone, so a password kept under the name
`x` is not seen; `balance`, which a tree has as well as an account, and `withdraw`, which a Tk window does to hide, are
not read as money; what of security it handles: the kinds its names say - logins, authorisation, sessions, encryption
and tokens, a token only as an access, refresh, auth, API or ID token, never a token alone, which code that reads text
has as often - 2 points a kind, and how many places in it text runs as code, a shell command or SQL - `eval` and `exec`,
`os.system`, `subprocess` with `shell=True` and a query's `execute` in Python, `exec` and a JDBC query in Java,
`Process.Start` in C# - 5 each, in Python, Java and C#, the languages whose code is read for them, up to 15 together: *1
place where text runs as code, a command or SQL, and names that say it handles logins (`login`) (7 of 15)*; and its
file's historical risk, below, in fifths of a point, up to 5 - for the file checked from git and Axiom's checks of it,
for the program's other files from git alone: *its file's historical risk 48 of 100 (2 of 5)*; and how much it runs, the
plan's runtime, in a deep check of a Python program, which runs a copy of the program once more - given what its own run
was given, so the person's own folder is not written to again - with Python counting each time each of its functions
starts, not each time a generator goes on after a `yield`: 2 points for starting once and 2 more for each ten times as
many, up to 10 from 10,000 - *started 12 times in the run counted (4 of 10)*. The score is those points out of the most
the parts measured could give - 90 when the historical risk of the file checked could be measured, 85 when the program
has neither git history nor an earlier check, and 10 more when a run counted the calls - as a score out of 100: 90 or
more is critical, 70 to 89 high, 40 to 69 standard, and below that low. In any other check how much it runs is not
measured, and is left out of the most, and said to be, with why, rather than guessed - *how much it runs is not
measured, as only a deep check of a Python program runs a copy of it to count each function's calls* - and so is a run
that did not finish in the program's time limit; and in a language other than Python, Java and C#, a function's security
is read from its names alone. It is read from the same code as the analyses, in Python, Java, C#, Go,
JavaScript, C and C++. For a program of more than one file it maps the files as well, each by its most critical function
and how many of its functions are in each band, the most critical file first - at most 5: *`Report.cs`: most critical
`Report.Show` on line 3, 19 of 100, low; of its 2 functions 2 low*. And for a program the lists do not show whole - of
more than one file, or of more than 5 functions - it maps every function, the plan's importance map: a row for each
file, the most critical first, at most 20, and in it a chip for each of the file's functions in the order the file has
them, at most 40 and how many more, each with its score, coloured by its band, and beside it what the V8 plan's heat
map shows: the function's suspicion and its priority, below, each out of 100, how many of the check's findings are in
it, and how sure Axiom is of the surest of them - *`marks.py`: `average` 22 low, suspicion 80, priority 50, 1 finding,
the surest certain, `highest` 21 low, suspicion 0, priority 11, no finding*, and so on for the file's other four
functions. They come from the same weighing as the list of functions to look at first, so a function on both has the
same priority on both. It is closed until opened, and in a saved report and on the command line, as `critical:`,
`critical file:` and `critical map:` lines, too.

**How suspicious each function looks**, under the notes too, is the V8 plan's suspicion engine: the signals the plan
names, as far as what Axiom found shows them, each with the points the plan gives it, added up and kept from 0 to 100 -
at most 5 functions of the file checked, the most suspicious first: *`average` on line 1: 45 of 100 - proof candidate on
line 4 (+30), abnormal dataflow on line 4 (+15)*. A failing input worked out is a proof candidate, +30; a failure a run
showed - a run that broke as worked out, a trial's wrong answer, the program's own run stopping there - is the plan's
proof of incorrectness, +100; a root cause followed back, +25. A finding's rule shows the rest: a wrong value used or a
misspelt name is a wrong variable candidate, +15; a wrong list, a wrong object candidate, +15; a result thrown away or a
node lost, a lost mutation, +15; a value overwritten before it was read, a discarded state change, +15; a return that
gives nothing some of the time, unexpected return logic, +10; a connection used after it was closed, an invalid state
transition, +20; a contract broken, an assumption violation, +20; a branch never reached, a dead branch, +8; a condition
always true, +8; unreachable code, +8; a duplicate function, duplicate logic, +5; a value that can be nothing, 0 or past
the end of a list where it is used, abnormal dataflow, +15; a circular import, +10; a copied line, a copy-paste
candidate, +10; code, a command or SQL built from text, a potential security issue, +40; a data race, a lost update or
memory used after it was freed, potential data corruption, +40; and a problem in a function whose names say it handles
money, a potential financial error, +40. Code nested more than 3 deep - the most SonarQube's rule S134 allows by
default, an else if counting at its if's level - is deep nesting, +10. A run given every value a failure was worked out
for that went to its end is a proof failure, -15, and an algorithm whose trial got every answer right is verified safe
behaviour, -20. A mistake of a kind the plan gives no signal for adds nothing, and a compiler's refusal neither: code
that does not build is broken, not suspicious. It is closed until opened, and in a saved report and on the command line,
as `suspicion:` lines, too.

**Historical risk**, said under the criticality lists after a full check, is the V8 plan's historical risk engine for
the program checked: how often its file changed - in how many of the commits read, as below - weighed 25; how many of
its commits say in their first line that they fix something - fix, fixed, bug, hotfix and the like, each a whole word -
weighed 20; how many of the people who made the commits read changed it, past the first, weighed 10 - none when one
person made them all; how many of Axiom's checks of it found problems, this one with them, weighed 25; and how many of
the findings its checks have had came back after going away, from its third check on, weighed 20 - a finding only a run
finds is gone only from a check that ran. Each is a score out of 100, and the risk is their scores by weight out of the
weights of those that could be measured; the others are said not to be: *Historical risk of `grades.py`: 48 of 100 -
changed in 5 of the 20 commits read (25 of 100, weighed 25), 2 of its 5 commits say they fix something (40 of 100,
weighed 20), changed by 2 of the 3 people who made the commits read (50 of 100, weighed 10), problems found in 3 of its
4 checks (75 of 100, weighed 25), 1 of the 2 findings it has had came back after going away (50 of 100, weighed 20)*.
The window keeps the checks, as it does to compare each with the last; the command line keeps none, and says what git's
history gives, as a `historical risk:` line. It is in a saved report too.

**Which functions to look at first**, under the notes too, is the V8 plan's priority: for each function of the file
checked, its criticality weighed 45, its suspicion 35, its file's historical risk 10 and its verification impact 10, each a
score out of 100, out of the weights of those that could be measured - at most 5, the highest first: *`mark_of` on line 8:
priority 54 of 100 - criticality 15 (weighed 45), suspicion 100 (weighed 35), verification impact 70 (weighed 10) for a
value that was not there being used, shown by the program's own run on line 9*. The verification impact is the plan's for
the worst failure a run showed in the function - the program's own run, a run of a failing input worked out, or a trial
of a sort or search that gave a wrong answer: 100 for a security issue - code, a command or SQL built from text - for data
corruption - a data race, a lost update, memory used after it was freed - or for a financial error, a failure in a
function whose names say it handles money; 85 for state corruption, a change lost or overwritten before it was read; and
70 for a value that was not there being used. A failure of a kind the plan gives no impact for - dividing by zero, a
position past the end, a wrong answer - is counted at the lowest it gives, 70, and said to be; a function no run showed a
failure in has 0. The historical risk is left out for a program with neither git history nor an earlier check, and the
verification impact for a check in which no run gave an answer, and the list says so rather than guess. Before anything
is run, the same weighing chooses which failing inputs worked out are run when there are more than the 6 a check runs:
each one's function by its criticality, weighed 45, and the suspicion the analysis's findings in it show, weighed 35, out
of 80, the highest first and among equals those found first - the plan's proof prioritisation - and the check notes how
many were left unrun: *7 failing inputs were worked out, more than the 6 a check runs, so the 6 in the functions to look
at first - by their criticality and how suspicious the analysis found them, before any run - were run, and the other one
was not*. It is closed until opened, and in a saved report and on the command line, as `priority:` lines, too.

**How far each function's analysis goes**, beside them, is the V8 plan's escalation level of each function, from its
suspicion: over 40 enhanced (level 2), over 60 deep (level 3), over 80 proof (level 4); any suspicion at all is standard
(level 1), and none a quick scan (level 0), as the plan gives no line between those two. Four of the plan's six
emergencies force the proof level whatever the score - a security issue, data corruption, a problem in a function whose
names say money, and a failure a run showed; Axiom has no check for the other two, a credential leak and an
authentication bypass. A run given every value worked out that went to its end, or a trial right in every answer, takes
points off, and a function they lower says so: *`average` on line 1: level 3, deep - suspicion 75 - lowered by what
verification showed, from level 4, proof*. Only functions at the enhanced level or above, or lowered, are listed, at most
5. The level does more than describe: before anything is run, every failing input worked out in a function at the proof
level is run first, and every one of them, past the 6 a check runs and up to the 24 of a deep check. In a Python file
whose two functions each divide by the lengths of four lists they are given - four failing inputs worked out and four
divisions by what can be 0 in each, 180 points before any run, kept at 100 - the eight failing inputs were all run: *8 of the failing inputs worked out were in functions at the V8
plan's proof level before any run, so they were run first, every one of them - 2 more than the 6 a check runs*.
`mean(values)`, given `values=[]`, broke as worked out, and that proof of incorrectness put it at level 4; so did
`ratio(total, parts)`, given `parts=[]` and, for the `total` its failing input leaves free, the 4 the program's own call
passes it. It is closed until opened, and in a saved report and on the command line, as `escalation:` lines.

**How often its files have changed**, under the notes too, says for a program in a git repository how many of the last
200 commits that changed any of its own files changed each, and when the last of those was - at most 5 files, those
changed most first: *`grades.py`: changed in 14 of the 50 commits read, last on 2026-11-20*. The code worked on most is
where a mistake is likeliest to have come in. It is read with `git log` alone, with no pager and no prompt, so the
repository is never changed; a program in no repository, or a computer without git, has none. It is closed until opened,
and in a saved report and on the command line, as `changed:` lines, too.

**What the rest relies on most**, under the notes too, lists the functions of the file checked that the most of the
program reaches - at most 5 - by the calls the code makes plainly, the same calls a finding's *What calls it* is read
from: *`average` on line 1: called from 1 place, by `report`, and through it by 1 more*. They are ranked by how many of
the program's functions, and its code at the top of a file, call them, themselves or out to four calls away, then by how
many places call them; a function called from one place, by a caller nothing calls, is not listed. A mistake in one of
these reaches the most of the program. It is read from the same code as the analyses, in Python, Java, C#, Go,
JavaScript, C and C++, and is closed until opened, and in a saved report and on the command line, as `relied on:` lines,
too.

**What was looked for**, under the notes too, says what the check looked for and what came of it, then what it could not
look at and why - said only from what ran, so finding nothing is said only where something looked. Under *Looked for*:
building and running it, with what the syntax line says of it; the logic checks of each language, counted over the files
they read - *The 117 logic checks for Python read grades.py: 117 found nothing* - with any that gave up reading the code
counted apart; following every value through the code, with how many functions it went through and how many problems it
found there; calling the functions it recognised with inputs of its own, and counting the calls of the functions that
call themselves, when it did; and what the program printed against what you said it should, when you said. Under *Not
looked for*: a program read as it was saved and not built or run, or one that did not build or could not be started; a
file too large to read, or the files past the 200 it reads; a language whose values it does not follow - Ruby, Lua,
Dart and the rest - or a Python, JDK or Go to read the code with that is not on the computer; code it could not
read; functions not followed one path at a time, or only part of the way, because the work or time a check gives that
ran out first; a logic check that gave up reading a file; JavaScript's checks kept out of a TypeScript file whose types
Node.js could not take out, with why; functions it recognised but did not call; and, with no expected output given,
whether the program prints the right answers. It is closed until opened, and in a saved report
and on the command line, as `looked for:` and `not looked for:` lines, too.

**Evidence**, under the notes as well, numbers everything the check saw that a finding can rest on, once each: what the
compiler said; what the program's own run did where it stopped, or printed what it should not; each change to a copy
that every test still passed with; each call with the values worked out to break a line, and each that went to its end
instead, marked as against its finding; each value worked out from the code to run with; each trial of a recognised
algorithm, and the calls counted behind a finding; what a second run recorded as it followed a value back; how each
stage of trying a fix went; and each input tried for a way through the program. Each finding says what it rests on by id
under why Axiom thinks it - *Rests on EV-1, EV-2.* - and two findings resting on the same thing cite one id. A finding
resting on nothing that ran - the way its code is written alone - cites nothing, and says so: *Rests on the code as it
is written, read: nothing ran it, and no values were worked out to run it with.* Every text in it is one the check
recorded; it numbers them and says where each came from, and adds nothing. A saved report lists it after the findings,
each id linked from the findings that cite it; the command line prints it as `evidence:` lines - *evidence: EV-1, the
program's own run: The program stopped on line 2 with ZeroDivisionError: division by zero.* - and its JSON gives each
finding the evidence it rests on, with its ids.

Pasted code is saved exactly as pasted, as a file of its own in a folder of its own in the temp folder - a Java class as
the file of its name, under the folders of its `package` - and checked like any program, so the lines the report names are
the pasted lines. It is checked on its own: another file of its program that it imports, or a file it reads, is not there
with it, and a note says so. Saves are followed only for a file chosen from disk; pasted code is analysed again with
**Analyse code**. The saved copy is removed when the window closes.

The window opens at a size that fits the screen it opens on - inside the part of it windows may use, so it never runs
under the taskbar or off the top or bottom, whatever the screen's size and scaling - and when that screen's size or
scaling changes while it is open, it moves back onto it, shrinking if it has to.

A program in more than one file is checked as the whole program: Python imports and JavaScript `require`s are followed,
Java is compiled from its source root, C# from its project, Go as its package, and C and C++ as their Makefile or
CMakeLists.txt builds them - or, without one, with the other files and headers beside them. A Java folder of exercises,
each with its own `main`, holds several programs: one the chosen file's code does not reach is another program, and
neither it nor what only it uses is read as part of the one checked.

A program with a window - one written with JavaFX or Swing, in the file chosen or one it names, or in Python with tkinter,
turtle, pygame, PyQt or PySide, wxPython, Kivy, or matplotlib's `show()` - runs until its window is closed, and a server -
on a `ServerSocket` or Java's `HttpServer`, a Spring Boot application with a web server such as Tomcat among its libraries,
or in Python with `http.server`, `socketserver`, a socket that listens, Flask's or uvicorn's `run`, aiohttp's `run_app` or
asyncio's `start_server` - runs until it is stopped, so either still running when its time runs out is said in a note, not
reported as a program that never finishes; what it does when someone uses the window, or something connects, is not
checked. For matplotlib, a socket and the servers after it, importing one is not enough - the program has to make the call
that waits - so a program that only saves a chart to a file, or talks to a server, is not taken for one.

**Keep a program's window open until I close it**, in **Settings** under **Memory and time limits**, keeps such a program open for you to
use: it is given no time limit, the report says it is waiting for its window to be closed, and once you close it what it
printed and how it ended are checked, with a note that it ran this way. Only the program's own run waits - the copies
Axiom runs to try changes are given the usual time, as nobody is there to close their windows - and a folder's
programs are each given the usual time, so checking a folder is not held up. A server is not closed by anybody, so it
keeps the usual time; **Stop** ends any run. How long a run is given is chosen in **Settings** under **Memory and time limits**, as **Time a run is given** - ten seconds
to ten minutes, one minute unless chosen - and every run follows it: the program's own, and each copy a change is tried
in. Go and C# are built before they run - go build, dotnet build - and the build is given six minutes, as Go's first
build compiles its standard library; the run is then given the time chosen, as every program's is, so a Go program that
never finishes is stopped then, not six minutes on. On Windows each program Axiom starts - and whatever that program
starts - is held in a Windows job of its own, so if Axiom is closed, or stops, in the middle of a run, Windows ends
the program too, rather than leaving one that never finishes running on its own.

A program runs from the folder its own files are looked for in, so one that opens `scores.txt` finds it. Java starts from
the project's folder - the one holding `src`, or `src/main/java` - as an IDE or a build tool starts it; C and C++ start
beside their source, as a program built at a command line does, or, built by a Makefile or CMakeLists.txt, in that file's
folder, where make is run; the rest start where the program is. When a file the
program names in quotes is not there but is in another folder it could have been started from, it starts there instead.
The changes Axiom tries are made and run in a copy of the program's folder, files and all, so a copy reads what the
original would; a folder holding more than a program's worth of files is not copied whole. The copy is given what was
typed into the original when it failed - or, for each output it was said it should print, the input given with that
output - so a program that reads input reaches the line the change is on.

A Python program runs with **its project's own Python** when it has one, as its IDE runs it, so a package installed only
there is found. Axiom looks in the program's folder and each one above it, up to the folder that marks the project - one
with a `.git`, `.idea`, `.vscode`, `pyproject.toml`, `setup.py`, `setup.cfg`, `requirements.txt`, `Pipfile` or
`environment.yml` - and takes the first of these it finds:

- the interpreter the project's VS Code settings name (`python.defaultInterpreterPath`, or the older `python.pythonPath`),
  or its PyCharm settings name: `.idea\misc.xml` gives the interpreter's name, and PyCharm's own list of interpreters,
  `jdk.table.xml`, says where it is;
- a virtual environment in the folder - `.venv`, `venv`, `env`, `.env` or `virtualenv`, holding its `pyvenv.cfg`;
- the **conda** environment the project's `environment.yml` names: by its `prefix:`, as `conda env export` writes it, or
  by its `name:` - looked for in conda's own list of the environments it made (`.conda\environments.txt`), in the folders
  `CONDA_ENVS_DIRS` (or the older `CONDA_ENVS_PATH`) names, in `.conda\envs`, and in the `envs` folder of an Anaconda,
  Miniconda, Miniforge or Mambaforge installation in the home folder, local application data or ProgramData. A folder is
  taken for an environment only if it holds conda's `conda-meta` record, so what a removal left behind is not;
- the environment **Poetry** made for a project it manages - one with `[tool.poetry]` in its `pyproject.toml`, or a
  `poetry.lock` beside it - under the name Poetry gives it, the project's name and a hash of its folder, worked out as
  Poetry works it out. It is looked for only where Poetry keeps environments: the folder `POETRY_VIRTUALENVS_PATH`, the
  project's `poetry.toml` or Poetry's `config.toml` names - read in that order, as Poetry reads a setting - and otherwise
  the `virtualenvs` folder of Poetry's cache. When Poetry made one for each of two Pythons, the one its `envs.toml` records
  as in use is taken, and neither when it records none;
- the environment **Pipenv** made for a project with a `Pipfile`: the one in `WORKON_HOME`, or in `.virtualenvs` in the
  home folder, whose `.project` file names the project's folder.

A notebook saved with a **Jupyter kernel** of its own - one made with `python -m ipykernel install --user --name ...` - runs
with that kernel's Python, found where Jupyter finds kernels: the folders `JUPYTER_PATH` names, then this user's Jupyter
folder (or `JUPYTER_DATA_DIR` in place of it), and ProgramData's only when `JUPYTER_USE_PROGRAMDATA` says to trust it, as
Jupyter does. The kernel every Python brings is called `python3` whichever Python it is, so a notebook saved with that one
has its project's own Python looked for as above. A tool run by the Microsoft Store's Python writes into that Python's own
copy of the application data folders, so Poetry's environments and Jupyter's kernels are looked for there too.

An environment whose Python has since been uninstalled is passed over, and one a project names that is not on this
computer is not guessed at: the Python on PATH is used instead. How the program is run says which Python it is, and the
copies changes are tried in run with the same one.

With no environment of its own, a program runs with the Python on PATH when that is **new enough** for it, and otherwise
with the oldest Python on the computer that is. New enough means what the project declares - `pyproject.toml`'s
`requires-python` or Poetry's `python`, `.python-version`, a Pipfile's `python_version`, `python_requires` in `setup.cfg`
or `setup.py`, `runtime.txt`, or the python in conda's `environment.yml` - and what the code itself uses: `:=` and
positional-only parameters are Python 3.8's, a built-in collection as a generic such as `list[int]` in an annotation 3.9's,
a `match` statement and a union written `int | None` 3.10's, `except*` and `tomllib` 3.11's, a `type` statement, type
parameters in brackets and an f-string with its own quotes inside its braces 3.12's, `copy.replace` and type parameter
defaults 3.13's, and a template string `t"..."` 3.14's, each from the What's New pages of docs.python.org. Nothing older
than 3.8 is looked for, as every Python still in use has it, nor what a Python only stopped forbidding - `except A, B:`
without brackets, which 3.14 allows and every Python 3 before it reports as a mistake. The Pythons on the computer are the
ones registered with Windows - the Microsoft Store's among them - those python.org's installer puts in the user's Programs
or Program Files, and those pyenv, uv, the Python install manager and Anaconda keep; each is known by its own files where
they say its version, and only otherwise asked; Settings lists them. How it ran says which Python the code needs and why,
with the file and line; and when the program has errors and no Python here is new enough for it, a note says so and which
to install, so those errors are not read as mistakes in the code. A project's own environment is used as it is - it
holds the project's packages - and how it ran says when it is older than the code needs.

A Java program is built with **a JDK of the Java it is written for**, up to Java 27. Axiom finds every JDK on the
computer - the one whose `javac` is on PATH, the one `JAVA_HOME` names, those Oracle's installer lists in the registry,
those Oracle's, Eclipse Temurin's, Microsoft's, Amazon Corretto's, Azul Zulu's, BellSoft's, IBM Semeru's, SAP's and Red
Hat's installers put in Program Files, those IntelliJ and Gradle download, Scoop's, and the Java an Eclipse brings with
it - and knows each by the version in its own `release` file; Settings lists them. Unless something asks for another, a
program is built with the JDK whose `javac` a terminal would run, and `javac`, `java` and `javap` always come from the
one JDK. The Java it is compiled for is the one its project names: `pom.xml`'s `maven.compiler.release`, or its source
and target - as properties or as maven-compiler-plugin's own settings, from the `pom.xml` or a parent - or Spring Boot's
`java.version`; a Gradle build's toolchain, `options.release` or `sourceCompatibility`, in the project's build file, the
convention plugins it applies or the `subprojects { }` above it; IntelliJ's language level; or Eclipse's compliance
level. Preview features are on when the build turns them on. The JDK is one of at least that Java: the one the project's
IntelliJ or VS Code settings, or its Gradle toolchain, choose, when it is here; else the usual one, when it is new
enough; else the oldest that is.

The Java **the code itself** is written in is **detected** as well. Axiom reads the program's files for the newest
part of the language or of Java's library they use: `var` is Java 10's, a switch with `case ... ->` Java 14's, a text
block Java 15's, a record or a pattern in `instanceof` Java 16's, a sealed class Java 17's, a record pattern, a type
pattern in a switch, `case null` and virtual threads Java 21's, an unnamed `_` Java 22's, stream gatherers Java 24's,
`IO.println`, `import module`, a compact source file with no class around its methods and a `void main()` that is not
static Java 25's, and HTTP/3 in the HTTP client Java 26's - each as that release's JEPs at openjdk.org record it, and
those of Java 21 to 25 as javac 21 and 25 compile them. The code then needs a JDK of at least that Java, and how it ran
says which Java the code needs and why, with the file and line. A **preview** the code uses - primitive types in
patterns, which Java 23 to 27 have as a preview, lazy constants (Java 26 and 27), `StableValue` (Java 25), structured
concurrency, or a string template (Java 21 and 22, then taken out) - is turned on for it, with the JDK the program is
usually built with when that one has the preview, else the newest one here that does, unless the project already says
whether preview features are on, or names a Java without that preview. Java 26 and 27 made no new part of the language
final - what they add to it is still a preview - so what makes code Java 27's is a preview Java 27 has. Only what is
certainly Java's own counts: a class of the program's own named `IO`, or a `List` from another library, is not Java's.
Nor does what Java 25 only stopped forbidding - a statement before `super(...)`, or a `main(String[] args)` without
`static`: before Java 25 those are mistakes, so they say nothing of which Java the code is for, and they are still
reported as mistakes when the program is built with an earlier Java. The code can also need an earlier Java: an applet
needs Java 25 or earlier, as Java 26 took the Applet API out, and a Lombok works only with the Java releases it
supports, as Lombok's changelog records them. A project that names a later Java than any JDK here has is not built, and
the report says which to install; code that needs a JDK that is not here is built with the nearest, and the run
explanation says what is missing. When javac says a feature is only a preview in the JDK that built it, or is newer than
the Java it is compiled for, or that a library was built for a later Java, a note says which Java it needs and whether a
JDK of it is on this computer.

A Go program is built and run with **a Go new enough for it**. Axiom finds every Go on the computer - the one on PATH,
the one `GOROOT` names, the one Go's installer puts in Program Files or `C:\Go`, those golang.org/dl downloads to the `sdk`
folder in the user's home, and those the go command has downloaded into its module cache - and knows each by the `VERSION`
file at the top of it, asking it only when there is none; Settings lists them. New enough means what the module declares -
`go.mod`'s go line, as every Go from 1.21 on refuses a module whose go line names a later Go than itself (a go line can
name a patch, as `go mod init` writes it, and an earlier patch will not do), and `go.work`'s, in a workspace - and what
the code itself uses: type parameters are Go 1.18's, the built-in `min`, `max` and `clear` and the `slices`, `maps`,
`cmp` and `log/slog` packages Go 1.21's, ranging over an integer and `math/rand/v2` Go 1.22's, ranging over a function and
the `iter` package Go 1.23's, a generic type alias and `strings.Lines` Go 1.24's, a `sync.WaitGroup`'s `Go` method Go
1.25's, `new` given a value and `errors.AsType` Go 1.26's, and a generic method, `encoding/json/v2`, `uuid` and
`strings.CutLast` Go 1.27's - the language from the release notes at go.dev/doc, the library from the `api/go1.N.txt`
files every Go comes with. Only what is certainly Go's own counts: a `max` of the program's own, or `maps` from
`golang.org/x/exp`, is not. The Go on PATH builds the program when it is new enough, else the oldest Go here that is - or,
when go.mod's toolchain line names a later Go than the one on PATH and one is here, that one, as the go command itself
would run it. Every go command Axiom starts is given `GOTOOLCHAIN=local`, `GOPROXY=off` and `GOSUMDB=off`, so the Go
chosen is the Go that runs and nothing is downloaded: left to itself, the go command downloads a later Go when a module
asks for one, the modules a `go.mod` requires that are not in its module cache, and checksums from Go's checksum
database - and a check never downloads. A module the program needs that is not in the module cache is said once in a
note, naming it and saying that restoring libraries, or `go mod download all` in the module's folder, downloads it, and
go's errors about it are not reported as mistakes in the code. How it ran says which Go and why. When Go will not build
a module because it asks for a later Go than any here, a note says which Go to install; when the code uses part of the
language newer than its go line - Go then builds the module as that older Go's code, and says so: `requires go1.22 or
later (-lang was set to go1.21; check go.mod)` - a note says to raise the go line; and when the code needs a later Go
than any here, a note says so and how to install one.

A JavaScript program runs with **a Node.js new enough for it**. Axiom finds every Node.js on the computer - the one on
PATH, the one Node.js's installer puts in Program Files, and those nvm for Windows keeps - and knows each by the version
its own `node.exe` gives, so none is started to ask; Settings lists them. New enough means what the project declares -
`.nvmrc` or `.node-version`, a `volta` pin in `package.json`, or its `engines` range, read as npm's semver writes it - and
what the code itself uses: `?.` and `??` are Node.js 14's, `??=`, `||=` and `&&=` 15's, `Object.hasOwn` 16.9's,
`structuredClone` 17's, an array's `findLast` and the global `fetch` 18's, an array's `toSorted`, `toReversed` and
`toSpliced` 20's, `Object.groupBy` and `Map.groupBy` 21's, `Promise.withResolvers`, `Array.fromAsync` and `Iterator.from`
22's, `Promise.try` 23's, and `RegExp.escape` and `Error.isError` 24's - each the release MDN's browser compatibility data
gives for Node.js. The code is read with Axiom's own JavaScript reader, so text, comments and regular expressions are
never taken for code, and only what is certainly JavaScript's own counts: a `fetch` the program requires from
`node-fetch`, or lodash's `_.findLast`, is not. A name only a version manager can turn into a release, such as
`lts/iron`, is not guessed at. The Node.js on PATH runs the program when it is new enough, else the oldest one here that
is; how it ran says which and why, and when the program has errors and no Node.js here is new enough for it, a note says
so and how to install one.

A **Scala** program - a `.scala` file, or a Scala CLI script, `.sc` - is built and run by **Scala CLI**, which Axiom
finds on PATH, in its Windows installer's folder in Program Files, in Coursier's folder of installed applications or in
Scoop's shims. It is run offline, as a check never downloads anything, and without Scala CLI's compile server, which
would go on running after the check; Scala CLI's own build is kept in Axiom's build folder, so nothing is written
into the program's. The versions of Scala it can build with are those already in Coursier's cache, where Scala CLI, sbt
and Metals keep what they download; Settings lists them. The version is the one the program asks for - in a `//> using
scala` directive, or as its build.sbt's `scalaVersion` - when that one is in the cache, or else the newest of the same
series there: any Scala 3 for a Scala 3, the same 2.13 or 2.12 for a Scala 2. How it ran says which and why, and a
program that asks for a series that is not in the cache is not built: the note says how to download it. A program that
asks for nothing is built with the newest Scala 3 there - unless its code does not compile as Scala 3 and the newest
Scala 2 there compiles it with no error, as Scala 3 refuses some of what Scala 2 allowed, such as `def main(args:
Array[String]) {` without `: Unit =`. Then it is Scala 2 code, it is built and run as Scala 2, and a note says so in the
compiler's own words. A file under an sbt project's `src/main/scala` is built with every Scala file there, with the
libraries its build.sbt's `libraryDependencies` name - other than those only its tests use - and runs from the folder
holding build.sbt, as sbt runs it; anything there Axiom cannot read, such as a version worked out by code, is named
in how it ran. Anywhere else, a program is the chosen file and the Scala files beside it that its code uses, and a file
that defines a name the chosen one defines too - another exercise's `object Main` - is another program. When the files
built together hold several mains, the chosen file's is run; a file with no main is said to have nothing to run. A
library a `//> using dep` directive or the build.sbt names that is not in the cache is said once, in a note, rather than
its errors reported as mistakes in the code. Scala's code is read for logic mistakes by checks of its own, as nothing
here follows a Scala program's values: a loop over `0 to xs.length` that uses its number as a position in `xs`, two
Arrays compared with `==` - which asks whether they are one and the same array, not whether they hold the same items -
an Array printed as it is - `println(marks)` - which shows its kind and a code, such as `[I@4563e9ab`, rather than its
items, and whose change prints them with `mkString(", ")`, a whole-number average given to a Double, which has lost its
fraction already, a copy such as `marks.sorted` made on a line of its own and kept nowhere, `.get` taken from an Option
nothing checked first, `"3.14".split(".")`, which reads `.` as any character and gives no parts, and whose change
escapes it - `split("\\.")` - whole numbers whose product is too big for an Int - `365 * 24 * 60 * 60 * 1000`, which
wraps round to `1471228928` even when it is stored in a Long, and whose change is `365L * ...` - `value == Double.NaN`,
which is false even when the value is NaN, and text with `$name` in it but no `s` before its quote - `"Hello, $name"` -
which prints `Hello, $name`, as only an interpolator such as `s` puts a value into text; the change puts the `s` before
the quote. Each does what it is said to do in Scala 3.8.4 and Scala 2.13.18, and neither warns about it - of the text,
the most either says is that the name is never used - E198 in Scala 3 - when the text was the one place meant to use it.
It also finds text and then two numbers joined with `+`, a percentage that divides first, `compareTo` compared with 1 or
-1, and an odd number looked for with `n % 2 == 1`, all described below with the other languages that write them. It
also finds `toInt` of a Char used for its digit, and a grid made with `Array.fill` of one row, described below with the
other languages' own library, and an `else if` that can never run and a count down written as `10 to 1`, described below
with the other code no run can reach.

An **OCaml** program - an `.ml` file - is compiled with the `ocamlc` on PATH, as a terminal set up with opam's
environment finds it, or else the one in the switch opam's config names as current; how it ran names which, and its
version. A program is the chosen file and the `.ml` files beside it that its code uses, each compiled after the files it
uses, with an `.mli` interface before its module; the `str` and `unix` libraries that come with OCaml are linked when
the code uses `Str` or `Unix`. The files are copied into Axiom's build folder and compiled there, so no `.cmo` or
`.cmi` is written beside them. It is compiled to bytecode with `-g` and run with `ocamlrun`, with `b` added to
`OCAMLRUNPARAM`, so an exception that stops it names where it was raised. Axiom never runs dune: a `dune` file is
named in how it ran, as it is not what builds the program here. OCaml's own hints become fixes - the name it suggests
for one it does not know, and `rec` on the line it names for a function that calls itself. Compiled to bytecode, OCaml
names no place for a whole-number division by zero itself, only the call of the function that divided - or no line at
all, outside any function - so the crash is placed at that call, and when the function called divides exactly once, that
division is the one given an answer for a zero, and the change is run in a copy. OCaml's code is read for logic mistakes
by eleven checks: a `for i = 0 to Array.length a do` that uses `i` as a position in `a` - OCaml's `for` includes its
last number - text, lists or floats compared with `==` or `!=`, which ask whether two values are one and the same in
memory, a whole-number average turned into a float after its fraction is lost, and a decimal worked out by arithmetic
and then compared exactly - `0.1 +. 0.2` printed `0.30000000000000004`, and `= 0.3` was false; the change compares the
difference with a tiny tolerance. The sixth is a grid made with `Array.make 3 (Array.make 3 0)`, whose rows are then one
array, so `grid.(0).(0) <- 1` changed every row; the change is `Array.init 3 (fun _ -> Array.make 3 0)`. The seventh is
two lines under a `then`, the first ending with `;`: `then` takes one expression, and the `;` ends it, so the second
line ran every time, however far it was indented - a total of the even numbers from 1 to 4 came to 10, not 6 - and the
change puts the lines in `begin` and `end`. The eighth is `Hashtbl.add` of a key just read with `Hashtbl.find`, which
puts a second binding on top of the first rather than changing it: counting a, b and a, `Hashtbl.find` gave 2 for a, but
`Hashtbl.length` and a fold both counted 3; the change is `Hashtbl.replace`, after which both counted 2. The ninth and
tenth are an odd number looked for with `n mod 2 = 1` and a percentage that divides first, both described below with the
other languages that write them, and the last two an `else if` that can never run and a count down written as `for i =
10 to 1`, both described below with the other code no run can reach. None of the last eight drew a warning from ocamlc.
OCaml is tested with OCaml 5.5.2, on GitHub's Windows computers.

A **Rust** program - an `.rs` file - is built with the `rustc` on PATH, or else the one rustup installs in `.cargo\bin`,
and how it ran names it and its version. In a Cargo package - a folder with a `Cargo.toml` - the program is
`src/main.rs`, or the chosen file under `src/bin`, built as the edition `Cargo.toml` gives and run from the package's
folder, as `cargo run` runs it; anywhere else it is the chosen file, built as the newest edition that rustc builds. The
files its `mod` lines bring in come with it, as rustc finds them. Axiom builds with rustc and never runs cargo,
which would download the crates `Cargo.toml` names, so those crates are named in how it ran, and code that uses them
does not build here. rustc writes the program into Axiom's build folder, built as cargo builds a debug build - with
the checks that stop a program when a whole number overflows - and run with `RUST_BACKTRACE` set to 1, unless it is
already set, so a panic lists the calls that led to it. rustc gives its messages as JSON, so each error and warning
comes with the changes rustc itself suggests and how sure it is of each. One it marks as right as it stands becomes a
fix - `let mut`, a missing `;`, `.clone()`, `.to_owned()` - and so does one it is not sure of only when it is the name
it thinks was meant, the `use` line for the one item it found, or the `"{}"` a `println!` is missing; a change with a
blank in it, or one that only quietens a warning, is never made. Each is compiled in a copy before it is offered. A
panic is read at the file, line and column Rust names, and a whole-number division by zero, a loop over `0..=v.len()`,
or text from `read_line` parsed with its newline still on - `ParseIntError { kind: InvalidDigit }` for "21" typed - gets
a change of its own: `text.trim().parse()`. Rust's code is read for logic mistakes by ten checks rustc says nothing of:
a loop over `0..=v.len()` that uses its number as a position in `v`, `(total / count) as f64` of two whole numbers, a
decimal worked out by arithmetic and then compared exactly, `^` written as a power, and a line read with `read_line`
compared with text, though it still ends with its newline - and a percentage that divides first and an odd number looked
for with `n % 2 == 1`, described below with the other languages that write them. The eighth is what `sort` gives back,
kept - `let sorted = marks.sort()` - described below with the other languages' own library. The ninth and tenth are an
`else if` that can never run and a count down written as `10..0`, both described below with the other code no run can
reach. Rust is tested with rustc 1.98.1.

**Every value is followed through a Rust program**, read by Axiom's own reader, as rustc keeps the tree it reads a file
into to itself. What Rust does was measured first, in programs rustc 1.98.1 built, and is what the analyses take it to do:
`marks.len() - 1` for an empty list stops a debug build with "attempt to subtract with overflow", as a `usize` holds
nothing below 0 - the same line built with `-O` goes on with 18446744073709551615 - while `checked_sub`, `saturating_sub`
and `7.0 / 0.0` do not stop; `% 0` has words of its own, "attempt to calculate the remainder with a divisor of zero"; and
`expect` stops with the text it is given. So a `usize` that can go below 0, an `unwrap()` of an `Option` that can still be
None, a division by `marks.len()`, a position past the end, a call an `assert!` of the function's own refuses and a loop
that comes back to where it was are each said with the panic they give. What rustc warns of or refuses to build, a logic
check finds and an analysis works out is one finding. The reader was tried on three open-source projects - ripgrep,
TheAlgorithms' Rust and rustlings, 749 files - and refuses 6 of them, unfinished exercises that rustfmt, Rust's own
formatter, refuses too. Each file read by itself, the analyses made 159 claims at first. Each was read against the code, and
what made the false ones false was mended; they now make 47, of which 29 are of a division by a number that can be 0, or
of taking away from one that can. Read together, as Axiom reads a program, ripgrep's 105 files draw none. A crate's code, a trait's and what a macro of the program's own writes are not followed, and neither is
a whole number growing past the largest its type holds.

A **Ruby** program - an `.rb` file - is read by `ruby -wc` before it runs, which checks every file of the program and
runs none of it: a syntax error is found there, and so are Ruby's warnings - an `=` in a condition, a variable never
used. The files it brings in with `require_relative` are checked with it, and a crash in one of them is placed there.
Ruby's own "Did you mean?" for a name or a method it does not know becomes a fix, and so do an answer for when a divisor
is zero, `.to_s` for a number joined to text with `+`, `.to_i` for text added to a number - a number typed in is still
text - a missing `end`, put where its block's indentation ends, an `end` that closes nothing, `else if` written for
`elsif`, the `=` in a condition Ruby warns of, a total first given a value inside a loop - nil on the right of its first
`=` - started at 0 before the loop, a block's missing `do`, a colon at the end of a `def` or `if` line, as Python writes
it, and a string or a bracket left open; each change is checked in a copy - with `ruby -c`, which runs none of it - and
run. Ruby's code is read for logic mistakes by twenty-eight checks, twenty-seven of them of mistakes `ruby -w` says
nothing of: `(total / count).to_f` of two whole numbers, a decimal worked out by arithmetic and then compared exactly, a
method that gives back a changed copy - `name.upcase`, `marks.sort` - called on a line of its own, a range to an array's
length with two dots, `0..marks.length`, whose last number is one past the last position, `^` written as a power, a line
read with `gets` compared with text, though it still ends with its newline, `each` where `map` was meant - `doubled =
marks.each { |mark| mark * 2 }` - which gives back the list it went over, not what its block worked out, and `elif`,
which Ruby reads as a call to a method of that name, inside the `if`'s own branch - when the `if`'s condition is false,
nothing runs and nothing is said - `value == Float::NAN`, which is false even when the value is NaN, and `'Hello,
#{name}'`, whose `#{name}` is printed as it is written, as only text in double quotes has a value put into it; the
change makes the quotes double. The eleventh is `backup = marks` taken as a copy: both names are one array, so after
`marks << 100`, `p backup` prints `[70, 80, 90, 100]`; the change is `marks.dup`. The twelfth is a grid made by
repeating one row - `Array.new(3, Array.new(3, 0))` - whose rows are then one array, so `grid[0][0] = 1` changes every
row; the change is `Array.new(3) { Array.new(3, 0) }`. The thirteenth is a root written as a power of one over a
number - `side ** 1/2`, described below with the other languages that write it - and the fourteenth is what a `!` method gives
back, kept: `fixed = name.strip!` changes `name` itself and gives back `nil` when there was nothing to change, so
`fixed` was `nil` for `"Ada"` - and so it was for each of `uniq!`, `compact!`, `gsub!` and sixteen more, given a value
they had nothing to change in. The change uses the method without its `!`, which gives back a changed copy every time -
or, where the value is used again, calls the `!` method on a line of its own and then keeps the value it changed. The
fifteenth is a printf code given to `puts` - `puts "Total: %d", total` - and the sixteenth a percentage that divides
first, both described below with the other languages that write them. The seventeenth is `each_with_index do |index,
mark|`, whose names are the wrong way round, as each_with_index gives the item first and its position second - it
printed `70: 0` - and the change swaps them. The eighteenth to twentieth are `total =+ mark`, a date written with `%M`
for the month, and a number asked as a condition - `if n % 2` - all described below with the other languages that write
them. The twenty-first is `Hash.new([])`, whose one default every key shares, described below with the other languages'
own library. The twenty-second to twenty-fourth are an `elsif` that can never run, a count down written as `(10..1)`,
and a `rescue` an earlier one takes every error from, all described below with the other code no run can reach. The
twenty-fifth and twenty-sixth are a minitest method whose name does not start with `test_`, and `assert value,
expected`, both described below with the other tests that never run or can never fail. The twenty-seventh is code after
`return`, which `ruby -w` warns of - its warning and the check are one finding - and the twenty-eighth a method defined
twice, which Ruby warns of only while a program runs with `-w`, both described below with the other code no run can
reach. Ruby is tested with Ruby 3.3.12.

A **PHP** program - a `.php` file - is read by `php -l` before it runs, which checks every file of the program and runs
none of it, so a parse error is found there - in a file the program brings in with `require` or `include` too, named
from its own folder or after `__DIR__ .`, and a fatal error in one of those is placed there. PHP carries on past a
warning - an undefined variable, a key an array does not have - with nothing in its place, so every warning a run prints
is a finding of its own. A missing `;` is put at the end of the line before the one PHP names, an undefined variable
becomes the nearest name the program does use, a division by zero gets an answer for when the divisor is zero, a loop to
`<= count(...)` gets `<`, a variable written without its `$` gets it, `+` joining text becomes `.`, a `{` left open is
closed where its indentation ends - PHP names the outer block, and each `}` is taken to close the `{` at its own
indentation - a string left open is closed, a misspelt function becomes the nearest one the file or PHP itself has - the
PHP here lists its own - and a misspelt method the nearest one its class has, a property used inside a method without
`$this->` gets it, a key an array does not have gets `?? 0` where it is added to, `$student.name` becomes
`$student->name`, `elif` becomes `elseif`, and an array joined to text is joined with `implode`; each change is checked
in a copy - with `php -l` - and run. PHP's code is read for logic mistakes by twenty-four checks `php -l` says nothing
of: a loop to `<= count($marks)` that uses its number as a position, an `=` in a condition, a decimal worked out by
arithmetic and then compared exactly, `strpos(...) == false`, which is true for a match at the very start as well as for
none, `^` written as a power, a line read with `fgets` compared with text, though it still ends with its newline, a
`foreach` that gives its copy of each item a new value - `$mark += 5` - which leaves the array as it was, `$value ==
NAN`, which is false even when `$value` is NaN, and a variable inside single quotes - `'Hello, $name'` - which PHP
prints as it is written, `$name` and all, as only double quotes put a value into text; the change makes the quotes
double. The tenth is a root written as a power of one over a number - `$side ** 1/2`, described below with the other
languages that write it - and the eleventh is what `sort` gives back, kept: `$sorted = sort($marks)` puts `$marks`
itself in order and gives `$sorted` only `true`, and so did `rsort`, `usort`, `uasort`, `uksort`, `asort`, `arsort`,
`ksort`, `krsort`, `shuffle`, `natsort` and `natcasesort`. The change sorts the array on a line of its own and then
gives `$sorted` the array. The twelfth is a printf code given to `echo` - `echo "Total: %d", $total` - described below
with the other languages that write it. The thirteenth is the array given what `array_push` gives back - `$marks =
array_push($marks, 90)` - which is how many items it now has, so `$marks` was `int(3)`; the change only adds,
`array_push($marks, 90);`, and a count kept under another name is left alone. The fourteenth is a search's result as the
whole condition - `if (strpos($word, "a"))` or `if (array_search(...))` - which counts a match at position 0 as false:
"apple" had no a; the change is `!== false`. The fifteenth to eighteenth are `$total =+ $mark`, an odd number looked for
with `% 2 == 1`, a time written with `H:m`, and a misspelt name given a value, all described below with the other
languages that write them. The nineteenth and twentieth are a `foreach` by reference whose variable is used again, and
`rtrim` given a word, both described below with the other languages' own library. The twenty-first to twenty-fourth are
an `elseif` that can never run, code after `return`, a second `case` with the same value, and a `catch` an earlier one
takes every exception from, all described below with the other code no run can reach. PHP is tested with PHP 8.4.24.

**Every value is followed through a PHP program**, read by Axiom's own reader, as PHP keeps the tree it reads a file into
to itself. PHP goes on past much that stops other languages, so what it does was measured first, in PHP 8.4.29, and is what
the analyses take it to do: a property or an item read of `null` is `null`, with a warning, and `foreach` over `null` goes
round no times, with another, while a method called on `null`, or a property of it given a value, stops the program with an
Error; `max([])` stops with a ValueError and `count(null)` with a TypeError; `/` and `%` by zero stop with a
DivisionByZeroError, for decimals too, and `fdiv` gives infinity; an array given to another variable is a copy, so
`$names[] = $name` in a function leaves the caller's as it was; and `strpos` gives a place or `false`. Each finding is said
with what PHP says of it. A variable something else can reach - one bound with `&`, `global` or `static`, or shared by a
closure - is not followed. The reader was tried on three open-source projects - Composer, nikic's PHP-Parser and
TheAlgorithms' PHP, 807 files - and reads all of them, each into the same tree nikic's own parser gives. Each file read by
itself, the analyses made 67 claims at first. Each was read against the code, and what made the false ones false was mended;
they now make 37: 15 values nothing reads, 10 uses of what can be `null`, 9 divisions by a number that can be 0 - for 3 of
these, in one file of Composer's, whether it ever is could not be settled by reading - 2 tests that always go one way, and a
result used unchecked that other places check. A method called on an object kept in a variable is not followed into, and
neither is a file brought in under a name worked out as the program runs.

A **Lua** program - a `.lua` file - is read by `luac -p` before it runs, which checks every file of the program and runs
none of it: the files it brings in with `require` are named from the program's folder, as Lua's own search names them -
`require "lib.helpers"` is `lib\helpers.lua` - and a runtime error in one of them is placed there, even one whose
message names no place, at the program's line in its traceback. Lua says what it expected where it stopped, and these
syntax errors become fixes: `!=` becomes `~=`, an `=` in a condition `==`, `total += 5` and `count++` are written out in
full, an `if` or a loop without its `then` or `do` gets it, a block with no `end` gets one where its indentation ends -
Lua names the outer block, as it takes each `end` to close the latest - `else if` becomes `elseif`, and a string or a
bracket left open is closed. While it runs, a name that is nil because it is misspelt becomes the nearest name the file
gives a value to, a `+` joining text becomes `..`, a whole number divided by zero with `//` or `%` gets an answer for
when the divisor is zero, and `name.upper()` - a string's own function called with a dot, which gives it nothing to work
on - becomes `name:upper()`; each change is checked in a copy - with `luac -p` - and run. Lua's code is read for logic
mistakes by sixteen checks Lua says nothing of: a loop from 0 over a list, whose first item is at 1; text compared with
`==` to a number, which in Lua is never equal; a decimal worked out by arithmetic and then compared exactly;
`table.remove` in a loop going forward over the same list, which skips the item after each one it removes; and `local
total = total + mark` inside a loop, which declares a new `total` for the loop alone each time round and leaves the one
outside it as it was - `Total: 0` for marks of 70, 80 and 90; the change takes `local` away. The sixth is `local backup
= marks` taken as a copy: both names are one table, so after `marks[1] = 100`, `backup[1]` prints 100; the change, for a
table made as a list, is `{table.unpack(marks)}`. The seventh is `#` of a table given only keyed entries - `#ages` of
`{Ada = 36, Bob = 20}` is 0, as `#` counts only the items at positions 1, 2, 3 and on - which is left alone wherever the
table is given items at positions, named again, or given a metatable; the change counts the keys with `pairs` on the
lines before. The eighth is a root written as a power of one over a number - `side^1/2` - and the ninth a printf code
given to `print` or `io.write` - `print("Total: %d", total)` - both described below with the other languages that write
them. The tenth is a pattern of `.` alone - `text:gsub(".", ",")`, which turned `3.14` into `,,,,` as `.` is any
character in a pattern, and `find(".")`, which found the first character; the change is `%.`, and `find` given `true` to
take its text as it is is left alone. The eleventh and twelfth are a number asked as a condition - `if #items then` -
and a misspelt name given a value, both described below with the other languages that write them. The thirteenth is a
position worked out with `/` - `marks[#marks / 2]` - described below with the other languages' own library. The
fourteenth to sixteenth are an `elseif` that can never run, a count down written as `for i = 10, 1`, and a function
defined twice, all described below with the other code no run can reach. Lua is tested with Lua 5.4.6.

A **Perl** program - a `.pl` file - is compiled by `perl -wc` before it runs, which runs none of it but its `use` lines
and `BEGIN` blocks, as running it would: its compilation errors are found there, and its warnings - an `=` in a
condition, a name used only once. The modules it uses from its folder or its `lib` folder are checked with it, and what
stops the program in one of them is placed there. Perl carries on past a warning - a value that is undef, text used as a
number - so every warning a run prints is a finding of its own, once however often a loop printed it. Perl's own words
become fixes: a missing `;` is put at the end of the line before, an `if` gets the brackets its condition needs, a
variable `use strict` refused becomes the nearest declared name or is declared with `my`, `elseif` becomes `elsif`, `=`
in a condition `==` or `eq`, a comparison of text with `==` or `<` becomes `eq` or `lt`, a `+` joining text becomes `.`,
a division by zero gets an answer for when the divisor is zero, a misspelt sub becomes the nearest one the file has, a
variable written without its `$` gets it - with `my` under `use strict` when nothing declares it - a `{` left open is
closed where its indentation ends, and a string left open is closed on the line it starts on, which Perl's own hint
names when a later quote stopped it; each change is checked in a copy - with `perl -c` - and run. Perl's code is read
for logic mistakes by twenty-one checks: a loop to `<= scalar(@marks)` that uses its number as a position, text compared
with `==`, a line read from `<STDIN>` and compared with `eq` without `chomp`, a decimal worked out by arithmetic and
then compared exactly, `length(@marks)`, which counts the digits of the array's count - Perl warns of it too, and the
warning and the check are one finding, whose change is `scalar(@marks)` - `^` written as a power, a variable inside
single quotes - `'Hello, $name'` - which Perl prints as it is written, `$name` and all, even with `use warnings`, and a
method called inside text, `"Name: $student->name"`, which Perl does not call: it prints the object,
`Student=HASH(0x...)`, and `->name` after it. The ninth is `my $total = $total + $mark` inside a loop: it declares a new
`$total` for the loop alone each time round, so the one outside it keeps its value - `Total: 0` for marks of 70, 80 and
90, with no warning - and the change takes `my` away. The tenth is numbers put in order by `sort` with nothing to
compare by, which compares them as text, character by character: `sort @marks` of `(10, 9, 100)` gave `10 100 9`, with
no warning. The message names the order the array's own numbers come out in, and the change compares them as numbers -
`sort { $a <=> $b } @marks`; an array given text anywhere is left alone. The eleventh is a root written as a power of
one over a number - `$side ** 1/2` - and the twelfth a printf code given to `print` - `print "Total: %d", $total` - both
described below with the other languages that write them. The thirteenth is `split` given `.` or `|` as quoted text -
`split(".", "3.14")`, which gave no parts, as split reads a regular expression, and `split("|", "a|b")`, which split
between every character, with no warning; the change is `split(/\./, ...)`. The fourteenth is a loop to `$i < $#marks`,
which stops below the last position - `$#marks` is the last position, not the count - so (70, 80, 90) printed 70 and 80;
the change is `<=`. The fifteenth is a date written with `%M` for the month, described below with the other languages
that write it. The sixteenth and seventeenth are `my $name = @_`, and two arrays compared with `==`, both described
below with the other languages' own library. The eighteenth to twentieth are an `elsif` that can never run, a count down
written as `(10..1)`, and code after `return`, all described below with the other code no run can reach. The
twenty-first is `ok(add(5, 2), 7)`, described below with the other tests that never run or can never fail. Perl is
tested with Strawberry Perl 5.42.2.

A **Dart** program - a `.dart` file - is read by `dart analyze` before it runs, with every file it imports, and every
error and warning the analyzer lists is a finding, with its own advice and the problem's name. It is run as `dart
main.dart`, not `dart run`: `dart run` resolves a package's dependencies first, fetching them when it has to, and
a check never downloads - a program whose packages were never fetched says so and stops, unless restoring libraries is
on, which runs `dart pub get` first. An exception is placed at the
first line of the program's own code in its frames, past Dart's own. The analyzer's diagnostics become fixes: a missing
`;`, a misspelt name, function, method or property - the nearest one the file, or Dart's own type, has - `/` stored in
an `int` becomes `~/`, a map lookup stored where null cannot go gets `?? 0`, a number joined to text gets `.toString()`,
`=` in a condition becomes `==`, a `final` variable set again becomes `var`, a named parameter whose type does not allow
the null it has when left out is made `required`, a variable given `null` whose type does not allow it gets a type that
does - `String?` - and `print` given a printf code and its values - `print("Total: %d", total)`, which has too many
positional arguments - puts the values into the text, `print("Total: $total")`, and a bracket left open inside a
value put into text - `"Average: ${average(marks}"` - is closed just before the `}` that ends the value, which the
analyzer's "Expected to find ')'" points at; and while it runs, a whole number divided by zero gets an answer for
when the divisor is zero. Each change is checked in a copy - with `dart analyze` -
and run. Dart's code is read for logic mistakes by thirteen checks, twelve of them of mistakes the analyzer says nothing
of: a loop to `<= marks.length`, two lists compared with `==`, a decimal worked out by arithmetic and then compared
exactly, `^` written as a power, `'$marks.length'` in text, which puts in the value of `marks` alone and prints `[70,
80, 90].length`, and `marks.map((mark) => print(mark));` on a line of its own, which prints nothing: `map` works each
item out only when its result is read, and nothing reads it. The seventh is `var backup = marks;` taken as a copy: both
names are one list, so after `marks.add(100)`, `backup` prints `[70, 80, 90, 100]`; the change is `[...marks]`. The
eighth is a grid made by repeating one row - `List.filled(3, List.filled(3, 0))` - whose rows are then one list, so
`grid[0][0] = 1` changes every row; the change is `List.generate(3, (_) => List.filled(3, 0))`. The ninth is
`removeAt(i)` in a loop counting up through the same list, which skips the item after each one it removes - `[70, 40,
40, 90]` kept a 40; the change counts down. The tenth and eleventh are a String method's result thrown away and an async
function's Future used as its value, both described below with the other languages' own library. The twelfth and
thirteenth are an `else if` that can never run, and an `on` clause an earlier one takes every error from, which the
analyzer warns of - its warning and the check are one finding - both described below with the other code no run can
reach. Dart is tested with Dart 3.13.2.

A **Fortran** program - a `.f90`, `.f95`, `.f03` or `.f08` file - is built with the `gfortran` on PATH, together with
the files beside it that define the modules it uses, each before the files that use it. It is built into Axiom's own
build folder, `.mod` files and all, so nothing is written beside the program, with `-Wall` and `-fcheck=all`: a position
outside an array stops the program at its line, and gfortran often warns of it before the program runs. A whole number
divided by zero stops it with SIGFPE, whose message names no line: the line, and the calls that led to it, are read from
the backtrace the program prints after it. On Windows that backtrace gives only addresses, so they are taken back to
lines by `addr2line` - the one beside gfortran, as Strawberry Perl has it, else one on PATH - for a program linked to be
loaded where its file says, `-Wl,--disable-dynamicbase`, when gfortran's linker takes it. The statement on that line -
an assignment, a `print`, a `write` or a `call` that divides once - is put inside an `if` that uses 0 in the division's
place when the divisor is zero, `if (count == 0) then` ... `else` ... `end if`, as Fortran has no `?:`; a line that also
takes a remainder with `mod` is left as it is. gfortran's own "did you mean" becomes a fix, and
so do `=` in an `if`'s condition, `!=` - which Fortran reads as the start of a comment - a missing `then`, a do loop or
block if left open, text or a bracket left open on its line, a file that ends with no end line for its program or a
subroutine in it, an `intent(in)` argument the subroutine changes, a `parameter` given a new value, and a loop that
reads outside its array, and text joined to a number with `//` in a `print` - `print *, "Total: " // total`, which
gfortran refuses - becomes a list, `print *, "Total: ", total`; each change is checked in a copy - with `gfortran
-fsyntax-only` - and run. Fortran's code is read for logic mistakes by fourteen checks, thirteen of them of mistakes
gfortran says nothing of: two whole numbers divided and kept in a `real`, a program with no `implicit none`, a total
added to in a loop before it is given a value, a double precision decimal worked out by arithmetic and then compared
exactly - not a default `real`, where `0.1 + 0.2 == 0.3` is true - and a root written as a power of one over a number,
`side ** 1/2` - and a percentage that divides first, both described below with the other languages that write them. The
seventh is a double precision name given a decimal with no `d0` - `rate = 0.1` - which is single precision until it is
stored, so `rate` printed `0.10000000149011612`; the change is `0.1d0`, and a decimal single precision holds exactly,
such as 0.5, is left alone. The eighth is an odd number looked for with `mod(n, 2) == 1`, described below with the other
languages that write it. The ninth to eleventh are a value given where a name is declared in a subroutine, and text
declared with a length printed before more or measured with `len`, described below with the other languages' own
library. The twelfth to fourteenth are an `else if` that can never run, code after `return`, and a count down written as
`do i = 10, 1`, which gfortran warns of - its warning and the check are one finding - all described below with the other
code no run can reach. Fortran is tested with gfortran 13.2.0.

A **PowerShell** script - a `.ps1` file - is read by PowerShell's own parser before it runs, which runs none of it, and
every mistake the parser finds is a finding, with PowerShell's name for it; the scripts it dot-sources from its folder
are read with it. PowerShell carries on past most errors - a command not found, a method called on `$null`, a division
by zero - so every error a run prints is a finding of its own, placed in a dot-sourced script when it is there.
Comparisons written as other languages write them - `==`, `!=`, `<`, `<=`, `>=`, `&&`, `||` - become PowerShell's `-eq`,
`-ne`, `-lt`, `-le`, `-ge`, `-and` and `-or`, `else if` becomes `elseif`, a misspelt command the nearest one the script
or PowerShell has, `.Add` on a fixed-size array `+=`, a division by zero gets an answer for when the divisor is zero, a
variable written without its `$` gets it, a `{` left open is closed where its indentation ends - PowerShell names the
outer block, and each `}` is taken to close the `{` at its own indentation - a string or a bracket left open is closed,
and a `catch` PowerShell refuses because an earlier one takes every exception from it is moved before that one; each
change is checked in a copy - with the parser - and run. PowerShell's code is read for logic mistakes by twenty-five
checks it runs without a word: `>` in a condition, which writes a file; `=` in a condition; a loop to `-le
$marks.Count`; a function called as `Area(3, 4)`, which gives its first parameter both values and the second none; text
from `Read-Host` compared with a number by `-gt`, `-lt`, `-ge` or `-le`, which compares it as text - `"7" -gt 17` is
true; text a function writes with `Write-Output` beside the value it gives back with `return`, which comes back with
that value as part of the function's result when the result is kept; `"$marks.Count"` in double quotes, which puts in
the value of `$marks` alone and prints `70 80 90.Count`; a variable in single quotes, `'Hello, $name'`, which is printed
as it is written; and `$value -eq [double]::NaN`, which is false even when `$value` is NaN. The tenth is `$backup =
$marks` taken as a copy: both names are one array, so after `$marks[0] = 100`, `$backup[0]` prints 100; the change is
`$marks.Clone()`. The eleventh is a `foreach` that gives its copy of each item a new value - `$mark += 5` - which left
`70 80 90` as they were; the change goes over the positions, `$marks[$index] += 5`, for an array the script makes
itself. The twelfth and thirteenth are a printf code given to `Write-Host` or `Write-Output` - `Write-Host "Total: %d"
$total` - and text then two numbers joined with `+`, both described below with the other languages that write them. The
fourteenth is a `+` given to `Write-Host` as a word of its own - `Write-Host "Total: " + $total` - which wrote `Total: +
150`, the `+` and all, as each word after `Write-Host` is a thing to write; the change brackets the sum, `Write-Host
("Total: " + $total)`. The fifteenth is a function of the script's own given its values with commas - `Get-Area 3, 4` -
which a comma makes one list, so the function gave back nothing at all; the change is `Get-Area 3 4`, and a call with
fewer values than parameters, a list given on purpose, is left alone. The sixteenth to nineteenth are `$total =+ $mark`,
an odd number looked for with `% 2 -eq 1`, a date written with `mm` for the month, and a misspelt name given a value,
all described below with the other languages that write them. The twentieth to twenty-second are `-contains` used on
text, `$items -eq $null` with the array on the left, and two answers from `Read-Host` added, all described below with
the other languages' own library. The twenty-third to twenty-fifth are an `elseif` that can never run, code after
`return`, and a function defined twice, all described below with the other code no run can reach. PowerShell is tested
with Windows PowerShell 5.1.

**Every value is followed through a PowerShell script**, read by the same parser. PowerShell goes on where other languages
stop, so what it does was measured first, and is what the analyses take it to do: a property of `$null` is `$null`, and so
is an item past an array's end, while a method called on `$null`, an item written past an array's end and `.Add` on an
array are errors; an error stops its own line and `throw` stops the script; a hashtable given a new value for a key it has
counts as changed while `foreach` goes through it; and `[int]5.5` is 6. What a function's own words refuse - `[Parameter(Mandatory)]`,
`[ValidateRange(1, 5)]` - is a check like any other, so `Set-Level 9` is found before it is run. Text from `Read-Host` that
reaches `Invoke-Expression`, straight or through a function or a pipe, is said to run as code. `$x = $list.Remove($name)`
is left alone, as that is how a script keeps a result from being printed, and so is what a script block sets, which the
command it is handed to may read. On 220 scripts that came with Windows, Visual Studio, Git, Node.js and the other programs
of this project's own computer, 124,638 lines, each claim was read against the code, and what made the false ones false was
mended. It now makes 27: 14 values nothing reads, such as `$RegistyItem`, a misspelt name whose test then reads another; 3
replaced before anything reads them; 9 tests that always go one way; and a division by a total that can be 0.

A **Bash** script - a `.sh` or `.bash` file - is read by `bash -n` before it runs, which runs none of it, and then run
by Bash: the one on PATH, or on Windows the one Git brings with it, `bash.exe` in Git's own `bin` folder. The `bash.exe`
in Windows' own folder starts Linux instead, and is never used. A script whose first line names a shell Bash is not -
zsh, fish, ksh - is not run as if it were Bash's, and the reason is said. Bash reads a script a command at a time and
goes on past most errors - a command not found, a division by zero, a test it cannot make - so every error a run prints
is a finding of its own, placed in a script it brings in with `source` when it is there; and a message a program prints
without a line - `cat: marks.txt: No such file or directory` - is placed at the only line of the script that can have
run it, or not at all. When a folder is chosen, its shell scripts are read by Bash and by Axiom and not run, as they are
often what clears, installs or sends a project; one is run when it is opened on its own.

What Bash does not read becomes a change: `else if` becomes `elif`; a missing `then` or `do` goes at the line's end, and
a missing `fi`, `done`, `esac` or `}` where the indentation says; `if (mark > 50) {` becomes `if (( mark > 50 )); then`;
an empty block gets `:`, the command that does nothing; `[[ ... ]` gets its second `]`; `add(a, b) {` becomes `add() {`
with `local a=$1 b=$2`, and `add(2, 3)` becomes `add 2 3`; `marks = (70 80)` loses its spaces; a quote or a bracket
never closed is closed; and a here-document whose last word is indented has it moved to the line's start. So does what a
command met: `mark = 70` and `$mark=70` become `mark=70`, `[$mark` gets its space and a `[` with no `]` its end, a
misspelt command becomes the nearest one there is, a function called above where it is made is moved above the call,
`total=add 2 3` becomes `total=$(add 2 3)`, a value put unquoted into a test is quoted, a number such as `08`, which
Bash reads in base eight, loses its 0, or is read in base ten with `10#` when a variable holds it, a sum with a decimal
in it is worked out by awk, a division by zero gets an answer for when the divisor is zero, and outside a function
`local` is taken off and `return` becomes `exit`. Each change is checked in a copy - with `bash -n` - and run.

Bash's code is read for logic mistakes by thirty-four checks, mostly of lines Bash runs without a word. Of what a test
asks: `[ "$mark" > 50 ]`, where `>` writes a file named 50, so 9 passed; `[[ $mark > 50 ]]`, which asks which text comes
later in the alphabet, so 100 failed; `[ $mark=70 ]` and `[ false ]`, one word, which is true whenever it is not empty;
`[ "$answer" = "yes" -o "y" ]`, whose `"y"` is a question of its own, and never empty; `[ -n $name ]`, true for an empty
name; a pattern in quotes, `[[ $typed =~ "^[0-9]+$" ]]`, which is then only its characters; `(( mark = 6 ))`, which
gives `mark` 6; and a `*)` above another choice of a `case`. Of values lost: a total added to in a loop after a `|`, or
inside `( )`, both of which run in a shell of their own, so 70 and 80 came to 0 - the change gives the loop its lines
with `<`; `$?` read after another command; `local answer=$(check)`, whose `local` succeeded whatever `check` did; an
answer given with `return` to `$( )`, which takes what is printed; `return 256`, which is 0; and a function's name kept
where its output was meant. Of sums: `total=$total+$mark`, the text `0+70+80`; `count+=1`, which made 5 into 51; and
`right / all * 100`, 0 for 45 of 60. Of lists: `$marks`, `${#marks}` and `marks+=95`, each of which is about the first
item alone; commas between items, which become part of them; and `{1..$last}`, which went round once, with the text
`{1..3}`. Of files: `>` inside a loop, which kept only the last line; `sort names.txt > names.txt`, which empties the
file before `sort` reads it; `for file in $(ls)` and `for line in $(cat people.txt)`, which are cut at every space; and
`rm -r "$folder/"*` where `$folder` can be empty, which leaves `/*` - Axiom reads that one, and never runs it to show
it. Of names and text: a misspelt name, which Bash takes for an empty one; `$name_mark` where `${name}_mark` was meant;
`'Hello $name'`, printed as it is written; `echo "one\ntwo"`, which printed the `\n`; a function made twice; and a list,
`[[ ]]` or another of Bash's own forms in a script whose first line asks for `sh`. Bash is tested with Bash 5.3.15.

**Every value is followed through a Bash script**, read by Axiom's own reader, as Bash keeps the tree it reads a script
into to itself. What Bash does was measured first, in Bash 5.3.15, and is what the analyses take it to do: a name never
given a value is empty as text and 0 in a sum; `$(( ))` holds whole numbers only, so `-7 / 2` is -3, and wraps round
past the largest; a division by 0 gives up the whole command it is in, and any function that was called from, and goes
on with the script's next line; `[ 05 -eq 5 ]` is true and `[ 05 = 5 ]` false; `[ "" -gt 5 ]` prints an error and is
false; what a pipe's parts and `( )` give a variable goes when they end; a function sees and can change the `local`
variables of the one that called it; and under `set -e` a command that fails ends the script, unless something asks
whether it did. So it finds a division by a count that can be 0, a test that always goes one way, a loop that never ends
or never runs, a function that never stops calling itself, a value nothing reads, a total replaced each time round, and
text someone typed that reaches `eval`, `bash -c` or a query of `sqlite3`. The reader was tried on the 528 Bash scripts
of five open-source projects - bats-core, pyenv, pi-hole, nvm and Exercism's Bash exercises - 118,001 lines: 519 gave
the same tree that another reader of Bash, sh-syntax, gives, and in the other nine, gone through by hand, the difference
was a slip of that reader's or only where a part is said to end. On 1,451 scripts made by breaking those at random, it
and `bash -n` agreed in 1,449 on whether the script reads at all. The analyses now make one claim on the 528, and it is
right: in pi-hole's `piholeDebug.sh`, a line that asks whether `${file_lines}` is empty stands inside an `if` that has
already asked. A script brought in with `source` is read, but a call to one of its functions is not followed into, and
of what a command prints, only that `wc -l` and `grep -c` print a count is known.

A **Kotlin** program - a `.kt` file - is built by the Kotlin compiler and run by Java. The compiler is a Java program, so
Axiom starts it with the `java` of a JDK on this computer, and installs nothing for it: the one `KOTLIN_HOME` names, the
one on PATH, or else the newest that Scoop, SDKMAN or Chocolatey put here or that IntelliJ IDEA or Android Studio
brought with it. How it ran says which. What is built goes into Axiom's build folder, and nothing is written into the
program's. A file under a Gradle or Maven project's `src/main/kotlin` is built with every Kotlin file there, with the Java files
in the project's `src/main/java`, and with the libraries it names that are on this computer. When one is not, the errors
that may be there only because of it are not shown as mistakes: a note says which library it is and how many they were. Anywhere else, a program is the chosen file and the Kotlin files
around it that its code uses, and a file that defines a name the chosen file defines too is another program, and left
out. A `.kts` script is not read. A Java file that uses its project's Kotlin is built without it, and that is said too.

Java's trace numbers the lines of an inlined function - `first { ... }`, `forEach`, or one of the program's own - from
past the end of the file: `marks.kt:23`, for a file of 17 lines. The class Kotlin built holds a map of them, which Axiom
reads, so each line of a crash is said where it was written. The `!!` that stops a program on a null comes with no
message, so what was null is read from the line, and followed back as a Java program's is: a copy prints what each name
was given, and what each `return` gave back. Only a function whose body is in braces is followed, not `fun find() = ...`.

What the compiler refuses becomes a change: `let` or `const` becomes `val`, and `val` `var` where it is given a second
value; Java's `int total = 0;`, `String[] names` and `for (int i = 0; i < 3; i++)` are written as Kotlin writes them;
`a ? b : c` becomes `if (a) b else c`; `new` goes, and `elif`, `None` and `&&` written as `and` become Kotlin's own; a
misspelt name becomes the nearest there is; a name from a library gets its `import`; `.` becomes `?.` where the value
may be null, or a value is given for when it is; `listOf` becomes `mutableListOf` where something is added; a value is
turned into the type that is asked for; and `open`, `override`, `suspend` and a class's own `val` are put where the
message asks for them. So does what stops a program: `/` by zero, `first { }` with nothing that fits, `0..marks.size`, a
function that never stops calling itself, and a list changed by the loop that walks it. There are 64 such rules,
and 184 programs with a mistake in each, whose messages were taken from Kotlin 2.5.0, hold them to what Kotlin says.

Kotlin's code is read for logic mistakes by 60 checks. Nine are its own: `0..marks.size` used as positions;
`"$word.length"`, which prints the word and then `.length`; an array printed as it is, `[I@` and a code;
`(7 / 2).toDouble()`, which is 3.0; `===` between two texts; `line.split("\\s+")`, which looks for the characters `\s+`, as
Kotlin's `split` takes plain text; `List(3) { row }`, whose rows are one row; `digit.code` taken for the digit a Char
shows; and two decimals compared with `==`. The others are those described below with the languages that share them. Each was
held to a pair of programs, one with the mistake and one without, built and run with Kotlin 2.5.0.

**Every value is followed through a Kotlin program**, read by Axiom's own reader. What Kotlin
does was measured first, in Kotlin 2.5.0, and is what the analyses take it to do: a value whose
type has no `?` is never null, and the compiler refuses `.` on one that has, so only `!!` is said to stop on a null;
which function a call goes to follows Kotlin's own order, a class's own before one added to it from outside; a class is
final unless it says `open`; and a `return` inside braces handed to another function leaves the function around it, if
those braces are run at all. The reader was tried on the 3,026 Kotlin files of okhttp, kotlinx.coroutines, Exposed,
Exercism's Kotlin exercises and TheAlgorithms' Kotlin. For 3,020 it gave the same tree as Kotlin's own parser; two are
refused by both; and the other four differ only in how the two trees were printed. The analyses make 599 claims on them:
536 in three of okhttp's test files, which only check that its old names still compile, mostly by giving a variable a
value that nothing reads, and 63 in all the rest. A failure worked out by reading Kotlin is not run to show it happens,
only Java's own locks are followed, not a coroutine's `Mutex`, and what a fix changes is not worked out.

A **Swift** program - a `.swift` file - is built with `swiftc` and run: the one on PATH, or else the newest that swift.org's
installer put on this computer. What is built goes into Axiom's build folder. A program is the chosen file and the Swift
files beside it that its code uses, and a file that defines a name the chosen file defines too, or that does something by
itself, is another program; code pasted in is saved as `main.swift`. In a package - a folder with a `Package.swift` - the
program is the target the file is in, built with the package's other targets that it needs. Axiom never runs `swift
build`, which would download the packages it names, so a program that imports one of those does not build here, and how
it ran says which they are. A package's tests are not run, and an Xcode project is not read.

What the compiler refuses becomes a change: what `swiftc` itself suggests, where the program then builds, or a rule of
Axiom's - `String(age)` in `"Age: " + age`, `Double(count)` where a whole number meets a fraction, `??` and what to take
instead for a value that may be `nil`, a label a call left out, `mutating`, `throws` and `try` where the message asks for
them, and `let`, `func`, `else if`, `print`, `.count`, `+= 1` and `0..<3` for how other languages write those. So does what
stops a program: `/` and `%` by zero, `0...marks.count`, a range that runs backwards, `!` on a text that is no number, an
item taken from an empty list, and a function that never stops calling itself. There are 61 such rules, and 173 programs
with a mistake in each, whose messages were taken from Swift 6.4.4, hold them to what Swift says. Errors that are there
only because of another are left out, and a crash that names no line - a cast with `as!` that fails, an error nothing
caught - is given one only where a single line of the program can be it.

Swift's code is read for logic mistakes by 53 checks. Six are about its own ways: `0...marks.count` used as positions; a
struct taken from an array and changed, which changes a copy; `Array(repeating: Seat(), count: 3)` of a class, which is one
object three times; `Double(7 / 2)`, which is 3.0; a name in `main.swift` read above the line that gives it a value, which
Swift builds without a word, and which then reads 0 or stops; and two decimals compared with `==`. The others are those
described below with the languages that share them. Each was held to a pair of programs, one with the mistake and one
without, built and run with Swift 6.4.4.

**Every value is followed through a Swift program**, read by Axiom's own reader. What Swift does was measured first, in
Swift 6.4.4, and is what the analyses take it to do: a sum that does not fit its type stops the program, and `&+` goes
round; a struct, an array and a dictionary are copied when they are given to another name, and an object of a class is
not; a value whose type has no `?` is never `nil`; and `guard` leaves when its test fails. The reader was tried on the
2,309 Swift files of Alamofire, Vapor, swift-collections, swift-algorithms, swift-argument-parser, Exercism's Swift
exercises and the Swift Algorithm Club. For 2,281 it gave the same tree as Swift's own parser, for 18 a different one, and
of 10 Swift's parser gives no whole tree itself. The analyses make 34 claims on them. What is not done for Swift yet: a
`nil` is not followed back to the line that gave it, a failure worked out by reading is not run to show it happens, and
what a fix changes is not worked out.

An **SQL** script - a `.sql` file - is run in SQLite, the one that is a part of Windows 10 and later, so nothing has to
be installed for it. Its database is made in memory for that one check and is gone when the check ends: no database of
yours is opened or changed. Where the script uses tables it does not make, the scripts beside it that make them run
first, then the ones that fill them: `schema.sql`, `data.sql`, `queries.sql`. Queries for a database you have already,
with its tables made by no script there, are no mistake: they are read, what cannot be read is found, and the lines that
need those tables are named as not run. The lines for SQLite's own shell that say what runs, or how it is printed, are
followed - `.read`, `.import`, `.mode`, `.headers`, `.separator`, `.nullvalue`, `.print`, `.bail`, `.quit` - and the
others are named, not run. Where one of those may hold what comes after it - `.restore`, a file that is not there,
`ATTACH` - the script is only read, and the line is named. So is a script written for another database: `NVL` is
Oracle's, `AUTO_INCREMENT` MySQL's, `TOP` SQL Server's, `::` PostgreSQL's, and the note says which word on which line is
not in SQLite. Such a script is read by that database's own rules. What SQLite's own shell has and the SQLite of Windows
was built without is no mistake of a script's: the maths functions - `sqrt`, `pow`, `ceil` - are given to it here, and a
statement that needs another, such as `REGEXP`, `median` or `generate_series`, is named as not run.

SQLite goes on after a statement it refuses, so each refused statement is a mistake of its own, in SQLite's words and
with the line the mistake is on, where SQLite's shell gives the line its statement starts on. A statement refused only
because the one that should have made its table was refused is counted with that one. 33 rules put right what SQLite
refuses: a misspelt table, column, function or word of SQL's; a comma, a bracket, a quote or a word too many, or left
out; a text without its quotes; `==`, `&&`, `//` and `#` from other languages; the parts of a query out of their order;
WHERE where HAVING has to be; a column that two tables have; a key that is taken. Several in one statement are put right
together. No change is offered that SQLite was not asked about first: the statement is run with it, on the tables as the
script had made them by then. The change is then made in a copy, and the whole script run again. 93 scripts with a
mistake in each, and two of them with many, hold what is said of each to what was read through by hand.

What SQL runs without a word is read for by 44 checks: `= NULL`; `NOT IN` a list with a NULL in it; a LEFT JOIN that
WHERE undoes; COUNT(*) that counts a customer with no orders as having one; a sum that takes a value once for each row
of another table; two tables with nothing to join them; AND and OR with no brackets; `7 / 2`, which is 3; a last day
that ends at midnight; a comma left out, so that one column is shown under the other's name; a column beside COUNT that
has many values; numbers kept as texts, where '9' comes after '10'; LIMIT with no ORDER BY; a row that refers to one
that is not there; and the heading of a file imported as a row. Where the script can be run, a check goes by the rows
the tables hold by then, and says what they show: *2 rows of `customers` are met 3 times in all here*. Each check is
held to a pair of scripts, one with the mistake and one without, and what is said of PostgreSQL beside SQLite was tried
in PostgreSQL 19.

The reader of SQL is Axiom's own. Over PostgreSQL's 237 regression scripts, it and PostgreSQL's own parser both read
34,477 statements and both refuse 133; 363 are read by PostgreSQL's alone and 188 by Axiom's alone. Of the 2,072
statements in the SQLite exercises of Exercism, it does not read one. The checks say five things of those 436 scripts,
all of them true - a column made for whole numbers that is given sentences - nothing of pgexercises' 71 model answers,
and nothing of the 54 scripts that make and fill its tables and those of the Sakila and Chinook databases. What an SQL
script does is not followed value by value as a program's is, a script for another database is read and never run, and
SQL written in another language's text is not read.

An **Elixir** program - an `.exs` or `.ex` file - is compiled by Elixir itself before it runs, through a small check of
Axiom's that runs none of it but what sits directly inside a `defmodule`, as running it would: Elixir's parser reads
the file, each module is compiled, and the rest is compiled into a function that is never called - so `IO.gets` waits
for nothing and `Code.require_file` brings nothing in. A file of ExUnit tests, whose `use ExUnit.Case` will not compile
without ExUnit's application running, is checked with that application started when its own top level calls
`ExUnit.start()`, and its tests are not run; the check had refused every such file, one that ran to "Result: 1 passed"
among them. Every error and warning Elixir would give as the program ran is a finding, in its own words and at the line
and column it names; the files the program brings in with `Code.require_file` are checked with it, and what stops the
program in one of them is placed there. A script that installs packages with `Mix.install` is not run, as that downloads
them. Elixir's own words become fixes: an undefined variable or function becomes the nearest one the file has, Elixir's
own "Did you mean" for a function or a map's key is the change, a `+` joining text becomes `<>`, a division by zero gets
an answer for when the divisor is zero, `marks[0]` on a list becomes `Enum.at(marks, 0)`, a number read from text with
its newline still on is trimmed first, `length` given text - "1st argument: not a list" - becomes `String.length`, a
block with no `do` gets one, and a block with no `end` gets one, lined up with its start; each change is checked in a
copy - compiled by Elixir - and run. Elixir's code is read for logic mistakes by sixteen checks: a range to
`0..length(marks)` used with `Enum.at`, which takes in the length; a line read with `IO.gets` compared with text, though
it still ends with its newline; `Map.put` or `String.upcase` on a line of its own, whose changed copy is lost; a decimal
worked out by arithmetic and then compared exactly; `if mark = 40 do`, which gives `mark` the value; and a variable
given a new value inside `fn`, `for` or `if`, which leaves the one outside as it was - Elixir warns of it only as an
unused variable, and the warning and the check are one finding, whose change gives the block's result to the variable.
The seventh is `Enum.each` where `Enum.map` was meant - `doubled = Enum.each(marks, fn mark -> mark * 2 end)`, or the
same through `|>` - which gives back `:ok`, not what its function worked out, with no warning; the change is `Enum.map`.
The eighth is text compared with a number - a line read with `IO.gets`, or text in quotes - which Elixir never counts
equal to one, so `"7" == 7` was false, and orders after every number, so `"7" > 10` was true; the change is
`String.to_integer`, after `String.trim` for a line still ending with its newline. The ninth to eleventh are an odd
number looked for with `rem(n, 2) == 1`, a date written with `%M` for the month, and a number asked as a condition - `if
rem(n, 2) do` - all described below with the other languages that write them. The twelfth to fourteenth are `IO.puts` of
a list of numbers, `String.split` with `""`, and a map made with text keys read with an atom, all described below with
the other languages' own library. The fifteenth is a `cond` clause that can never run, described below with the other
code no run can reach. The sixteenth is an ExUnit test written as `def test_add`, described below with the other tests
that never run or can never fail. Elixir is tested with Elixir 1.20.4 on Erlang/OTP 29, here and on GitHub's Windows
computers.

An **Erlang** program - an `.erl` file - is compiled by `erlc -Wall` into Axiom's own build folder, together with
the modules beside it that it calls, so nothing is written into the program's; every error and warning erlc gives is a
finding, at the line and column it names. It is started at the chosen module's own `main/0`, `main/1` or `start/0` - a
module that exports none of them is not run - by a small module of Axiom's, which prints what stopped the program as
Erlang's shell does, `** exception error:` and the functions it was in, so a crash is placed at its line, in a module
the program calls too; what stopped it is given Erlang's own name for its reason, such as `badarith` or
`function_clause`, and no crash dump is written. erlc's own "did you mean" for a variable or a function is the change,
and these become fixes too: `and` and `or` between comparisons become `andalso` and `orelse`, a missing full stop, comma
or semicolon is put at the end of the line before, a line read as a number is trimmed of its newline first, a division
by zero gets an answer for when the divisor is zero, a name written with a small first letter - an atom - is made a
variable to the end of its function, and `io:format` given its value on its own - `io:format("Total: ~p~n", Total)`,
which stops with `badarg` and names no line of the program - is given it in a list, `[Total]`; each change is checked in
a copy - compiled by erlc - and run. Erlang's code is read for logic mistakes by ten checks: a line read with
`io:get_line` compared with a number, which is always true, as text sorts after every number; the same line compared
with text, though it still ends with its newline; a decimal worked out by arithmetic and then compared exactly; a list
of numbers printed with `~p`, which prints `[80, 70, 90]` as `"PFZ"`; a number joined to text with `++` in `io:format`;
and `lists:sort` or another function that gives back a changed copy, called on a line of its own. The seventh is an odd
number looked for with `N rem 2 == 1`, described below with the other languages that write it. The eighth is `lists:nth`
from position 0, described below with the other languages' own library. The ninth is an `if` clause that can never run,
described below with the other code no run can reach. The tenth is an EUnit test named `test_add`, which erlc warns is
unused - its warning and the check are one finding - described below with the other tests that never run or can never
fail. Erlang is tested with Erlang/OTP 29.0.6, here and on GitHub's Windows computers.

An **F#** script - an `.fsx` file - is checked by F# Interactive, `dotnet fsi --typecheck-only`, before it runs, which
checks the script and the files it loads with `#load` and runs none of it. F# stops at its first error, so a check names
one, with the warnings and notes it gave before it; each is a finding, with F#'s own number for it - `FS0039` - at the
line and column it names. The one message that is not the script's - `FS0971: Undefined value 'it'`, which the check
gives a script that is one expression and nothing else - is left out, as that script runs as it should. The script is
run by F# Interactive with `--optimize-`, as optimised F# can name the wrong line for a crash, and what stops it -
.NET's own exception, such as `System.DivideByZeroException` - is placed at its line, in a file the script loads too; a
function that calls itself for ever is named by the call .NET saw repeated, as .NET gives that no line. A script that
brings in a NuGet package with `#r "nuget: ..."` is not run, as F# Interactive would download it. F#'s own words become
fixes: its "Maybe you want one of the following" is the change, a function that calls itself gets `rec`, a value given a
new one with `<-` is declared `mutable`, `!=` and `==` become `<>` and `=`, `return` is taken out, a `for` with no `do`
and an `if` with no `then` get them, `!finished` becomes `not finished`, a `%` in a printf format becomes the one for
its value's type, `area(3, 4)` becomes `area 3 4`, a number joined to text with `+` gets `string`, a bracket left open
is closed, `[70, 80, 90]` - one tuple - becomes `[70; 80; 90]`, `count = count + 1` inside a function becomes `count <-
count + 1`, a whole number divided by zero gets an answer for when the divisor is zero, and a loop to `marks.Length`
stops at `marks.Length - 1`; each change is checked in a copy - with `dotnet fsi --typecheck-only`, through the script
that loads it when another does - and run. F#'s code is read for logic mistakes by fifteen checks F# says nothing of:
`total = total + 70` on a line of the script's own, which compares and changes nothing; `List.sort marks` on a line of
its own there, whose new list is lost; `float (total / count)` of two whole numbers; a loop to `marks.Length` that reads
`marks.[index]`; a decimal worked out by arithmetic and then compared exactly; a line read with `stdin.ReadLine()`
compared with a number in quotes, which compares the two as text; `value = nan` in a condition, which is false even when
the value is NaN; and text with `{name}` in it but no `$` before its quote - `printfn "Hello, {name}"` - which prints
`Hello, {name}`, braces and all - and a percentage that divides first, an odd number looked for with `n % 2 = 1`, and a
date written with `mm` for the month, described below with the other languages that write them. The twelfth and
thirteenth are a grid made with `Array.create` of one array, and `int` of a char for its digit, both described below
with the other languages' own library. The fourteenth and fifteenth are an `elif` that can never run and a count down
written as `10 .. 1`, both described below with the other code no run can reach. F# is tested with F# Interactive 15.2,
F# 10, from the .NET SDK 10.0.400.

A **TypeScript** program - a `.ts`, `.mts` or `.cts` file - is run by Node.js itself, which runs TypeScript by taking
its types out, with the Node.js the program's project and code ask for. It is not run with `npx tsx`: npm installs a
package it does not have, and with no one at a terminal to ask it says yes by itself, and a check never downloads; a
Node.js that does not run TypeScript itself - its `process.features.typescript` says so - is said to be one, and the
program is not run, though in Quick mode it is read all the same, and the report says why it was not run. Its
**types are checked by TypeScript's own compiler, `tsc`**, when this computer has one already -
the project's own, in a `node_modules` above the program, or else one installed with npm for every project. A check
never downloads one: with none here, a note says the types were not checked. A program with a `tsconfig.json` - in its
folder, or one above it up to its project's - is checked as the project says. A file on its own is checked the way
Node.js runs it: strictly, as `tsc --init` sets a project up, with an import's `.ts` allowed, and every file a module,
as Node.js runs each: told `--module nodenext`, TypeScript 7.0.2 called a top-level `await` an error in a file Node.js
ran, and, left to read a file with no import as a script, it took the file's `const top` for a second `top`, the
browser's own. Each type error is a finding at its line, with tsc's own code for it - `TS2322` - and twenty of them have
a guide of their own; the program still runs, as Node.js runs it with the types taken out unchecked, so `const total:
number = "ten"` is found, and still prints `ten1`. tsc's own "Did you mean" for a name or a property becomes a fix, and
so does a `const` given a new value, which becomes `let` - the changes Node's own errors get when the program reaches
those lines, so each such mistake is one finding. When Node's own type definitions, `@types/node`, are not here, what
tsc says only of them - `process`, `require`, `node:readline` - is left out of the findings and named in the note, as
not type-checked; when they are, tsc is given them. Before it runs, its Node.js checks every file of the program with a
small check of Axiom's that runs none of it: Node's own `stripTypeScriptTypes` takes the types out - failing, in Node's
words and at the line it names, on TypeScript it cannot read, such as a bracket left open, or cannot run with its types
taken out, such as an `enum`, a `namespace` or a parameter property - and what is left is compiled as a module, which
finds JavaScript's own errors, such as a name declared twice. Once its types are out the program is JavaScript, so a
crash is read as JavaScript's, at the lines of the `.ts` file as written, in a file it imports too, and JavaScript's fix
rules are TypeScript's: a misspelt name, a `const` given a new value, and an import without its extension -
`'./helpers'` for `'./helpers.ts'`, which Node finds only by its whole name - become fixes, and so do a bracket, a
closing brace or a quote left open, a `)` missing before a block's `{`, and a comma missing between two items; each
change is checked in a copy - by the same check - and run. JavaScript's 95 logic checks read it too, in the JavaScript
Node runs - its lines with every type replaced by spaces, by Node's own `stripTypeScriptTypes`, so each line and column
is where it was - and a check's change is made to the lines as written, types and all: `for (let i: number = 0; i <=
names.length; i++)` becomes `for (let i: number = 0; i < names.length; i++)`. The Node.js the program runs with takes
the types out; a JSX file's and a Vue component's, which no Node.js runs, the one on PATH. When no Node.js is found,
when that one does not strip types, or when it cannot take them out of a file - an `enum`, say - JavaScript's checks
read none of that file: the report says so, and why - for a file it could not read, in Node's own words and at the line
it names - and counts only the checks that did read it. Each Node.js that takes the types out is kept running to take
them out of file after file, and ends 10 seconds after the last: on this project's own computer the checks of 1,930
`.ts` files took a median of 21 ms each, where starting Node.js for every file took 134 ms. A Node.js whose stripper
fails on a file - code nested 2,000 deep makes Node's fail, and then fail on every file after it while that Node.js
runs - is ended there: the file is given once more to a Node.js started afresh, and when that one fails too,
JavaScript's checks are said to read none of it, in Node's own words, while the next file goes to a fresh Node.js.
**Every value is followed through a TypeScript file**, as through a JavaScript one, once Node.js has taken its types out -
an `enum`, a `namespace` or a parameter property, which Node.js cannot take out, leaves the file unread, and the report says
so. The types say more than JavaScript does: a list from a `Set`, so `known.includes(word)` in a loop is said to be slow
only of a list; and what may be missing - `user?: User` may be undefined, `User | null` may be null, and a parameter
declared plain `User` is taken at its word. So is the code's own word that something is there, `user!` and `user as User`.
A type that says nothing either way - `any`, `unknown`, one the caller chooses, or one written in a way this does not read,
such as `User["name"]` - claims nothing. On 1,141 TypeScript files of three open projects - Vue's core, Excalidraw and
TheAlgorithms' TypeScript - it first said 113 things, many of them wrong when read against the code, and each cause of a
wrong one was mended. It now says 26 in 15 to 19 seconds on this project's own computer, each read against the code and
none found wrong - 14 of them a list searched in a loop - and reads all but the 91 files Node.js itself cannot take the
types out of.
TypeScript is tested with Node.js 24.19 and TypeScript 7.0.2.

None of these versions is chosen by hand: each program's is worked out from its project and its own code, every time it
is checked, and how it ran says which version that was and why.

A C# program is built with **the .NET SDK dotnet chooses** - the newest here, unless a `global.json` above it asks for
another, which dotnet itself is asked - and how it ran says which SDK, the C# its project is built as, and the C# its
code needs; Settings lists the SDKs. The C# a project is built as is its `LangVersion`, when it sets one as a number,
else the C# its target framework comes with, from Microsoft's table: C# 14 for .NET 10, 13 for .NET 9, 12 for .NET 8,
and so on back to 9 for .NET 5, 8 for .NET Core 3 and .NET Standard 2.1, and 7.3 for anything older, .NET Framework
among them - read from its `.csproj` and the `Directory.Build.props` above it. The C# its code needs is worked out by
the C# compiler Axiom carries: the program is compiled as C# 7.3, 8 and so on to 13, and the oldest that compiles
it with no error the newest C# would not also report is the C# it needs, named in the compiler's own words - "uses
primary constructors at line 3, which C# 12 added". The oldest rather than what C# 7.3 asks for, as older C# reads some
newer code as something else: a record struct read as C# 7.3 looks like a primary constructor, which is C# 12's, though
record structs are C# 10's. What this compiler has only as a preview, such as C# 14's null-conditional assignment, is
said as needing a C# later than 13. When the compiler says the code uses what a later C# added than the project is
built as, a note says which .NET to target - C# 13 is supported on .NET 9 and later - and whether an SDK here builds
for it, or to raise the `LangVersion` that decides; when a project targets a later .NET than the SDK can build for, or
its `global.json` asks for an SDK that is not here, or the code needs a C# no SDK here builds for, a note says so and
what to install or change.

A C or C++ program is built **the way its Makefile or CMakeLists.txt says**, when one beside it, or in a folder up to four
above it, builds it: from the files the build file builds it from, with its headers looked for in the folders it names,
and with what it defines, the libraries it links and the standard it is written to. Axiom reads the build file and
builds the program itself, with the compiler it found - it never runs make or CMake, or anything they would run. A
Makefile is read as GNU make reads it: its variables, `$(wildcard)`, `$(patsubst)` and make's other functions, `ifeq` and
`ifdef`, the files it includes, pattern and suffix rules, `vpath`, rules a template makes with `$(eval)`, and make's own
rules for a target with no recipe of its own. A CMake project is read from its highest CMakeLists.txt as CMake runs it -
variables and lists, `if`, `foreach` and functions, `file(GLOB)` and `add_subdirectory` - and from its targets:
`add_executable`, `add_library`, and the `target_` commands that give them sources, include folders, definitions,
standards and libraries, with what a library passes on to whatever links it. It is read as an IDE configures a project for
debugging, which is how Axiom builds; with `CMAKE_C_STANDARD 11`, CMake gives gcc `-std=gnu11`, as its extensions are
on unless the project turns them off, and so does Axiom. So a project with its sources in `src` and its headers in
`include` builds with its headers found, and a folder of exercises, each with its own `main`, builds the one the chosen
file belongs to - and a header's fix is checked by building that program with the changed header. What only running
something could say - `$(shell ...)`, `execute_process`, a header `configure_file` would write, a package `find_package`
would look for - is not guessed at: how the program ran names it. A library linked by name that is not on this computer -
neither in a folder the build file names nor where gcc looks, which gcc says when asked - is left out rather than failing
the whole build, and how it ran says so: TheAlgorithms' C searches link `function_timer`, a library the project builds in
a folder of its own, and without that folder the three in its `pattern_search` folder, which use nothing from it, were said not to build, with no reason
given. If a program does use a library left out, building it names each function of it that is missing; and when the
linker cannot find a library at all, that is said in its own words, with what to do. A file the build file builds into more than one program
is built as the one of them built by default - by plain `make`, or CMake's `all` - that is not a test, or else the one
that is not a test, or else the one built by default. When two are as likely as each other, as for a helper two
exercises share that are both built by default, it is built as if there were no build file, and how it ran says why; so
is a program whose files the build file names in a way Axiom cannot follow, or that it builds from C and C++ files
together. With no build file, C and C++ are built with the other files of their language beside them when exactly one of
them all has a `main`. The standard is the one the build file gives; without one, C is
built to the compiler's own standard and C++ to C++17 - and when the program **does not build as that**, the compiler is
asked which standard its code is written to. gcc or clang compiles it, for its syntax only, as the standards either side:
C++20 and C++23, then C++14 for code that uses what C++17 took out; C23, then C17. The first the compiler takes it as,
with fewer errors and none it did not already give, is the one it is written to: it is built as that, its fixes are
checked as that, and a note says so in the compiler's own words - g++ 13.2 says of a concept read as C++17 "'concept'
does not name a type; did you mean 'const'?", and the note quotes it. A mistake of the program's own is wrong as every
standard, so it changes nothing. Axiom keeps no list of which feature came in which standard of C or C++: the
compiler is the one that knows. A program built with MSVC keeps to the standard it was given.

A C or C++ program that **crashes without a word** - Windows stops one that reads through a null pointer, divides a
whole number by zero or runs out of stack, and nothing is printed - is built again to find where, and run once more.
With MSVC, the second build has AddressSanitizer, which names the crash and lists the calls that led to it. Without it,
or when its run named no line, a program gcc builds is built again with a small crash report of Axiom's, a C file that
builds as C++ too: before `main` it asks Windows to call it when an exception nothing handled stops the program, and it
then prints which exception that was and, for each call on the stack inside the program, how far it is from where the
program was loaded. `addr2line`, beside gcc, takes each of those to its function, file and line - and when Windows will
not let `addr2line` run, as Smart App Control can refuse it or the `libzstd.dll` it loads, a note says so, as the line
it crashed on is then not known. The crash is named as
AddressSanitizer names it - `access-violation`, `int-divide-by-zero`, `stack-overflow` - so the same fixes are offered,
and described as Windows describes it: `access violation (0xC0000005) reading address 0x4 (a null pointer)`. The report
keeps 64 KB of the stack back for itself, so a program that ran out of stack is reported too. It hears an **abort** as
well: `abort()` raises SIGABRT before it ends the program - with a fast fail, 0xC0000409, in the UCRT runtime gcc 13.2
and 15.2 here build against - and the report prints the calls from there, so a program's own `abort()` that printed
nothing is found at its line. So is a **check of the C++ library's** that failed. Built without optimising, as Axiom
builds, gcc 15's library checks an index into a vector, a string or an array, `front()`, `back()` and `pop_back()` of an
empty vector, and `*` of an empty `unique_ptr` or `optional` - gcc 13's does when the program defines
`_GLIBCXX_ASSERTIONS` - and a check that fails prints the line of the library's own header it is on, then aborts. Axiom
reads that message - `'__n < this->size()' failed in std::vector::operator[]` - builds the copy with the report, and
puts the finding on the line of the program that called the library, with the calls that led there; a write to `[0]` of
an empty vector gets the same `push_back` change whether the library's check or an access violation stopped it. A fast
fail that is not an abort's leaves the report nothing to print, and a program that loads a C++ library built for another
runtime - Git for Windows' own, first on PATH in Git Bash - aborts through that runtime, which the report does not hear.
The report was seen with gcc 13.2 (MinGW-w64, Strawberry Perl's, 64-bit) and gcc 15.2 (MinGW-Builds, the build GitHub's
Windows runner has); a 32-bit build reports only the place an exception happened and no calls for an abort, and was not
tried.

A Java program is built and run with the **libraries** its project names, found as its own tools find them: a Maven
project's `pom.xml`, with its parents, its properties, the versions its dependencyManagement and imported BOMs set, and
each library's own dependencies, the nearest declaration winning as in Maven; a Gradle build file's `implementation` and
`testImplementation` lines, its `platform()` BOMs and version catalog, the highest version winning as in Gradle; the
libraries IntelliJ's `.idea` and `.iml` files, Eclipse's `.classpath` and VS Code's `java.project.referencedLibraries`
record; and jars kept in a `lib`, `libs` or `jars` folder. The JUnit that comes with Eclipse, which a `.classpath` takes
as its JUnit 4, 5 or 6 container, is taken from an Eclipse on this computer: the jars Eclipse makes that container of, at
the versions Eclipse allows, from among the bundles an Eclipse the installer put in the `eclipse` folder of the home folder
uses, or from the installer's shared pool of bundles in `.p2`. Each is looked for among what Maven and Gradle have already
downloaded to this computer - a check never downloads anything, and Axiom does not run Maven or Gradle, or restore a
Java project's libraries. A library that is
named but not here, or not named anywhere, is said once in a note, saying which it is and where Axiom looked, and the
errors javac gives because of it are not reported as mistakes in the code - nor are uses of what such a library would
have written into the program's own classes, such as the getters Lombok adds to a class marked `@Data`, which cannot be
judged until the library is there. A package a letter or two from Java's own or the program's, such as `java.utils`, is
a typing mistake, and still is one; so is a one-word package that nothing imports, such as the `Sytem` javac reports for
`Sytem.out.println`.

**Annotation processors**, such as Lombok's and MapStruct's, are run as the build runs them: those a `pom.xml` gives
maven-compiler-plugin in `annotationProcessorPaths`, or a Gradle build gives `annotationProcessor`, and only those; and when
the build names none, any that the program's libraries hold, as javac did by default until JDK 23. As javac runs a
processor only on the files it is given by name, every file of the program is then named, as a build names them - its
tests' own only when the file checked is one of them. A **JavaFX** program is run with JavaFX's modules on the module
path, as JavaFX's documentation runs one, since java before Java 27 will not start a JavaFX application from the class
path - Java 27's starts one the JavaFX way only when JavaFX is among the modules it started with; with none to give it,
and a java that will not start it, a note says so rather than a finding. A `pom.xml`'s profiles are read as Maven would switch them on for this
computer, which is how JavaFX's own `pom.xml` picks the jars for Windows. A Gradle build that applies the JavaFX plugin,
`org.openjfx.javafxplugin`, has the modules its `javafx { }` block names, with those they need as the plugin's own list
has them, each as the jar of it for this computer that Gradle downloaded - or from the `lib` folder of the JavaFX SDK the
block names with `sdk`; a block whose version or modules Axiom cannot read is named as not read. A program that stops
for want of a class, or of a database driver, while libraries its build names are not on this computer, is reported as
possibly that rather than as a mistake in the code. A class from a library the build does not name at all gets the block
to add to `pom.xml`, or the line to add to `build.gradle`.

A program written as a **module** - with a `module-info.java` at the top of its source - is built as Maven builds one: the
jars of the modules it `requires`, and of those they require in turn, go on the module path, and the rest on the class
path, so a module is neither told it cannot find what it requires nor let off using a library it does not require. Which
jar is which module is read as java reads it: from the jar's `module-info.class`, its manifest's `Automatic-Module-Name`,
or its file's name. A module's tests in `src/test/java`, and Axiom's own JUnit launcher, are compiled patched into the
module, reading the class path, as a build compiles a module's tests; so is the copy a change is checked in. The program
is then run from the class path, as before.

A Gradle build of **several projects** is read as Gradle lays it out. Its `settings.gradle` - or `settings.gradle.kts` -
names the projects it includes, each in a folder of its own: `:libs:core` in `libs\core`, unless the settings move it with
`projectDir`. A project that uses another, with `implementation project(':core')`, is built with that project's source and
resources and the libraries it declares for its own code, and so on through the projects that one uses; what a project
uses only for its own tests stays with it. Each project is read with what the build gives it besides: the version catalog
and `gradle.properties` in the build's top folder, the values set there with `ext`, the dependencies the build file above it
puts in `allprojects { }`, `subprojects { }` or `project(':app') { }`, and the build's own convention plugins it applies,
written as `.gradle` files in `buildSrc` or in a build the settings include. A project named that the settings do not
include, or whose folder is not there, is said to be so, with why, rather than its classes taken for a missing library's;
the lines of a block that picks its projects as Gradle runs, such as `configure(subprojects.findAll { ... })`, are named as
not read. The projects' code is compiled together, from source, so a program that is itself a module and requires another
project's module cannot be built this way: a note says so, rather than javac's error being reported as a mistake.

A class of **JUnit** 4 or 5 tests is run with JUnit itself, through a small launcher of Axiom's compiled beside it,
when JUnit is among the project's libraries; JUnit 5's launcher, which a Maven or Gradle project seldom names, is taken
from what Maven or Gradle has downloaded, when it is there. A test that fails is an error on the line of the test it
failed on, in JUnit's own words, and names the line of the program's code the failure was thrown from when it came from
there. When JUnit cannot run the tests, a note says what it is missing. JUnit's tests run with `java -ea`, as Maven,
Gradle and the IDEs run tests, so the `assert` statements of the code they call are checked. So are a program's own: java
checks none unless it is started with `-ea`, so a Java program whose `assert` is false would carry on past it with the
wrong value - Axiom starts a program that has assert statements with `-ea`, says so, and an `AssertionError` it
stops with says why that matters.

A Python file of **unittest** tests - one that imports unittest and has a class deriving `TestCase` - is run with unittest
itself, test by test, through a small launcher of Axiom's, whether or not the file calls `unittest.main()`. A test that
fails is an error on the line of the test it failed on, in unittest's own words; a subtest that fails is named with what it
was run with, such as `test_shares (people=4)`, and an error raised in the program's own code names the function, line and
file it was raised in. When setting up for a class's or a module's tests fails - in `setUpClass`, say - that is reported as
what it is, and the summary says those tests did not run; when cleaning up after them fails, in `tearDownClass`, the tests
ran, and that is said apart from them. The summary says how many of the tests failed.

A file of **pytest** tests - one that imports pytest, or a `test_*.py` or `*_test.py` file of top-level `test_` functions -
is run with pytest itself, through a launcher of Axiom's, from the Python the project runs with, so the project's own
`pytest.ini`, `pyproject.toml`, `tox.ini` or `setup.cfg` settings and its `conftest.py` fixtures are pytest's to read as usual. Each
test that fails is an error on its own line, in pytest's own words - `assert 25.0 == 20`, with pytest's
`where 25.0 = share_of(4)` - and each set of parameters is a test of its own, as pytest counts them: `test_shares[4-20]`. A
fixture that fails is reported as setting up that test, on the fixture's line, and the test as not run; the rest of a
fixture after its `yield` failing is reported as cleaning up after a test that ran. A test marked `xfail` that fails as
expected is not a failure, as pytest does not count it one. A file pytest cannot import is reported as the error that stops
it, as any program is; a file it skips whole, as `pytest.importorskip` does, is said to have had none of its tests run;
when a test stops pytest partway, with `pytest.exit()`, the summary says how many tests ran before it; and when pytest will
not start - an option in the project's settings from a plugin that is not installed, say - a note quotes what pytest said. pytest's cache goes in a folder of its own, removed afterwards, rather than into the project, and no
compiled files are written beside the code. pytest is not part of Python, so when it is not installed for the Python the
project runs with, a note says so, and the file is run as a program instead - Axiom never installs it.

A Python file of **doctests** - examples in its docstrings, `>>> double_eights(88)` above the answer `True` - is run with
doctest itself, docstring by docstring, as `python -m doctest` runs it: imported by its own name from its own folder, so
its `__main__` block does not run, and with the options its own `doctest.testmod(optionflags=...)` gives, such as
`ELLIPSIS`. That is so when the examples are all the file runs: at its top it only defines functions, classes and names,
with at most a `__main__` block that runs `doctest.testmod()`. A file that also does work of its own - calls `main()`,
prints, reads what is typed in - is checked as the program it is. Each docstring is one doctest, and the first of its
examples that does not give what it shows is an error on that example's own line: `double_eights(88): expected True, got
False`, or, for an example that raised, what was raised and the line of the code it was raised on. A program that runs
its doctests with `doctest.testmod()` and then does its own work carries on past an example that fails, as doctest only
prints it: each example doctest printed as failed is an error on its own line all the same, the summary says the program
ran to the end but some of its doctests' examples failed, and the traceback doctest prints for an example that raised is
not taken for the program stopping - a crash after the doctests still is.

A Python program that **checks itself with assert** - functions, then `assert average([60, 80]) == 70` lines at its top or
in its `__main__` block, with only names given values and prints beside them, and nothing read from what is typed in - is
run as running it would, except that each of those asserts is a check of its own, so the first that fails does not hide
the ones after it. One that fails is an error on its own line saying what its left side was - `average([60, 80]) is
46.666666666666664, not 70` - after the assert's own message when it has one; one whose code raised says what was raised
and the line of the code it was raised on. The summary counts them: `2 of 3 asserts failed`. An assert inside a function
is the function's own, and is left as it is. The search for the change that makes every assert hold never changes an
assert, which is the test: a `return total / (len(marks) + 1)` was fixed by taking out the `+ 1`.

A JavaScript or TypeScript file of tests for Node.js's own test runner, **node:test** - one that requires or imports
`node:test`, with `test()`, or `it()` inside `describe()` - is run with `node --test`, test by test, through a reporter of
Axiom's; node:test is part of Node.js, so nothing is installed to run it. A test that fails is an error on the line of
the test it failed on, in node:assert's own words - `Expected values to be strictly equal: '2:1' !== 'First'` - named
with the `describe` blocks it is in, and an error thrown in the code it calls names the line it was thrown on. `node --test`
ends with code 1 when a test fails, which is the failed test's finding, not one of its own. Jest's and Mocha's tests need
their own packages, which a check never downloads.

A JavaScript or TypeScript program that **checks itself with console.assert** runs as it is, with a watcher of Axiom's
loaded first (`node --require`) that says of each `console.assert` it reaches whether what it checks held, on that
`console.assert`'s own line - and then lets it do what it does. `console.assert` only prints `Assertion failed` and carries
on, without saying where, so a check that failed is easy to miss: here each is an error on its own line, with what it was
given to say, and the summary counts them - `2 of 2 checks failed`. The search for the change that makes every check hold
never changes a `console.assert`.

Python tests in a **folder of their own** - `tests\test_grades.py` importing `grades` from the folder above, or from a `src`
folder beside `tests` - run as `python -m pytest` and an IDE run them, from the project's folder: Python is told to look for
the program's own modules where they are, in the folders above the test file and the `src` folder in each, at most three
folders up and no further than the project's own folder (the first with a `.git`, `pyproject.toml`, `requirements.txt` or
the like). A module Python has itself - `random`, or an installed package - is never taken from a folder above, so a
`random.py` written for an earlier exercise there is left alone. When no settings file says where the project is, pytest is
told the project's folder is the one with the `conftest.py` above the tests (its `--rootdir`), so that file's fixtures are
there, as they are when pytest is started in the project's folder. A program that is not tests runs as `python scripts\run.py` runs it, looking for modules only in
its own folder, so one that imports from the folder above fails here as it does there. When an import fails and the
module is the program's own - a `grades.py` in an `app` folder Python was not told to look in - the finding says so, says
where it is, and says how to have Python find it: moving it, running a program as a module (`python -m scripts.run`,
started in the folder above), or, for pytest's tests, a `pythonpath` setting in `pytest.ini`. It never says to install a
package of that name, which would be somebody else's code.

A Python program's **imports that go round in a circle** are played out from the file that is run, as Python runs them,
before the program is: Python's own parser lists what each of the program's files does at its top - each import, and
each name a line there defines - and Axiom follows those in order, starting each module the first time it is
imported and the file that is run again, as a module of its own, when a module imports it by its own name. Where a
`from ... import` asks a module that is still part way through for a name it defines further down, the program stops
with ImportError, and the finding says where and why, with each import on the way: *shop.py line 1 imports prices;
prices.py line 1 imports shop, which starts shop.py again from its top as a module of its own, since shop.py is the file
being run; and shop.py line 1 asks prices for price_with_tax, which prices.py has not reached yet*. It says how to break
the circle - what both modules need, in a module of its own that imports neither. Python 3.13 says only that it cannot
import the name, and suggested renaming `prices.py` as though it had the name of a library; in a package it said the
module was partially initialized, most likely due to a circular import, and both crashes are the same finding as the one
worked out, certain once the run stops there. Nothing is said of a circle that works - a name defined before the import
that starts it, an `import` whose names are only used inside functions, or a run guarded by `if __name__ ==
"__main__":` - nor of a name no line defines, which is a mistake of another kind. A block whose running depends on
values, such as an `if`, is not followed into, and every name it could define counts as defined. A circle of plain
`import`s, whose module's names are then used at the top of another before it has them - AttributeError - is not looked
for. Played out from each of the 152 files at the top of Python 3.13's own library, whose 1,093 modules hold 12 circles
of imports, all of which work, it found nothing.

A CommonJS JavaScript program's **requires that go round in a circle** are played out the same way, as Node runs them,
over the top level of each of its own files as Axiom's own reader reads it - each `require` and what is kept of it,
each `module.exports = ...` and `exports.name = ...`. Node never starts the file that is run again, and does not stop: a
module part way through hands over its exports object as it stands, so a `const { TAX_RATE } = require("./shop")` taken
before `shop.js` exports `TAX_RATE` holds undefined for as long as the program runs, and a `const shop =
require("./shop")` holds an object that `shop.js`'s later `module.exports = { ... }` leaves behind. When the file goes
on to read the name, the finding says so, with each require on the way and the line that reads it - *TAX_RATE is
undefined in prices.js for as long as the program runs, and its line 4 reads it*. Run, the program printed NaN and Node
said only, as a warning, *Accessing non-existent property 'TAX_RATE' of module exports inside circular dependency*; that
warning confirms the finding, certain. A module that exports a class - `module.exports = Library` - after it has
required another that keeps its exports, as `const Library = require("./library")` does, leaves that other holding the
exports object from before: *Library in book.js is the exports object library.js had before its line 14 replaces it*,
and Node stopped on its `instanceof Library` with TypeError. Nothing is said when the names arrive in time -
`exports.TAX_RATE = ...` puts the name in the object kept, and that program printed 12 - nor of a `require` inside the
function that needs it, which runs once both modules have finished and printed 36, nor of a name taken and never used.
ES modules, which bind their imports differently, and a `require` or an export inside a block or a function, are not
played out. Played out from each of the 1,115 `.js` files of the npm that comes with Node 24, which hold 2 circles of
requires among 8 files, it found one gap: were pacote's `lib/file.js` the file run, its `dir.js` would keep
`FileFetcher` as the exports object from before `file.js` exports the class, and Node, run that way, said `Cannot read
properties of undefined (reading 'packument')` where `dir.js` uses it. npm starts pacote from its `index.js`, from which
the playing out found nothing, and loaded that way, the same call got past `FileFetcher.prototype`.

A program's **functions written twice** - the same lines but for the names of their own parameters and variables, and
their own names - are a suggestion on the second, naming the first: *`average_score` on line 10 is written the same as
`average_mark` on line 1: the same 7 lines, but for the names of their own parameters and variables and their own
names*. A mistake put right in one copy stays in the other. The lines are compared as they are written, with the
comments left out and the text of the strings compared as well; a name after a dot, a keyword argument, a number and a
function called stay as they are, so methods alike but for the field they read, and functions alike but for a word they
print, a number or the function they call, are not copies. Only a function of 3 statements or more and 40 characters of
code or more is compared, so getters and one-line returns are not, nor is one the reader could not read all of; and a
copy in a file of the same name in another folder is another copy of the whole file - as a benchmark keeps its correct
programs beside its broken ones - and is not counted. It is said in Python, Java, C#, JavaScript, Go and C, when one of
the copies is in the file checked. Read a file at a time, Python 3.13's own library held 29 groups of copies in its
1,093 files and the npm that comes with Node 4 in its 1,115; each one looked at was a true copy - `readable`, `writable`
and `seekable` in `_pyio.py`, the same 4 lines each, and `xmlreader.py`'s `getNameByQName` and `getQNameByName`.

A **class too big** - one of 250 methods or more - is a suggestion on the line the class starts on: *`Inventory` has
250 methods, and 250 or more make a class too big: a class that size is usually doing the work of several, and each
part of it is harder to find, change and test on its own*. 250 is the number chosen for Axiom, not worked out from
any study of programs. It is said in Python, Java, C#, JavaScript, C++ and Go - where a type's methods are its by their
receiver - for a class in the file checked. Its constructors and destructor are not counted, nor in C# a property's or
an indexer's accessors or an operator, which C# declares apart from its methods; a C++ method only declared in its
class and written after it is not counted either, and a C# partial class written across several files is counted part
by part.

When some of a file's JUnit, unittest, pytest, doctest or node:test tests fail, or a program's own asserts or console.asserts, Axiom looks for **the change that makes every test pass**,
in the code the tests call: the file their failures were raised through, or else the program's own module or class the
test file imports - beside it, in a folder above it, or in a folder pytest's `pythonpath` setting names, or, for
node:test, by a path of its own such as `../src/grades.ts`. It tries the same
small changes as the search against an expected output, each in a private copy of the program - which holds the tests'
folder, the program's, and pytest's settings and `conftest.py` files, so the tests run there as they do in the project -
and runs the whole file of tests with each; a change counts only when every test that ran before runs again
and passes, so one that passes the failing tests by breaking another, or by stopping the tests being found, does not. The
functions the failing tests call, and the passing ones do not, are tried first - the Ochiai formula, given what each test
calls - and of those, the line of the program's code each failure was raised on. Code with more than one mistake has no one change that makes
every test pass, so a fix is built a change at a time: a one-line change that makes more of the failing tests pass, and
none fail that passed, is built on, and given up for the next such change if it leads nowhere - up to three changes in one
file. With a `Stack` whose `pop` gave back its first item and whose `peek` read one past the end, adding 1 to every item
pushed made the `pop` test pass and led nowhere; Axiom gave it up and found `pop()` and `len(self.items) - 1`, together
one change, which every test passes. The fix goes on the first failed test, with how many tests pass with it and how many
failed before, and each other failed test says the same change makes it pass too; the program's own files are never
written to while changes are tried. Tests that pass a change can still be weak - two tests that only ever push two items
pass `pop(1)` as well as `pop()` - so the finding says to check the change is the one meant. When no change of up to three
lines makes every test pass, a note says how many were tried. A test that never finishes - a loop that never ends, so the
run of the tests is stopped for time - counts as one that does not pass yet: QuixBugs' `bitcount`, whose `n ^= n - 1`
never reaches 0, had no test fail and every run stopped, and the change found, `n &= n - 1`, lets every test finish and
pass. The fix then goes on the run that was stopped. A file of doctests is the code its examples call as well as its
tests, so changes are tried in its own code - never in a line of a docstring or a comment, which would change the tests
rather than the code: a `double_eights` whose `n // 100` took two digits off at a time was fixed with `n // 10`, and a
`Stack` whose `pop` and `peek` docstrings both failed was fixed a change at a time, as above. So was a JavaScript `Stack`
tested with node:test in a `describe` block, whose `pop` used `shift()` and whose `peek` read
`this.items[this.items.length]`: the change found is `pop()` and `this.items.length - 1`.

Measured on the same 31 QuixBugs programs, each beside a unittest file of at most its first five test cases that the
corrected version answers quickly, checked two at a time with 10 seconds a run: a fix every test passes was found for 29,
and each of the 29 also gives the corrected version's answer on every one of the benchmark's cases for it. 25 make the
program the same as the benchmark's corrected one; the other 4 do the same in another way. `sqrt` was not fixed, and
`lis` passes all five of its tests.

When every test in a file of JUnit, unittest, pytest or node:test tests passes, Axiom **measures how much they
check**: it makes small changes of the kinds a mistake makes to the code the tests call - for each line one can be made
to, the likeliest kind of mistake there, such as a comparison off by one or the wrong operator - each on its own in a
private copy, and runs the whole file of tests with each. A change some test fails with is one the tests catch; a change
every test still passes with is a mistake there they would not notice, and is a suggestion on its line, saying what was
changed. A note says how many changes were made and how many the tests caught; the first 5 they missed are listed. A
change that does not build, or whose run is stopped for time, or after which fewer tests are found, shows nothing either
way and is counted as neither. At most 24 changes are made, spread evenly over the lines, and no more are started once a
minute has gone. A `grades.py` tested only with a mark of 85, one of 30 and the average of 2 and 4 was measured with 6
changes, and its tests caught 3: they still passed with `score >= 70` made `score > 70`, the same with 50, and `/` made
`//`. Tests of 70, 69, 50 and 49 and of an average of 1.5 caught all 6. Some changes make no difference to what the code
does, and then no test could catch them, which the suggestion says. Doctests, and asserts in a program, are not
measured, since they are written in the code a change is made to; nor are tests that fail, where the change that makes
them pass comes first. The program's own files are never written to while the tests are measured.

A program that **stops at an assert of its own** - a Java program's `assert`, run with `-ea`; a Node.js program's
`assert.strictEqual` from `node:assert`; a C or C++ program's `assert` from `assert.h`; a Python program's `assert` in one
that also reads what is typed in, so is not run as one that only checks itself - has the assert as the test of the code it
checks. Axiom tries the same small changes
in a private copy, run as the program was - with what was typed in and its arguments - and takes the first after which it
runs to the end without stopping with an error; the code the assert calls is tried first, and an assert or a comment is
never changed. In `Marks.java`, whose `total` summed from index 1, the change found was `int i = 0`, and the same in
JavaScript and in C. With only the one assert to go by, another change could also let it hold, so the finding says to
check the change is the one meant. An assert inside a function was not, in fact, kept from being changed: the brackets
of the function it sat in were counted as still open, so it was never taken for an assert. The right change comes early,
but in one test run here, where Windows refused to start one of the changed programs, `assert(total(marks, 3) == 210)`
was changed to `!=` and accepted; each assert's own brackets are counted now. node:assert's `AssertionError`, whose
message goes on over several lines before its
stack, is read as the error it is - it was taken for a program that only ended with code 1 - and so is what `assert.h`
prints, `Assertion failed: total(marks, 3) == 210, file marks.c, line 14` from Windows' C runtime or the GNU C library's
`Assertion ... failed.`: the finding is on that line, saying what the assert checked.

A **Jupyter notebook** (`.ipynb`) is checked as Jupyter's Run All runs it: its code cells in order, as one program, from the
notebook's folder - so its own modules and data files are found - and with its kernel's Python, or its project's own, when
it has one. IPython's commands are made plain Python where that can be done without touching anything outside the run:
`%cd` changes the folder, `%env` sets a variable, `%run helpers.py` runs the script and keeps what it defines, and `%time`,
`%timeit`, `%%time` and `%%timeit` keep the code they time, running it once. Those that only show something or install a
package do nothing: `%matplotlib inline`, and `!pip install`, which install nothing. The rest - a shell command such as
`!wget`, a cell in another language such as `%%bash`, the file `%%writefile` would write - are not carried out, and a note
names each one and where it is, since the cells after it run without what it would have done. A command written without
its `%` - `pip install pandas`, `ls`, `cd data`, `time total = sum(marks)` - is read as IPython reads it, as the command,
unless the notebook gives a name of that name a value itself, as `run = 2` does.

Code that uses `await` - or `async for` or `async with` - outside a function, as a cell may, runs as Jupyter runs it:
compiled with Python's own flag for that, and run on an event loop through a small runner of Axiom's, where plain
Python would refuse the whole file. matplotlib's plots are made without opening a window, as Jupyter makes them, so the
cells after a `show()` run; plotly's `show()` shows nothing, rather than opening a browser and waiting for it; `display()`
prints what it is given when IPython is not installed. Code written for Google Colab - a notebook or a program that
imports `google.colab`, which is only on Colab's own machines - is reported as that, with what to change to run it
elsewhere, rather than as a package to install. So is a module of Python's own library that the Python used has not got:
`curses` on Windows or `winsound` off it, `tkinter` where a Linux keeps it apart, or `cgi` and `distutils`, which later Pythons
took out - with the Python that did, and what Python's documentation names in its place.

Everything found is said as the notebook is read: the cell, counted from the notebook's top with Markdown cells included,
and the line within it. That is not the number Jupyter shows beside a cell that has run - the order the cells were run
in - and a note says so. What the program printed is shown as it was printed, except that a place in the one script the
cells were run as - in a traceback, or a warning - is given as the cell, counted the same way, and the line in it. A line
an explanation names in another cell is named with its cell, and an expression that ends a cell is not reported as a
value thrown away, since Jupyter shows it under the cell. A notebook of another language, such as R, is said to be one
and is not run. The script and the copies changes are tried in are made in the temp folder; the notebook itself is never
changed.

A **web page** (`.html`, `.htm`) or a **stylesheet** (`.css`) is read as it was saved. A page is checked with the
stylesheets and pages it names that are on this computer, and a stylesheet with the pages beside it - and in the folder
above - that load it. A whole page is then also drawn in a browser, as below; nothing else a page names is fetched, and
reading it runs none of its scripts.
What a browser does with each mistake is what the HTML standard and CSS Syntax Level 3 say it does: a declaration
browsers skip, and why; an element never closed, and the tag that ends it instead; a `/` that closes nothing, as on
`<div />`.

The stylesheet - each `<style>` in a page and each `style="..."` attribute too - is checked for sixteen mistakes:

- a property CSS does not have (`colour`, `widht`), with the nearest one it has. The properties known are the W3C's
  list of every CSS property, with those other W3C specifications define for CSS - SVG's `stroke-width`, Pointer
  Events' `touch-action`, CSS Text's `word-wrap` - and custom (`--name`) and prefixed (`-webkit-`) ones left alone;
- a declaration with no colon; a length with no unit (`padding: 10`), which a page with `<!DOCTYPE html>` skips;
- a `#` colour of other than 3, 4, 6 or 8 digits from 0 to 9 and a to f; a word that is none of CSS's 148 colour
  names nor another colour word (`currentcolor`, `transparent`, the system colours), with the nearest name;
- a missing `;`, which joins two declarations into one that browsers skip; a `{` never closed, which takes in the rules
  after it; a `}` that closes nothing, which spoils the rule after it;
- a property set twice in one rule, saying which value wins - the later, unless the earlier is `!important` - and
  leaving alone a later value written in a function, or in a word or unit CSS added after 2010, which is often a
  fallback for older browsers; a value a later rule with the same selector, in the same place, replaces;
- a width or `min-width` in pixels wider than a phone 390 CSS pixels across - the width of the iPhone 12, 13 and 14 -
  with no `@media` rule changing it and, for a width, no `max-width`, which a `min-width` wins over;
- a `z-index` on an element no rule positions, in a stylesheet with no flex or grid layout whose items it could be;
  a `z-index` of 1000 or more, more than ten times every other one; an element moved 5,000 pixels or more off the screen, which a
  screen reader still reads out; a fixed height with `overflow: hidden`, which cuts off anything that needs more room,
  leaving alone the usual rule for text hidden from the eye but kept for screen readers;
- text whose colour against its background, both written in the same rule, has a contrast below WCAG 2.2's 4.5 to 1 -
  worked out with WCAG's own formula, and said to two decimal places, rounded down so that it is never said to pass
  when it does not. Text over a background image is left alone, as the image's colours are not read.

A page is checked for eighteen: an element never closed; an end tag that closes nothing - which browsers ignore, except
a `</p>`, for which they put an empty paragraph in; a block - a `<div>`, a list, a table, another paragraph - inside a
paragraph, which browsers end where the block starts, so that the `</p>` written for it makes a second, empty one (a
table stays inside it in quirks mode, as browsers keep it there); a `/` that does not close an
element; an attribute written twice, saying which one browsers keep; an id used twice; a label for an id no element
has; a link or button inside another; a list item outside a list; a heading level skipped; an image with no alt text;
a form control with no label - saying, when it has only a placeholder, that a placeholder goes as soon as something is
typed; a button or a link with no text a screen reader can say; and, for a whole page - one with an `<html>`, `<head>`
or `<body>` tag, not a part of one - no doctype, no `lang`, no `<title>` and no viewport meta tag. A page that runs a
script is said to be one whose script could change what a finding says - "unless a script gives it some".

Six more are of **ARIA and the keyboard**: a `role` that is none of the roles WAI-ARIA 1.2 defines - nor those its 1.3
draft adds that browsers know, the Digital Publishing (`doc-`) roles or the Graphics (`graphics-`) ones - or one of its
abstract roles, kept to describe others, with the nearest role; an `aria-` attribute WAI-ARIA does not define, with the
nearest (`aria-labeledby` for `aria-labelledby`); in a whole page, an ARIA attribute naming by id an element the page
does not have; `aria-hidden="true"` on, or round, a control the Tab key still reaches; a `tabindex` above 0, which puts
the element ahead of every other in the order Tab goes in; and an `onclick` on an element the keyboard can neither reach
nor press - a `<div>`, a `<span>`, an `<img>` - with no `tabindex` and no `role`. A stylesheet is checked for one more: a
`:focus` or `:focus-visible` rule taking the **focus outline** away, with nothing else in the rule - a shadow, a border,
a background, a colour - nor another rule for the same element's focus drawing one instead, said as likely, as a script
or another stylesheet could; `:focus:not(:focus-visible)`, which takes it away only for a mouse, is left alone.

The pages and stylesheets are also read together, for **a file one names that is not there** - a stylesheet, script,
image, page or font, with what goes without it - and **an address whose capitals differ from the file's name**, which
works on Windows and breaks on a Linux web server. Of the files a browser chooses between - a font's files, `image-set()`'s
images, a video's or a sound's `<source>`s - a missing one is said only when none of them is there. An address that names
no file on this computer - another site's, a `data:` one, one with `{{ }}` in it - is not looked for. **A class a
stylesheet styles that no page has** is said for a stylesheet the pages read load, unless a page runs a script, has an
`onclick`-style attribute, or is a template, any of which could give an element the class; more than three in one
stylesheet are said once, together.

For a page, **how the site is moved through** is read from the links of every page in its folder and the folders in it,
up to four down and 300 pages, leaving out hidden folders and those of packages and builds - or, when its pages link to
pages in a folder beside or above it, from the folder holding them all, up to two folders above the page - starting
from that folder's `index.html`, or the page checked when there is none: **a page no page links to**; **a page the first page does not lead
to** by any series of links; **a page 4 clicks deep or more**, by the fewest clicks any series of links takes, said with
that series and that a link from the first page would make it 1 - four is Axiom's own choice, not a measured cost, as
the "three-click rule" often quoted is a rule of thumb, not a finding of research; **a link to a part of a page** - `#name`
- **that the page has no element for**, `#top` and `#` left alone, as they go to the top; **a link that goes nowhere** -
`href="#"` or `javascript:void(0)` - in a page that runs no script to handle it; **a form sent to a page of the site that
is not there**; **one page named in different words**, or one name given to different pages, in the `<nav>`s of the
site's pages; and **a page with no link out**. Only links written in the pages are read: a page that runs a script
makes a page no link reaches likely, not certain, as a script can link to it.

A site's **custom properties** - the `--name: value` it keeps its colours and sizes in - are read across every
stylesheet, style element and style attribute read, for two mistakes. **A `var()` naming one nothing defines** - with
the defined name that is all but the same, when there is one (`--primray` for `--primary`): browsers then use the
`var()`'s fallback, or treat the property as `unset` when it has none - its parent's value, or CSS's starting value -
and no other rule's value for it is used either. It is said only where everything that could define it was read: in a
whole page, or a stylesheet one loads, when no page runs a script or has an `onclick`-style attribute. A stylesheet read
without a page that loads it is left alone, as another stylesheet, a script or the program showing it - as an editor's
extension is shown - can give it its custom properties: over VS Code's extensions' stylesheets, all 11 names that were
merely all but another's, as `--numbers` beside `--number`, are named in the extensions' own scripts, which can set
them. **A colour written out that all but matches one a custom property holds** - each of its red, green and blue within
2 of 255 of it, but not the same, as `#0067ff` beside `--primary: #0066ff` - which `var()` would have kept the same. It
is said only in a stylesheet that uses `var()` of that very custom property somewhere, or defines it: a stylesheet that
never does has colours of its own, which can fall near another's by chance - over VS Code's extensions, an editor's
highlight colour fell within 2 of a theme colour the editor's stylesheet never used. A colour some custom property holds
exactly is left alone. The report's notes also count how the stylesheets read give their colours: how many declarations
of `color`, `background-color`, the border, outline, text-decoration, column-rule, caret and accent colours, `fill`,
`stroke` and the SVG stop, flood and lighting colours set one, how many through `var()` and from how many custom
properties, and how many write out one colour with no transparency - as `#`, `rgb()` or a name - in how many different
colours. Font sizes, font families, spacing, corner radii and shadows are counted the same way, each in a note of its
own: the declarations of `font-size`; of `font-family`, whose lists of fonts are compared without their quotes and
capitals; of a margin, padding or gap, and of a border radius, whose lengths are counted one by one, 0 left out (`8px
16px` writes out two), or as one whole value when it is worked out, as `calc(1rem + 2px)` is; and of `box-shadow` or
`text-shadow`. The `font` shorthand is not counted. These are counts; Axiom gives no consistency score, as any score
would be a number it made up.

A whole page - one with `<html>`, `<head>` or `<body>` - is **drawn** too, when Microsoft Edge, Google Chrome or
Chromium is installed; Windows 10 and 11 come with Edge, and Axiom downloads none. It is drawn with no window, through
the browser's DevTools protocol, at the four sizes the Visual Analysis Engine names - desktop (1920×1080), laptop
(1366×768), tablet (768×1024) and phone (390×844), the last two drawn as a phone or tablet draws, honouring the viewport
meta tag, with their scrollbars - drawn over the page there, and fading by themselves - hidden - and loaded afresh at
each size, so its scripts and media queries see that size. Its scripts run, as a
program's do when it is run, but nothing is fetched from the internet: every http, https and WebSocket address is
blocked, and the report names each one the page asked for, as the page may look different where those are used. Each
alert, confirm or prompt dialog is closed with OK, and a page that has not finished loading and drawing in 20 seconds is
given up on. The browser is held so that it ends with Axiom, and its profile is made for the drawing and removed after.

In the drawn page, Axiom measures four things, five of each at most at a size: **a page wider than its screen**, said at
the first element that reaches past the right of the screen while the element it is in fits; **a control out of reach**
- a link, button or field left of or above the page, where no one can scroll to it - except one that comes back when it
is focused, as a skip link does; **text cut off** - an element whose overflow is hidden, and whose own text reaches more
than 4 pixels past its edge, or has a line more than half outside its top or bottom, with no ellipsis to show it; and
**controls drawn over each other**, meeting over at least 4 by 4 pixels and a quarter of the smaller one, said with
whichever the drawn page puts on top in the middle of where they meet. Transitions and animations are stopped while it
is measured, so each element is measured where it comes to rest. Each is one finding for an element, with every size it
shows at and what was measured there. It is given its start tag's line only when exactly one element of the file has its
id, or - for one with no id - exactly one of the file and one of the drawn page have its name and classes; otherwise the
finding is at the `<body>` line and says why - the file or the drawn page has several like it, or a script made it. Each
is certain, as it was measured, unless the page asked for something on the internet, which makes it likely.

Then it looks at the page as someone using it without the mouse, or without seeing it, would. **Text in too little
contrast**: each element's own text, in the colour it is drawn in, against the colour drawn behind it - its own
background, or that of the elements it sits in, see-through colours laid over the ones under them and the page's white
at the bottom - by WCAG 2.2's contrast ratio, needing 4.5 to 1, or 3 to 1 for text 24 pixels or more, or 18.66 in bold;
the ten with the least contrast at a size are said, and the note counts the rest. Text over a picture or a gradient, in
an element see-through as a whole, blended, filtered or with a shadow, or in a colour CSS writes other than as `rgb()`,
is not measured, and the note counts it. **An image that does not draw**: an `<img>` whose file is there but which the
browser could not draw - a file that is not there is the site's check, below. **A control that does not show it has
the focus**: Tab is pressed through the page at the first size, up to 40 times, and each control is compared before and
after it has the focus - its outline, border, shadow, colours and the pixels round it; one where nothing changed is
said. **A control the keyboard cannot leave**: Tab pressed and the focus still on the same control, as WCAG's *No
Keyboard Trap* asks it never is - an error. **An element with no name**: the browser's own accessibility tree - what a
screen reader is given - is read for an element with a role that needs a name, as a button, link or text box does, and
none; one the page's HTML is already found to give no name, on the same line, is said once, by the check of the HTML,
which gives the fix.

The page checked is drawn with **the pages it links to** - whole pages on this computer, nearest first, up to 8 - in
the same browser, each with every check above, until 90 seconds have gone; the coverage names any not drawn.

The **first screen at each size** is kept in Axiom's data folder, under `snapshots`, one folder a page, named from its
path - with every element drawn there, up to 1,500: its place, size and 35 of its computed styles, its colours,
borders, fonts and spacing among them - with a copy of the page and of each stylesheet it loaded, up to 50 of 1 MB each, and a
SHA-256 of each file it loaded. The next check of the page compares each size with its own, in the report's **How the
pages look since the last check**:

- **Pixel by pixel**, as pixelmatch compares two pictures, written for Axiom from the two papers it follows: each pair
  of pixels by how differently they look - their distance in the YIQ colour space, as Kotsarenko and Ramos weighted it
  for how people see colour (2010) - past a threshold of 0.1; and a pixel past it left out when it is the smoothing of
  an edge or of text, by Vyšniauskas's anti-aliasing test (2009). Two choices are Axiom's own. A change too faint to see
  is noise when it is scattered, but kept when 50 pixels or more together changed from one exact colour to one other -
  `#0066ff` written as `#0067ff`. And the page is drawn a second time when anything changed: a pixel that differs
  between the two drawings now is the page changing itself - a clock, an animation, a random picture - and is left out.
  What is left is put in areas - pixels 4 or fewer apart in one - and the 20 largest are said, with the colours that
  changed most in each, and the noise counted.
- **Element by element**: each element matched with the one written the same way - its name, id and classes - at the
  same place among those written so; one gone, new, moved, changed in size, or drawn with another style is said, a
  change of style grouped by its property - its four sides as one - and its value before and now, so a colour that
  changed in seventeen elements at four sizes is one line, its values given in hexadecimal too. Elements that moved the
  same way are one line, with what pushed them - an element new or gone above them, or one that grew or shrank - and an
  element that changed size only around what changed in it, as the page's body does, is named once as holding it. The
  same thing seen at several sizes is said once, with every size it was seen at.
- **Followed to its cause**: a change of style is followed, through the browser's DevTools, to the declaration that
  gives the element that value - the rule that wins, by `!important`, specificity and order, or its style attribute -
  then through each `var()` to the custom property it names, up to five steps, and each step's value at the last
  check is read from the copies kept then: *`theme.css` line 2, `:root` - `--primary-blue: #0067ff` - and
  `--primary-blue` there was `#0066ff` at the last check: that is the change.* Rules in `@layer`s are not followed, as
  which one wins is not worked out. An area of pixels that no element accounts for - none that went, came, moved or
  changed size is, or was, there, and the element around it kept its style - is in what an element draws itself -
  text, a picture, a canvas - and is said with the smallest element around it, and whether it lies on
  that element's border or in a picture or icon; one colour change found in three such areas or more at one size is said
  once, as a colour the page uses throughout.

Each page's difference is put in one of three kinds, by a rule, never by a score: **expected**, with low confidence
that the page's own files made it, when the page was drawn then in another browser, or version of one, or on another
version of Windows, which draw text, edges and fonts their own way; otherwise **confirmed** when a file of the page's
own - the page, or a stylesheet, script or picture it loaded - changed since, with high confidence, or very high when a
declaration whose value changed was followed from a style that changed; otherwise **possible**, with medium
confidence: none of its own files changed, so something else did - a script drawing by the date, a font installed or
taken away. Its severity is high when an element drawn then is drawn nowhere now, or an image stopped drawing; medium
when elements moved, changed size or were added; low when only colours, text, borders or spacing changed in place. A
declaration that changed the same way on several pages, or a colour that changed to the same other colour on several,
is said once across them. These are not findings - a change can be one that was meant - and take nothing off the
health. Drawn twice with nothing changed, a page gave the same pictures pixel for pixel at every size here.

What a script changes after the page has loaded, or when it is clicked, is not drawn. A stylesheet's rules are not
matched against a page's elements as they are read either - which rule wins for an element is said only for rules with
the same selector - so a contrast or a width set by two different rules for one element is seen only as far as drawing
shows it. Each finding's **Search online** looks it up on MDN Web Docs.

A **Sass stylesheet** written in SCSS (`.scss`) is read as it was saved too, and never compiled - nor opened in a
browser, which cannot use one until it is compiled. It is checked with the stylesheets it loads that are on this
computer, found as Sass finds them: beside it, as the address with `.scss`, `.sass` or `.css` after it, with and without
a `_` before the name, and then as that folder's `_index`. Seven mistakes are looked for - six of them ones at which
Sass stops and compiles nothing, each said with the message Dart Sass gives:

- a variable used where none is seen: misspelled, with the nearest name that is seen; used above the line that defines
  it; defined only inside another block, or as another mixin's parameter or a loop's variable; or written with a
  namespace no `@use` gives, or one whose module does not have it. `$x-$y` is said to be read as `$x-` and then `$y`, as
  Sass reads it;
- a mixin included where none is seen, in the same ways;
- an `@extend` of a class or placeholder that no selector in the stylesheet, or in any it loads, has - those `&` builds,
  as `&-title` does in `.card`, counted - unless it is `!optional`;
- a `@use`, `@forward` or `@import` of a stylesheet that is not there under any name Sass tries, with the nearest
  stylesheet's name - said as likely, as Sass also looks in the load paths its compiler is given, and left alone where a
  `node_modules` folder is beside the stylesheet or above it, unless the address starts with `./` or `../`;
- a load two stylesheets answer to, such as `x.scss` and `_x.scss`, which Sass cannot choose between;
- a `@use ... with (...)` setting a variable the module does not define at its top with `!default`, with where it is
  defined without it, or the nearest one it lets be set;
- and a property CSS does not have, which Sass writes into the CSS as it is and a browser skips - a nested property's
  parts with its name before them, as `font: { sizee: 2px }` makes `font-sizee`.

A variable or a mixin in a mixin or a function is looked for only when the line runs, so one none sees there is said to
stop Sass whenever that line runs. A name is said not to be there only when every stylesheet it could come from was
read: one loaded from a package, or not found, could hold anything. A stylesheet another near it brings in with
`@import` sees that one's variables and mixins as well, so its names are not checked; nor are a partial's - a file named
with a `_` first, which Sass compiles only through one that loads it - unless one near it loads it with `@use` or
`@forward`, and none with `@import`. Near is in its folder, or up to two folders above it but not above one with a
`package.json`, a `.git` or a `.sln`, and in the folders inside, four deep.

Each check was compared with Dart Sass 1.109.0 compiling each stylesheet on its own, over 361 stylesheets: 55 written
for the checks, and the Sass of Bootstrap 5.3.9, Bulma 1.0.4 and Foundation 6.9.0. Of the 25 stylesheets in which a
finding says Sass stops, Sass refused 24, each at the finding's line and with its message. The other is Bulma's
`utilities/functions.scss`, where `@return $background;` on line 155 uses a variable the function it is in never sees:
Sass compiled the stylesheet, as nothing called the function, and called so that it reached the line, Sass stopped there
with "Undefined variable.". Sass refused 123 more, at a variable or a mixin, that Axiom said nothing of: 121 are ones
another brings in with `@import`, and two are Bootstrap partials nothing in it loads, `mixins/_alert.scss` and
`mixins/_list-group.scss`. **Search online** is offered only for a property CSS does not have, on MDN Web Docs: Sass's
own site has no search to send anybody to.

A **JSX file** - JavaScript with a page's elements written in it, `.jsx`, or TypeScript with them, `.tsx`, as React's
components are written - is read as it was saved too, and never built or run: a build tool turns its JSX into
JavaScript before anything can run it, and Axiom builds none. Its JSX is read as TypeScript's compiler reads it - JSX
starts only where a value can, so `a <b` is a comparison, and in a `.tsx` file `<T,>(` is a function's type, not an
element - for five mistakes that stop it being turned into JavaScript, each said with the error number and message
TypeScript gives, the element's tag and the line it opened on:

- a closing tag that closes something else - `<h2>` closed by `</h3>`, or a fragment, `<>`, by anything but `</>`;
- an element never closed - with, for one HTML closes by itself, such as `<img>` or `<br>`, that JSX needs its `/>`;
- two elements side by side where JSX takes one, which a fragment, `<>...</>`, can hold;
- a `>` or `}` written in an element's text;
- and a tag JSX cannot finish reading: something in it that is neither an attribute nor its end, a value in neither
  quotes nor braces, a quote never closed, a `/` or `</name` with no `>` after it, or the file ending inside it. A `<`
  meant as less than often starts one - `count =<limit` written for `<=`, which is said, or `Score < 10` in an
  element's text, where JSX reads every `<` as a tag's and the sign is written `{'<'}` or `&lt;`.

Only the first problem in a piece of JSX is said: what follows one is read by the compiler as the first left it, and
TypeScript's further errors there follow from it. TypeScript lists its errors by where they are, so a `<p>` left open
inside a `<div>` inside a `<section>` gives five, the first about the `<section>`; Axiom gives one, where the compiler's
parser first went wrong - `</section>` taken for the `<p>`'s closing tag. Where Axiom's reader cannot read the JSX - a
`{` with a closing tag where its value goes, `{</div>`, whose JavaScript TypeScript's compiler finds the mistake in, and
Axiom does not read - nothing is said of it but that: the report says the JSX was not read from that line, and
JavaScript's checks read none of the file.

When the JSX has none of them, **JavaScript's logic checks read the file** - TypeScript's, a `.tsx` one - in the
JavaScript its JSX is written as: each element made a list of the code in it, `{...}`, and the components it names, at
the line and column it was, so every finding is at the line as written. A change is offered only for a line with no JSX
on it; a finding on a line with JSX is said without one. When the JSX has a mistake, the report says JavaScript's checks
read none of the file until it is mended; when a `.tsx` file's types could not be taken out, as described for TypeScript,
that neither JavaScript's checks nor React's - which read the same JavaScript - read any of it, and why. The page is
never drawn, and a mistake in the JavaScript inside `{...}` that
stops it being built - a bracket never closed - is not looked for: TypeScript's compiler reports one.

**A component written in a `.js` file** - as Create React App writes them, `src/App.js` - is read as a JSX file is,
never run: Node.js stops at its first `<`. A `.js` file is taken for one when a tag is written in it to its end - `<p>`,
`<Card />`, `<>` - so a `<` JavaScript cannot read, as in `count =<limit`, leaves it plain JavaScript, run and said as
Node.js says it. That was compared with ESLint's own parser, espree 10.4.0, which reads a file as plain JavaScript or
only with JSX: over 3,084 `.js`, `.mjs` and `.cjs` files - 270 in Create React App's repository, 88 in the two projects
below, 2,694 in the npm packages React, ESLint and their parsers come with, and Axiom's own 32 - it took the 105 espree read only with JSX for JSX
and the 2,936 it read as plain JavaScript for plain JavaScript; of the 43 espree read neither way, Flow-typed files, the
15 with tags written in them were taken for JSX. Reading all 47 MB took 0.8 seconds, and each file is read once for each
time it is saved. In Create React App's repository - 115 `.js` files with JSX and 7 `.jsx` or `.tsx` - one problem was
found, a `<span>` never closed in a test fixture written to be broken for its error-message test, where `tsc` reports
the same error; in the React documentation's 5 `.js` components, JavaScript's checks found a `==` comparing with a
string, said as a suggestion.

Each check was compared with TypeScript 7.0.2's compiler, `tsc --noEmit --allowJs --jsx preserve`, on JSX written for
them - 34 pieces for the places a tag cannot be finished or read alone, of which Axiom finds 32 as `tsc` does and says
nothing of the 2 whose mistake is in the JavaScript inside `{...}`: each problem Axiom finds is the first the compiler's parser meets in that piece of JSX, at the line and column of
an error `tsc` lists, with its number - except a fragment never closed, which the compiler puts in the space before its
`<>`, and Axiom on the `<>`. It was also run over the JSX of two projects that build: Mastodon's `app/javascript` (69
`.jsx` and 459 `.tsx` files) and the React documentation's `src` (110 `.tsx` files). All 638 were read, 2,870 pieces of
JSX, and no problem was found in any. JavaScript's checks found 13 things in them at first, 12 of them false alarms:
text in backticks - a template string - read as code, so a `"${name}"` in one was taken for a template string written in
quotes and a `catch (err) { }` in one for code, and `Array(...items)` taken for an array of empty places. Each was put
right for `.js` and `.ts` files too, and the one left is in the React documentation's error page: a `==` comparing with a
string, said as a suggestion. **Search online** is offered for a `.jsx` file's JavaScript findings, on MDN Web Docs, and
for none of JSX's own: React's site, which documents JSX, has no search to send anybody to.

**Three of React's own rules** are checked in a component's JavaScript as well, each said with what React does and what
React's own lint rules, `eslint-plugin-react-hooks`, report:

- a hook - `useState`, `useEffect`, any function named with `use` and a capital - called where it is not called on every
  draw: inside an `if`, a loop, a `?` or an `&&`, after a `return` that can come first, in a function passed to another
  inside a component, in a function that is neither a component nor a hook, or outside any - as React matches each hook
  to what it holds by the order hooks are called in;
- state set while the component is drawn - its set function called in the component's own code, outside any `if`, or
  written as an attribute's value, `onClick={setCount(count + 1)}`, which is given the fix `onClick={() => setCount(count
  + 1)}` - which React stops with "Too many re-renders";
- and an element a `map` gives back with no `key`, which React warns of.

A hook or a set function whose line the code's author has switched React's rule off for, with an `eslint-disable`
comment naming it, is left alone. Each was compared with React itself: 23 components written for the checks were given
to `eslint-plugin-react-hooks` 7.1.1's `rules-of-hooks` and `set-state-in-render`, and those that set state or draw a list
were built by TypeScript 7.0.2 and drawn by React 19.3.1's `renderToString`; each finding is at the line the rule
reported, or where React stopped or warned, and React's rules and React said nothing of the components said to have
none. Over Mastodon's and the React documentation's 638 files, the hooks check found the 10 hooks React's rule reports
there, at the same lines, and nothing else - all in Mastodon's Storybook files, in a `render` function that is neither
a component nor a hook - and the other two checks found nothing. Over the 122 components in Create React App's repository
and the documentation's 5 `.js` ones, React's rules reported nothing and nor did Axiom; 16 of them, Flow-typed or broken
on purpose, React's rules could not read. What a component shows when it is drawn is not looked at.
**What a component declares and never uses, and what draws it again for nothing**, is checked too:

- a component nothing in its file draws and the file does not export;
- a prop a component takes by name and never reads - left alone when the component passes the rest on with `...`;
- state whose value is never read, only set - each set draws the component again for nothing - and state never set;
- a context's `Provider` given an object, an array or a function made on every draw, which draws every component reading
  the context again each time, as React's documentation on `useContext` describes;
- an object, an array or a function made in the component listed as a dependency of `useEffect`, `useLayoutEffect`,
  `useMemo` or `useCallback`, which then runs on every draw, as `eslint-plugin-react-hooks`' `exhaustive-deps` rule says;
- an effect with no list of dependencies that sets state to a value that is not a constant on every run, which React warns
  of with "Maximum update depth exceeded";
- and a component over 300 lines - Axiom's own line, not React's, which sets none - said as a suggestion.

Read across the files of an app, **two React components written the same but for their own names** are said on the later
one; **files that import each other in a circle** - React's, Vue's or Angular's, by `import ... from` and `export ... from`,
not `import type` or `import()` - are said once for each circle, with every import on the way round, as
`eslint-plugin-import`'s `import/no-cycle` says them; and **two Angular components given one selector** are said on the later.

These were compared with React and its lint rules too. Over the parts read of four real projects - Excalidraw's, Mastodon's, the
React documentation's and shadcn/ui's, 2,262 JavaScript and TypeScript files - the 16 context values found are the 16
`eslint-plugin-react` 7.37.5's `jsx-no-constructed-context-values` reports, the 10 hooks are `rules-of-hooks`' 10, and ESLint's
`no-unused-vars` reports each of the 4 props never used, all at the same lines. React 19.3.1, given an effect that sets state on
every run, kept drawing it and warned as said above; given one that sets it to a constant, it drew it once. React's rules have none
for components written the same: those 6 were read by hand.

### Vue, Angular and Tailwind

A **Vue component**, a `.vue` file, is read as it was saved and never compiled or run: its template is read as a page's
elements are - by the checks of images with no `alt`, controls with no label, buttons and links with nothing to say,
ARIA, `tabindex` and clicks with no keyboard - its scripts by JavaScript's or TypeScript's checks - TypeScript once
Node.js has taken its types out, as described for TypeScript - and its styles by CSS's or Sass's, every finding at its
line in the component. Vue's own checks say:

- an element in the template never closed, or a closing tag that closes nothing, which stops Vue's compiler;
- a `v-for` with no `:key`;
- a `v-if` on the element of a `v-for` that reads the loop's variable, which Vue 3 works out before the loop starts;
- a prop changed by the component given it - `props.name = ...`, `this.name = ...` of a prop, or `v-model` on one;
- `data` written as an object, which Vue 3 does not take;
- and a component registered or imported and never drawn.

A template's attributes bound by Vue or Angular - `:alt`, `[attr.alt]`, `v-bind:aria-label` - count as written for the
page checks, a click written `@click` or `(click)` counts as one, and a component's tag may close itself, so neither a
Vue nor an Angular template is said to be missing what it binds. `<Button>` in a Vue template is the app's own component, not
HTML's `<button>`, and is left alone, as Vue's compiler takes it; and two elements of which a `v-if`, an `*ngIf` or an `@if`
draws only one may have one id.

An **Angular** component's `@Component` is read for a template or a stylesheet it names that is not there; its template -
a `.component.html`, or a page with Angular's syntax in it - for two directives with a `*` on one element, an `@for` with
no `track`, `*ngFor` written with `in` and a name the template uses that its component's class does not have, when the
class extends no other.

**Tailwind** classes are read in pages, JSX and Vue templates, in a project that uses Tailwind - a `tailwind.config`
file, a stylesheet importing it or a `package.json` naming it, or a page loading it - for two classes that set the same
thing for the same screen sizes and states, where Tailwind's stylesheet decides which wins, not the order written; a
space inside a class's `[...]`, which splits it in two; and a class put together from parts, `` `bg-${colour}-500` ``,
which Tailwind never finds written and makes no style for - not said when the project's config may make classes not
written in its files, with a `safelist` or `@source inline(...)`.

Each was compared with the framework itself. Vue 3.5.47's compiler and `eslint-plugin-vue` 10.13.0's rules found nothing in the
1,517 components of Chatwoot's and Elk's apps, and nor did Vue's checks here. Angular 22.3.3's compiler read all 540 templates
of Angular's own component library and of its RealWorld example, and Axiom says of none that a tag is not closed; the one
Angular finding there, two examples given one selector, is right. 1,817 Tailwind classes were made by Tailwind 4.3.5, and no
two of those Axiom takes to set the same thing were found to set different ones.

**Search online** is offered for none of a framework's own checks: Vue's, Angular's and Tailwind's sites search in the page
and have no address to send anybody to.

## The pages

Axiom's window has six destinations down its left side - **Dashboard**, **Analyse**, **Findings**, **Fix Studio** and
**History**, with **Settings** at its foot - and each feature has one home among them, reached one way. Along the top of
every page are a search box, what Axiom is doing now, which opens **Analyse**, and the processor and memory Axiom
itself is using. On a Mac, **Cmd** takes the place of **Ctrl** in what follows. **Ctrl+1** to **Ctrl+6** go to the
six destinations in that order. **Ctrl+K** goes to the search, which finds the destinations and their parts by name,
the programs analysed, the files of the folder last explored, and actions and findings by their words; **Ctrl+O** opens a file to
analyse, **Ctrl+R** analyses the program open again and **Ctrl+E** exports its report as a web page. On every page, and
in the search-online window, **Up** and **Down** scroll 40 pixels a press - and, held down, 20 more at each of Windows'
key repeats, about 600 pixels a second at its usual rate - **Page Up** and **Page Down** a screenful, and **Home** and
**End** go to the top and the bottom, wherever the focus is - after a click on the menu, or on nothing, as much as inside
the page - except in a text box, a list, a tree or a drop-down, which keep those keys for their caret or their choice.
Each glides there rather than jumping, unless **Animation effects** is switched off in Windows' settings, and stops
where it is at a turn of the mouse wheel, a click or any other key.

- **Dashboard** says where the programs stand: the average health over the last analysis of each program in the
  history, against the average a week ago where there was one; the open issues, how many are errors, warnings and
  suggestions, and how many fixes are ready to apply; the analysis running, followed as it goes, or else the latest
  one, with a link to its findings; and this computer - its logical processors, its memory and how much of it is free
  now, how a Java file read in parts would be read now, and how much of the processor Axiom itself is using. A number
  the history did not keep - one from an analysis made by an older version - says so.
- **Analyse** is where a program is chosen - dropped on the window, or with **Open file**, **Open folder**, **Clone
  repository** or **Paste code** - with the **Depth** under it, and where an analysis is followed as it runs: the stage
  it has reached, the speed and the time left of that stage, the findings so far, each second, and **Stop**; for a file
  read in parts, also the lines taken in and the lines analysed, each with a bar of its own. The speed is the work that
  finished - checks, functions, lines or changes - over the time it took, in the last half minute or the last few pieces
  of work, and the time left is for that stage alone. Both say **Calculating…** until enough has finished to measure, and
  **Unavailable** for a stage that counts nothing and for one that has stalled; time the computer slept is not counted,
  and nothing is carried over from another analysis. When it ends while this page is open, Axiom goes on to **Findings**;
  any other page stays where it is. **Where the time of the last analysis went** gives the time each stage took. **Test
  inputs and expected output** gives the program its arguments, what is typed into it and what it should print, for as
  many tests as are added.
- The **depth** says how far an analysis goes. **Quick** reads the code as it was saved - the logic checks and
  every analysis - and builds and runs nothing, restores no library, and says in the report that a mistake only a run
  shows was not looked for; its health leaves out what only a run finds. A program that cannot be run here - its
  compiler or its interpreter was not found, none here builds it, or it is TypeScript and its Node.js does not strip
  types - is read in Quick mode all the same, and the report says why it was not run; Standard and Deep run it, so
  they refuse it with that reason. **Standard**, Axiom's default, builds and runs the program, runs up to 6 failing
  inputs the analysis works out, runs up to 3 fixes in a copy of the program, compares 5 and follows 3. **Deep** takes
  each of those steps 4 times as often - up to 24 failing inputs, 12 fixes run in a copy, 20 compared and 12 followed -
  and runs a Python program once more, in a copy, with each function's calls counted, for how much each function runs,
  so it takes longer. The depth chosen is kept for next time; from the command line, `--depth quick|standard|deep`
  chooses it for one analysis.
- **Clone repository** takes a repository's address - one starting `https://`, as the **Code** button on GitHub shows it, a
  `git@` address, or a folder on this computer - and the folder to clone it into, your Documents unless you choose
  another. Plain `http` is refused, as what it downloads can be changed on its way, and so is every other form git takes.
  It is cloned with the `git` on this computer and your own git credentials, as `git clone` would clone it - git is never
  left waiting for a password typed at a prompt - and given 10 minutes; then its folder is analysed. **Stop** stops it,
  and git may leave a part-cloned folder behind.
- **Findings** has the findings of the program open: a list down the left - searched by their words once there are more
  than eight, filtered to errors, warnings or suggestions and by how each stands against the analysis before, and with
  **Problems** beside **Speed**, the ways the program could do less work as its data grows - and beside it the finding
  chosen in full, with **Open in Fix Studio**. **Ignore this issue** takes a finding out of the list and keeps it under
  **Ignored**, where it can be brought back; it is known again in later analyses by its rule and the code of its line,
  and still counts in the health and the reports. The drop-down at its top chooses the
  program, or **Every program**: every finding of the programs analysed since Axiom was opened, with its severity, where
  it is, how sure Axiom is of it, and where it stands against the program's analysis before - **New**, **Still there**,
  or **Fixed**. Its **Program** part has the program's
  page: its health, its size - its own files, classes and named functions as Axiom's reader of its language reads them,
  and its lines that are not blank - and its issues and actions; its language, how it runs, the package managers found
  beside it, when it was last analysed, in which mode, and how many analyses the history keeps of it; the syntax and
  logic checks, its health and what was fixed since its last analysis; each further analysis in a fold; what it printed,
  and the analysis's log; and the files Axiom can analyse in its folder - build output, dependencies and caches are left
  out - each opening beside the list, to read, with its lines numbered. A program analysed before Axiom was last opened shows
  what the history kept of it - its counts, never its findings - and is analysed again for a full report.
- **Fix Studio** has the fix for the finding chosen in **Findings**: the most likely fix, the code it changes as it is
  now and after, **Apply fix** where Axiom can make the change itself, how the fix was checked, what it assumes,
  the other fixes considered, and **Search online** for the finding's error. Axiom changes your code only when **Apply
  this fix** is pressed, and **Undo last fix** puts back what the last one changed. **Learn** or **Fix** chooses how much
  each finding explains. **Recommended actions** lists what to do to the programs analysed since Axiom was opened, the
  action that gives most of the health score back first. An action is every finding one rule made - the same mistake
  wherever it is - fixed together, with the findings shown to follow from one of them. Each gives its impact - an error
  is high, a warning medium and a suggestion low - the lines its fixes change, counted from the fixes themselves, its
  issues, its confidence - the least sure Axiom is of any of its findings - and the health points fixing it would give back
  if nothing else changed; the list can be narrowed by program, impact and confidence. Beside the list, the action chosen says why it matters, what fixing it would
  improve - and what its fixes bring, each made in a copy and read again, with the code that calls what they change -
  its evidence, the rules of Axiom's that found its findings and wrote their fixes, the documentation each finding points
  to, the files it touches and the steps to take. For a web page it also gives each part of the page's health the action
  would raise, from what it is to what it would be - *Accessibility 84 → 100 (+16)*. Among the sources, the W3C's pages
  (HTML, CSS, WCAG, WAI-ARIA), the WHATWG's HTML standard, the CSS Working Group's drafts, react.dev, sass-lang.com,
  nodejs.org and typescriptlang.org are counted as official documentation, and MDN as a reference. **Mark as done** marks
  it until Axiom closes; analysing the program again says whether it really is done. Reliability, maintenance cost and
  future risk are not given, as Axiom has nothing to measure them by, and Axiom does not estimate time; nor is a
  confidence given as a percentage, as Axiom has nothing to work one out from.
- **History** has four parts. **Programs** draws one program's health and issues over its last analyses, says what its
  last two fixed, added and left, and lists every program in the history, the most recently analysed first, with
  when it was last analysed, its depth, its health and its issues, and opens any of them in **Findings**. **Reports** lists the
  analyses in the history, the last 200, with when each was made, its health, issues and actions and its depth, and opens
  the program of any of them. **Compare** sets two analyses of one program side by side - what was fixed between
  them, what is new and what is still there - by the fingerprints the history keeps of each finding, never its code.
  **Reports** also saves the report of the program open as a web page with everything in it; as a PDF of its summary and each
  finding's cause, fix and code to change, which ends by saying what only the web page has; as JSON for another program
  to read; or, with **Copy as text**, puts it on the clipboard. **Save the history** saves the history as JSON, as Axiom
  keeps it. **Benchmarks** runs a dataset whose mistakes are known - those in the repository's `benchmarks` folder, or
  any manifest chosen - and shows its recall, its precision over reviewed findings, its fixes, its time and memory, each
  kind of mistake found and missed, the findings no known mistake explains, and the run before it to compare with. Every
  run is kept, as JSON and as a web page; Benchmarks, below, says how a run is scored.
- **Settings** has two parts. **Preferences** holds the time a run is given, whether a program with a window runs until
  it is closed, restoring libraries, the colours, what a large file's checks are given - how many run at once, the time
  each has, the memory they share and the work the deep analysis may do - the pace a file read in parts is read at,
  **Save analysis history**, the data folder and its cache, the keys used to search online, and the languages this
  computer can run. Each choice is saved as it is made; the depth is chosen in **Analyse**, and **Learn** or
  **Fix** in **Fix Studio**. **Reset** puts the choices back as they were before any was made, and leaves the
  history, the keys and the cache as they are. **Help** has the first steps, the keyboard shortcuts and answers to
  common questions, with a search.

## What each finding tells you

| | |
|---|---|
| **Severity** | **Error** - the program fails, or gives the wrong answer. **Warning** - it works, but not reliably, or not as intended. **Suggestion** - it works; this is a better way. |
| **Confidence** | **Certain** - the compiler or a run proved it, or the code cannot mean anything else. **Likely** - true for nearly every program written this way. **Possible** - worth a look; it depends on what the program is for. Beside the word, where it comes from, read off what happened: *run reproduced it* - the analysis said this line breaks and a run with its values broke it; *seen when it ran* - the program crashed, or printed the wrong thing; *compiler said so*; *failing input worked out* - an input that makes it fail was worked out from the code, which can still hang on what is typed in; *worked-out input did not break it* - a call given every value worked out went to its end without stopping, so it is possible at most; *values followed through the code*; or *pattern only* - the way the code is written. Its tooltip, and **More detail**, say it in a sentence. |
| **Line** | The file and line it is on - for a notebook, the cell and the line in it. |
| **Summary** | For a crash traced back to where it began, the line it stopped on and the line the root cause was introduced on: *Crash on line 10. Root cause introduced on line 9.* |
| **Cause** | Why it happened in this program, before anything about the language: what the check that found it said of this code, or what the compiler or the run said of this line - *The program stopped on line 10 with TypeError: ...*; for an error the program printed and carried on past - a PHP or Perl warning, an error PowerShell printed as the script went on, an exception printed by a run that ended with success - *The program printed this on line 3, and carried on: ...* |
| **How it got there** | For a program that stopped on a missing value - None in Python, F# and OCaml; null, undefined, nil or undef in Java, Kotlin, Scala, JavaScript, TypeScript, C#, Go, PHP, Dart, Lua, Ruby, Elixir, Perl and Rust; undefined, false, none or error in Erlang; NULL in C; and $null in a PowerShell script that printed an error on it - the way it went, in the order the run took it: each call that made it or passed it on, the line that gave it back, the line that set it and the line that stopped, each call set further in than the one that made it - *`main()`, line 21 - calls `load_member(3)`*, then *`find_member()`, line 8 - gives back None: `return None`*. Every step is one the run, or the copy that followed the value, recorded. For any other crash whose trace lists more than one of the program's own lines - in Python, Java, JavaScript, TypeScript, C#, Go, Rust, C, C++, PHP, Dart, Lua, Ruby, Elixir, Erlang and F# - the calls the trace listed, outermost first: *The top level, line 17 - calls `main()`*, then each line that called the next function in, down to *`average()`, line 3 - stops on `return total // len(values)`*. |
| **Why this line ran** | For a program that stopped with an error in its own code - in Python, Java, Kotlin, Scala, JavaScript, TypeScript, C#, Go, Rust, PHP, Dart, Lua, Ruby, Elixir, Perl and C - or a PowerShell script that printed one: each if, else if, else and while around the line it stopped on, or printed it on, outermost first, whether it was true or false the last time the call that stopped reached it, and what the names its condition reads held then - *`while index <= len(prices):` on line 4 was true - `index` was `3`, `prices` was `[3, 4, 5]`*. Every value is one a run recorded: Python's second run as that call reached the condition, the other languages' copy as described below. |
| **Most likely fix** | What to change. Where a run traced the value a program stopped on, and the only change worked out makes the line skip that value, this is what the trace says to decide instead. |
| **Fix confidence** | How sure Axiom is of the fix, read off how far the change was taken: **Certain** - a copy with it printed what you said it should; **Likely** - a copy with it ran without the error, or to the end; **Possible** - it builds but was not run - or only the call that broke the line was made again on a copy with it, not the whole program - it was not tried, or it only stops the failure, which leaves what should happen instead to you. |
| **How this fix was checked** | For a finding whose fix the fix engine took through its checks: the fix's status, and each stage with its mark - ✓ passed, ✗ failed, ? inconclusive, – not run - and what was done at it. See [How a fix is checked](#how-a-fix-is-checked). |
| **What this fix assumes** | What has to be true for the fix to be right that Axiom cannot check - for a guard against dividing by 0, that 0 is what the line should give then. |
| **Other fixes considered** | The other changes the fix engine worked out for the finding, each with its status and why. |
| **Why Axiom thinks this** | What it saw, a line each, marked ✓ or ✕: what the run that traced the value recorded, or what stands behind the finding; what goes against it - a call given every value it was worked out to fail with that went to its end; then how each stage of trying the fix went. Under it, the ids of the evidence it rests on, from the check's Evidence. |
| **Variable timeline** | For a Python program that stopped with an error in its own code, or a Java, Kotlin, Scala, JavaScript, TypeScript, C#, Go, PHP, Dart, Lua, Ruby, Elixir, Perl, Rust or C program that stopped on a missing value, or a PowerShell script that printed an error on $null: choose a variable, and see each value it held where the program stopped, in order, with the line that gave it - or, for a parameter, the call that did. Every value is one the program held. In Python a second run records them as it goes: each time a name was given a value, and each time a list, dictionary or set it held grew or shrank, up to the last 50 for each. In Java, Scala, JavaScript, TypeScript, C#, Go, PHP, Dart, Lua, Ruby, Elixir, Perl, Rust, C and PowerShell the copy that follows the missing value back prints them: after each line that does nothing but give a variable a value, in the method or function it stopped in - or the file's top level - from the call that began it, up to 60 such lines and the last 50 values of each. In JavaScript and TypeScript a Map is shown as its keys and values and a Set as its items, which JSON alone would write as {}. In Go a pointer inside a list or a map is followed, where Go's own `%+v` writes its address, and nil is written as nil. In PHP a value is written as `json_encode` writes it, an object with its class's name first; in Dart as its `toString` writes it - an object of the program's own class as `Instance of 'Member'` - with text in quotes; and in Lua a table as its items and then its keys, `{apples = {count = 4}}`, where Lua's own `tostring` writes an address; in Ruby as `inspect` writes it, without an object's address; in Elixir as its `inspect` writes it, `%{name: "Ada", age: 36}`; in Perl as `Data::Dumper` writes it, on one line, with a hash's keys in order; in Rust with `{:?}`, or as `None`, `Some(..)` or `(its type has no Debug)` for a type without Debug; in Scala as its own `toString` writes it, `List(40, 55)` or `Map(Ada -> a)`, with text in quotes and an array as its items, `Array(3, 4, 5)`; in C as a whole number, a number with a point, a letter or text in quotes, true or false, or an address - NULL when it is one - with a struct, or a type the file names for itself, not shown; and in PowerShell as JSON on one line, as `ConvertTo-Json -Compress` writes it, `{"Ada":"a"}`. In a saved report, each variable is a fold to open. |
| **What this kind of mistake is** | Under **Learn more**: the explanation for someone new to programming, with the idea behind it spelled out in plain words - after what happened in this program, never before it. |
| **Why it matters** | What goes wrong because of it. |
| **To see it happen** | How to make it happen yourself, said only from what Axiom ran or worked out: the call a run confirmed it with - call `take(flag=False)`; what the program's own run was given - run share.py typing `12` then `0`; the values worked out from the code that make it fail; or the language refusing the code before it starts. A finding nothing ran - a way of writing code that is usually a mistake - has none, rather than a guess, and so does one whose values a call was given in full and went to its end with. |
| **Exact code to change** | When Axiom worked the fix out, the lines it changes side by side: as they are now on the left, as the fix leaves them on the right, each line taken out beside the line put in its place, marked - and + as well as coloured, with the two lines either side to place it. A line put in with nothing to replace has an empty side beside it, and a line below the change has, on the right, the number it will have once the fix is in. The window shows it behind **Show the corrected code**, and a saved report as a table. |
| **Example of corrected code** | Your own lines as they should be, when Axiom worked the fix out and a compiler agreed with it - otherwise a small example of this kind of fix, labelled as not your code. Shown when **Show the corrected code** is pressed. |
| **What calls it** | Under **More detail**: the functions that call the one the finding is in, nearest first - *`report`, on line 9*, then *the code at the top of average.py, on line 12, through `report`* - out to four calls away, at most six of them and the rest counted. Only calls the code makes plainly are followed: a function called by its name, a method called on self or this, a class's static method, and one another of the program's files imports; a call it cannot tell the function of - two functions of one name, a function handed in as a value - is left out, and so is a function calling itself. A call inside a Python comprehension or lambda is one the function it is written in makes, but not one through the comprehension's own variable or the lambda's own parameter; a call in a parameter's default is made where the language works the default out - in Python once, as the def, the class or the lambda runs, so by the code it is written in; in JavaScript each time the function is called, so by the function itself. Read from the same code as the analyses, in Python, Java, C#, Go, JavaScript, C and C++; a finding on a line where a lambda begins is taken to be in the function around the lambda. None for a line at the top of a file, or in a function nothing calls. |
| **The idea** | The idea behind the mistake - dividing by zero, using a value that is not there, going one step too far - in plain words that hold in every language. |

When two checks find the same mistake - a compiler warning and a logic pattern, or a crash and the pattern that explains
it - the report shows it once, at the surer of the two confidences.

When a finding has a fix, its file is **read again with the fix made**, to see what else the fix removes: the same logic
checks and analyses read a copy of the file with the fix in it and a copy as it is, each on its own, and every other
finding they find in the copy as it is and no longer find with the fix is shown under the finding whose fix it is - *Its
fix removes the problem on line 5 too* - and itself says *Fixing the problem on line 4 removes this one too*. In a Java
`total` whose loop ran while `index <= marks.length`, the loop's fix, `index < marks.length`, removed the position asked
for on line 5 that does not exist, and left the division by zero on line 11, which it does not change; in C# and in Go,
the same loop's fix removed the position it asked for in the same way. A Python binary search, and a Java one, that set
`low = mid` were found to have a loop that can come round with nothing changed, on the `while` line above it, and the
search's fix, `low = mid + 1`, removed it too. Among 397 open-source programs checked without being run, whose reports
held a fix 222 times, one fix removed another finding: in QuixBugs' `PASCAL.java`, whose loop over a row stops at `c <
r`, the benchmark's own correction, `c < r+1`, removes the `if (c < r)` on line 29 that is always true. Up to 3 fixes a
check are followed this way, and nothing is run to do it. Which 3 are chosen once every finding is in: the first in the
order the report lists their findings - the most severe first, then by file, line and rule - and the fixes run in a copy
and the fixes compared are chosen the same way. A first choice made while the checks are still going starts them early,
and one the last choice does not keep is stopped and left out. Chosen as each finding came in, they were the first whose
checks, which run side by side, happened to finish: in nine checks of QuixBugs' Java folder, read without being run, the
fix of `FIND_FIRST_IN_SORTED.java` on line 19 was followed four times and the one on line 20 the other five. A finding
on a line the fix changes is never said to be removed, nor one found only through another of the program's files, and a
fix a copy showed does not work, or after which the file cannot be read as well as before, removes nothing.

The same two readings say **what the fix brings**, shown under the finding, in the saved report and as `fix brings:`
lines from the command line. A problem found with the fix made that was not found as it is - on a line the fix leaves
alone, by the same check on the same line, moved; on a line the fix writes, by a check that found nothing on the lines
it replaces - is one the fix brings. Each function whose McCabe complexity is different with the fix made is named with
both counts, matched by its name and, for two of one name, by which of them it is. A Python `add_mark(mark, marks=[])`,
whose default list is shared by every call, has the fix `marks=None` with `if marks is None:` and `marks = []` inside
it; with it made no new problem was found, and `add_mark`'s complexity went from 1 to 2, for the `if` the fix writes. The
fix of a binary search whose `low = middle` can leave it where it was changes no decision, and with it made no function's
complexity changed and no new problem was found. This is read again even
when nothing else was found in the file, and a fix after which the file reads less well is said to have been compared
for nothing. The V14 plan's gains in reliability, maintainability, scalability and architecture, its hours, its return
on investment and its fix priority have nothing Axiom could measure them by, so they are not given.

### How a fix is checked

Every fix Axiom shows is worked out by a rule, by the language's own compiler or by trying changes; none is guessed,
and there is no AI in any of it. For the first findings in the order the report lists them - 3, or 12 in Deep - the
**fix engine** gathers every fix there is for the finding - its own, one from each of the fix engine's rules that
answers it, and for a C# compile error the fixes Roslyn, the C# compiler, offers for it; for a Python, Java, Go or
JavaScript finding with no fix of its own whose function was called with inputs that broke it, and where no fix passed,
the small changes Axiom tries on the line, one at a time, until one lets those calls end - makes each an exact change,
takes each through the same checks, and ranks them:

1. **Exact change.** Each fix is written as the characters it replaces, where they start and end in the file, the text
   it expects to find there and the file's hash when it was read. A change that would overlap another, or runs into a
   line the file does not have, is refused. In Python, a change that would write a line mixing tabs and spaces in its
   indentation, or indenting with tabs where the file indents with spaces or the other way round, is refused.
2. **The checks.** Ten stages, each passed, failed, inconclusive or not run - never a percentage:
   - *Patch applies* - the change fits the file as it is now.
   - *Reads as its language* - Roslyn's parser for C#, counting syntax errors before and after; Axiom's own reader for
     Python, Java, C, C++, JavaScript and Go, which must read as much of the file with the change as without it.
   - *Builds* - the compiler on the changed file, as the fix's own check builds it.
   - *Problem no longer found* - a copy of the program with the change run again, for a failure; for a problem found by
     reading the code, the same checks reading the changed file.
   - *Program's own tests* - up to 2 test files that use the changed file, run before and after; a test that passed
     before and fails after, or tests that no longer build, fail the fix. Tests that still fail with the change leave
     this stage inconclusive: they break nothing, but they are not met. When the tests never finish as the program is,
     the stage passes only if every test passes with the change. The tests are looked for from the project's folder -
     the nearest folder at most 3 above the program's that holds a `.git`, `pyproject.toml`, `conftest.py`,
     `package.json`, `pom.xml` or another project file - so `tests/` beside `src/` is found; a program in no project is
     looked at only in its own folder. Each file of tests is run in a copy of the folder that holds both it and the
     program, and a folder of more than 1,000 files or 50 MB is not copied - the stage says so. (A program's own runs
     copy at most 300 files; its tests get more, as a project with its tests beside it - QuixBugs is 410 files - is more
     than a program's worth.) Axiom never changes a test to make it pass.
   - *Axiom's own tests* - for a recognised algorithm, the inputs Axiom gives it run again.
   - *Breaking inputs run again* - in Python, up to 3 calls that broke the function called again with the change made;
     in Java, Go and JavaScript, the call that made the finding certain - `average(new int[0])` - made again from the
     same small harness, beside a copy of the file with the change written in. Still failing the same way fails the fix;
     ending without failing passes the stage; failing another way leaves it inconclusive. A JavaScript change is tried
     only inside the definitions the harness keeps: one to a line of the file's own top-level code is not run.
   - *Contracts and asserts* - the function's stated properties proved again with the change made.
   - *Nothing new found* - no problem found with the change that was not found without it.
   - *Prints what it should* - when you said what the program should print, a copy with the change run on your input.
3. **The status.** Read off the stages, with what it rests on:
   - **Verified against the available requirements** - the problem is gone, a check of what the program should do - its
     tests, Axiom's own tests, contracts or the output you gave - passed, and nothing failed or was inconclusive. The
     breaking inputs ending without the error is not one: it shows only that the problem is gone, not that what the
     program gives instead is right.
   - **Validated against the available checks** - the problem is gone and the change builds or reads, but nothing that
     checks what the program should do could run, or not all of it passed.
   - **Inconclusive** - whether the problem is gone could not be told.
   - **Suggested** - the change only stops the failure, leaving what should happen instead to you; or what is printed
     is still wrong; or it was not taken far enough to say more.
   - **Rejected** - it does not fit the file, does not read or build, leaves the problem, breaks a test, still breaks
     on an input, breaks a contract or brings a new problem. A rejected fix is never applied with one click.
4. **The order.** By status, then how many checks of what the program should do passed, how few new problems, how often the rule's fixes
   passed before on this computer (counted only while **Save analysis history** is on, kept in `fix-rules.json` in the
   data folder, and shown only once a rule has been tried 3 times), how few lines and files it changes, and then which
   way it was worked out, the finding's own fix first.

A finding's own fix stays its fix; a fix from the fix engine is shown only for a finding that had none, and only when it
reads and builds. The others are listed under **Other fixes considered**. Where a finding's fix renames one name a line
reaches through a module or class - `helpers.avreage` to `helpers.average`, where the error said `helpers` has no
`avreage` - the same rename in each of the program's other files of its language that write `helpers.avreage` in their
code, not in a comment or a string, up to 10 files, is worked out as one further change across them all and checked as one; it is
listed with the others. When the finding's own fix can be applied with one click, and the change in every file was
checked in a copy of the whole program - verified or validated, with nothing failed or inconclusive - and changes at most
3 lines in each file, **Apply it in all N files** writes every file as one change, all of them or none, each kept first,
and **Undo last fix** puts all of them back. Each finding's evidence record lists what was examined: the
function - or for a script's own lines, the file's top-level code - the names it reads and writes, and which rules were
consulted and which gave a fix.

The fix engine's own rules are listed by `axiom --fix-rules`, with how many of Axiom's rules read each language and each
kind of mistake. Each answers one kind of finding the analyses make with no fix of their own, rewrites only what the
program's reading says is there, exactly as it is written, and says what it assumes:

- **precise-division-guard** answers a division a value that can be 0 divides by - in Python, Java, C#, C, C++ and Go -
  with a guard written in the language's own way, `(total / count if count != 0 else 0)` in Python and
  `(count != 0 ? total / count : 0)` in the others, and in Go an `if count == 0 { return 0 }` before the return, for a
  function that gives back one number. It assumes 0 is what the line should give then. It only stops the failure.
- **precise-loop-bound** answers a loop that reads one position past the end of a list on its last time round, or one
  before the start on its first, by moving the loop's own end by one: `i <= n` becomes `i < n`,
  `range(len(values) + 1)` becomes `range(len(values))`, `int i = 0` becomes `int i = 1` - in Python, Java, C#, C, C++,
  JavaScript, TypeScript and Go, only for a counter that moves by one and an end written on the loop's line. It assumes
  the loop, not the position it reads, is what is one out.
- **precise-total-added** answers a total a loop gives a new value each time round - `total = price` - with `total +=
  price`, as the finding itself says, in Python, Java, C#, C, C++, JavaScript, TypeScript, Go, Dart, Rust and Ruby.
- **precise-thread-start** answers a thread's code run here with `worker.run()` with `worker.start()`, in Java and
  Python. It says that code after the line that needs what the thread did then has to wait for it (`join`).
- **precise-wait-in-loop** answers a wait that is the whole of an `if` with no `else` - `if (!full) wait();` - by making
  the `if` a `while`, so the condition is tested again each time the wait wakes, in Java, C# and Python.
- **precise-null-guard** answers a value that can be None, null or undefined where it is used - not one that always is,
  which is another mistake - by using it only when it is there: `user?.name` in C#, JavaScript and TypeScript;
  `(user.name if user is not None else None)` in Python and `(user != null ? user.getName() : null)` in Java; and a use
  that is the whole line, `user.close()`, written `if user is not None: user.close()`. It only stops the failure, so it is
  never more than suggested.

For a C# compile error, Roslyn - the C# compiler, in its Features library - is asked for the fixes Visual Studio shows
under its light bulb, on the program's own files with the installed SDK's reference assemblies and, for a project with
ImplicitUsings on, its global usings: the misspelt `Conosle` changed to `Console`, a missing `using
System.Collections.Generic;` put at the top, an explicit `(int)` cast where a double is given to an int. Only ten of
Roslyn's fixes are asked - spelling, adding a using, writing the full name, an explicit cast, an alias for an ambiguous
type, `partial` added or put in order, `$@` for `@$`, the record keyword's place and brackets round a `?:` in an
interpolated string - and never one that makes up code of its own: a field, method or class for a name that is nowhere,
interface methods that each throw NotImplementedException, a parameter added that callers do not pass, or a method made
async and renamed. Up to 3 of Roslyn's fixes are taken for an error, each checked as every other fix is.

### Where a missing value came from

A program stops on the line that uses a missing value, which is seldom the line that is wrong. When a Python program
stops on None - `'NoneType' object is not subscriptable`, `has no attribute`, `is not iterable`, `unsupported operand`
and the rest - Axiom runs it a second time, recording as it runs what each name on that line held, which line last
changed it, which calls to the program's own functions gave back None, and how many times each line ran. From that run
alone it says which name held None, the line that gave it None - the root cause - and why: a function that reached its
end without a return, or whose `return None` ran because the `if` above the other return was never true; a name set to
None that the only line that would have changed it never reached; a dictionary's `get` for a key it does not have; a
parameter the call gave None. When the second run does not stop with the same error on the same line, nothing is said.

A None that came through more than one of the program's functions is followed back through each of them, from that same
run. A parameter the caller gave as one of its own names is followed to the one line of the caller that set that name and
ran - not when two such lines ran, where which one gave the None would be a guess - and a function whose return gave back
another of its calls' None, `return found` after `found = find_member(wanted)` or `return lookup(table, key)` itself, is
followed into that call, until the line that made the None. The root cause is then the line where the None reached the
name that stopped it: `member = load_member(3)` below. The finding shows How it got there - each step of the way, in the
order the run took it, each call set further in than the one that made it:

```
main(), line 21 - calls load_member(3)
    load_member(), line 12 - calls find_member(wanted)
        find_member(), line 8 - gives back None: return None
    load_member(), line 12 - sets found to None
    load_member(), line 13 - gives back None: return found
main(), line 21 - sets member to None
main(), line 22 - calls print_member(member), giving member None
    print_member(), line 17 - stops: it picks an item out of member with [ ]
```

What to do is then said of the function that made the None - `find_member`, on line 8. The languages below are
followed through more than one function too, and show the way the same way.

The same second run says why the line it stopped on ran. The ifs, elifs, elses and whiles around that line, in the
function it is in, are read from the indentation, as Python reads it; as the call that stopped reaches each of their
lines, the run records what that call's variables held, before the condition is worked out. The line running says the
rest: the branch it is in was true, and every condition above that branch in the same chain was false - so an else ran
because each if and elif above it was false. Each is shown with the names its condition reads, not a function it calls
or an attribute after a dot - *`if temperature < 0:` on line 2 was false - `temperature` was `21`* - and an object Python
writes only as its address is left out. What is recorded is kept for each call on its own, so in a function that calls
itself it is the call that stopped that is shown: in `depth(3, [0, 1])`, which stops on `return seen[n]` in the call
given 2, `if n > 0:` was true with `n` as `2`, though the call given 0 reached that line after it. A header written over
more than one line, and the else of a for, a while or a try, are left out with their chain, as what was decided there
is not read here; and when the run does not record the call reaching one of the conditions, none is shown.

Java, Kotlin, Scala, JavaScript, TypeScript, C#, Go, Rust, PHP, Dart, Lua, Ruby, Elixir, Perl, C and C++ say it too, whatever the error, from
a copy of the program that prints what each condition read - C's and C++'s on Windows with gcc and g++, where the copy is built with
Axiom's crash report, so the same crash is one of the same kind on the same line: through a null pointer when the
program's was, or not. Their ifs, else ifs, elses and whiles are read from the blocks: a brace on the header's line or
alone on the next, or, in Ruby and Lua, the block to its end, split where an elsif or else of its own starts - one
inside a block of the branch is that block's. Go's while is a for with a condition alone, `for index <= len(prices) {`.
Scala's are read only when their blocks are in braces, `if (temperature < 0) {` - not when written by indentation alone,
as Scala 3 allows, `if temperature < 0 then`. An if chain's names are printed just before its if, which runs each time
the chain is worked out, so what they held is what every condition of the chain read; a while's are printed at the start
of its body, which runs each time its condition was true. A print can only name what the program has there, so only the
function's parameters and the variables a line of it above gave a value are printed - in Perl, a parameter copied out of
`@_` into an array is not one - and a while whose condition changes what it reads, `while (index++ < count)`, is left
out, as its body sees its names after the change. The copy has to stop with the same error on the same line, in the call
the function began last; as what a function that calls itself printed cannot be told apart from call to call, nothing is
said of one in these languages. For `describe(21, readings)`, which passes over an if and an else if into the else,
where a while reads one item past the end, each language but C said the if and the else if were false with `temperature`
as 21, that the else ran, and that the while was true with the index as 3 - 4 in Lua, which counts from 1. Reading one
item past an array's end is undefined in C, and need not stop the program, so C was measured on two programs of its own:
`describe(nobody, 30)`, which reads through NULL inside `else if (age > 18)`, said `if (age > 65)` was false and the
else if true with `age` as 30; and `average(marks, 0)`, which divides by zero inside `if (count >= 0)`, said that if was
true with `count` as 0.
PowerShell says it for the line a script printed its error on. Its copy has `trap { break }` written after its last
line, so it stops at its first error, and the same error is one with the same id - InvokeMethodOnNull, say - on the same
line. Its if, elseif, else and while are read only when the script writes every one in small letters, as PowerShell
takes `If` for `if`, and an if is read as a statement's start only after a line that ends one: after a name, a number,
text, a closing bracket, a block's opening, `++` or `--`, or a here-string's close - not after a pipe, a comma, a
backtick or an operator such as `-and`, nor after a command's switch, `Get-ChildItem -Recurse`, which reads as one. In
PowerShell an item past an array's end is $null and no error, so its `Describe-Weather 21 @(3, 4, 5)` calls a method on
that item; it said the if and the elseif were false with `$temperature` as 21, that the else ran, and that the while was
true with `$index` as 3 and `$readings` as `[3,4,5]`. In a function, the copy prints that it was called after its
`param(...)`, which PowerShell needs before anything else: for `Show-Age`, whose `param($Member)` is on a line of its
own, it said `if ($Member.Age -gt 0)` was true with `$Member` as `{"Age":30}` - before, the print went above the
`param(...)`, the copy failed, and nothing was said.

A Java program that stops with a NullPointerException is followed the same way. Java's own message names what was null -
Axiom builds Java with `-g`, so it gives the variable's name - and a copy of the program is run with a line printed
wherever the null could have come from: after each line that sets that variable, as each of the program's methods
begins, and at each of their returns and `if`s - every one put on the line it is about, so no line moves. From what the
copy printed, the finding says the line that gave the variable null and why: a method whose `return null;` ran because
the `if` above its other return was never true, with what the method was called with; a variable set to null that the
only line that would have changed it never reached; a Map's `get`, where the file declares it a Map; a parameter the
call gave null, and which method gave the call its null; and a method's null used straight away, as in
`find(names, "c").length()`. Only a copy that stops with the same NullPointerException on the same line is read.

A JavaScript program that stops on undefined or null - reading or setting a property of it, taking a property out of it
with `const { age } = person`, or going through it with `for ... of` - is followed with a copy in the same way. Node's
message says which property and which of undefined and null, and the column of its trace says what the property was read
from: a variable, or what a call gave back, as in `find(names, "c").length`. The finding then says, from what the copy
printed, the line that gave it that value and why: a function that reached its end without a return, or whose
`return null;` ran because the `if` above its other return was never true, with what it was called with; `let best;`
that the only line that would have given it a value never reached; an array's `find`, or a Map's `get`, where the file
declares the array or the Map; and a parameter the call gave it - written with semicolons or without. A TypeScript
program is followed the same way, as Node runs it with its types taken out: `found!.name` is read as reading name from
`found`, and `const books: Book[] = [...]` declares `books` an array.

A C# program that stops with a NullReferenceException is followed with a copy too. .NET's message names nothing, so what
was null is read from the line it stopped on: the one variable it reads a member or an item from that the program sets or
is given as a parameter - when there is more than one, nothing is said. The finding then says the line that gave it null
and why: a method whose `return null;` ran because the `if` above its other return was never true, with what it was
called with; a variable set to null that the only line that would have changed it never reached; `FirstOrDefault`; and a
parameter the call gave null, and which method gave the call its null.

A Go program that stops with a nil pointer dereference is followed as a C# program is. Go's panic names nothing and gives
no column, so what was nil is the one variable the line reads a field through, or calls a method on, that the program
sets or is given as a parameter. The finding then says the line that gave it nil and why: a function whose `return nil`
ran because the `if` above its other return was never true, with what it was called with; `var best *Score` that the
only line setting it never reached; a map indexed with a key it does not have, where the file declares the map; and a
parameter the call gave nil. The copy imports what its prints need on the `package` line, under names of its own, so no
line moves and a file that imports `fmt` itself still builds. A nil map that is written to has a change of its own: make
the map with `make`.

A PHP program that stops with `Call to a member function describe() on null`, or `Attempt to assign property "balance"
on null`, is followed the same way. PHP's message names the method or the property, so what held null is the variable the
line calls it on or sets it on - or the program's own function whose result the line used straight away, as in
`lookUp($items, "milk")->priced()`. The finding then says the line that gave it null and why: a function whose
`return null;` ran because the `if` above its other return was never true, with what it was called with; `$best = null;`
that the only line setting it never reached; `array_find`, which gives back null when no item passes its test; and a
parameter the call gave null. Reading a property of null is only a warning in PHP 8 - the program prints it and carries
on - so it is not followed.

A Dart program that stops with `Null check operator used on a null value` is followed the same way. Dart's trace gives
the column of the `!` that met null, so what was null is the name just before it - `member!.age` - or the program's own
function whose result it follows, as in `lookUp(items, 'milk')!.price`. The finding then says the line that gave it null
and why: a function whose `return null;` ran because the `if` above its other return was never true, with what it was
called with; `Score? best;` that the only line setting it never reached; a Map's `[]` for a key it does not have, where
the file declares the Map; `int.tryParse` for text that is not a number; and a parameter the call gave null.

A Lua program that stops on nil - `attempt to index a nil value (local 'member')`, and the same for arithmetic, joining
to text with `..` and taking a length with `#` - is followed too. Lua's message names the variable, so it is read from
there; a field, `(field 'age')`, is part of a table and is not followed. Lua's blocks end with `end`, which the copy
keeps to: a print goes after a function's header, a return is wrapped as `do ... return x end`, and the function that
writes a value comes before the first line, so it is there before any of the program runs. The finding then says the
line that gave the variable nil and why: a function whose `return nil` ran, or that reached its end without a return,
because the `if` above its other return was never true, with what it was called with; `local best` that the only line
setting it never reached; a table indexed with a key it does not have, where the file builds the table; `tonumber`,
`string.match` and `string.find`, which give back nil when there is nothing; and a parameter the call gave nil.

A Ruby program that stops with ``undefined method `age' for nil`` is followed as a Lua program is, its blocks ending
with `end`. Ruby's message names the method, so what held nil is the variable the line calls it on - read from the line
as written, as the call may be inside text, `"#{member.age}"` - or the program's own method whose result it is called on
straight away. An `if` written after a statement - `return member if member.id == id` - decides that statement and
opens no block, and the copy keeps it outside its print: `begin ... return member end if member.id == id`. The finding
then says the line that gave the variable nil and why: a method whose `return nil` ran because the `if` above its other
return was never true, with what it was called with; `best = nil` that the only line setting it never reached; `find`,
which gives back nil when no item passes its test; a Hash indexed with a key it does not have, where the file builds the
Hash; and a parameter the call gave nil. A Ruby method also gives back its last line without saying `return`, so one
that ended that way is said only to have given back nil.

An Elixir program that stops on nil is followed too, its blocks opened by `do` or `fn` and closed by `end`. Elixir names
nil in five errors, and each says what was done with it, so what held it is the one name on the line, read as written,
that fits: `BadMapError` for `member.name` or `Map.get(member, :age)` - or a field read from the program's own call,
`Team.find_member(members, "Grace").age`; `ArithmeticError` for `age + 1` or `10 - left`, on the side the message shows
nil; `FunctionClauseError` for the argument it lists as nil, `String.upcase(grade)` or `word |> String.upcase()`;
`Protocol.UndefinedError` for what `Enum` or `for` was given; and `ArgumentError` for a name joined with `<>`. When two
names fit - `first.name <> second.name` - or a read goes on, `member.address.city`, nothing is said of where the nil came
from. For a `BadMapError` the most likely fix still uses the line's own names: *Line 3 reads from `first` and `second` -
Elixir says a map was needed and it was given nil, not which of these held it*, then to check each, or *Check what
`List.first` gave back is not nil before line 2 reads `name` from it*. A line that reads a map some other way - a module
attribute, a map update, `Map.merge` - keeps the general advice, which names nothing of the program's. An Elixir function
gives back its last line and has no `return`, so the copy prints at a `def` or `defp`'s last line when that is a value
alone, as `(print; value)`: the finding says *`find_member` gave back nil on line 3: `Enum.find(members, fn member ->
member.name == name end)`*, and, for a library call there, what Elixir's documentation says of it - `Enum.find` and
`Enum.find_value` when nothing is found, `Map.get` and `Keyword.get` for a key that is not there, `List.first` and
`List.last` for an empty list, `Enum.at` past the end, `Regex.run` when nothing matches, and a map the file builds read
with `[key]`, each seen giving nil with Elixir 1.20.4. A name bound inside an `if` or a `case` is that block's own in
Elixir, so a line binding it is read as setting it only for the lines of its own block, and of the blocks inside that,
each `else` or clause a branch of its own. A function ending on a name alone, `found`, has the line of it that bound
that name said, in that call; one whose last line is an `if`, or a block, is said only to have given back nil. Why the line ran shows the `if`s around it - Elixir has no `else if` and no `while`.

A Perl program that stops on undef - ``Can't call method "describe" on an undefined value``, or `Can't use an undefined
value as an ARRAY reference` or a HASH one - is followed too. Perl's message names the method, so what held undef is the
variable the line calls it on, `$member->describe()`, or uses as a list or a hash, `@$chosen` - or the program's own sub
whose result it is called on straight away. A sub's parameters are the names its first line copies out of `@_`, and the
copy prints them from `$_[0]`, `$_[1]` and on as the sub begins. The finding then says the line that gave the variable
undef and why: a sub whose `return undef;` ran because the `if` above its other return was never true, with what it was
called with; `my $best;` that the only line setting it never reached; and a hash looked up by a key it does not have,
where the file fills the hash. Perl's `die` gives no trace of the calls that led to it, so a parameter the call gave undef
is not followed, and a sub that ended without a `return` is said only to have given back undef.

A Rust program that panics with ``called `Option::unwrap()` on a `None` value`` is followed too. Rust's panic gives the
column of the `unwrap`, so what held None is the name just before its dot - `member.unwrap()` - or the program's own
function whose result it was called on, as in `look_up(&items, "milk").unwrap()`. The copy writes a value with `{:?}`
when its type has Debug, an `Option` of a type without it as `None` or `Some(..)`, and anything else without it as
`(its type has no Debug)`, so the copy builds whatever the program's types are; and a lifetime's quote, `&'a str`, is not
read as the start of text. The finding then says the line that gave the variable None and why: a function whose
`return None;` ran because the `if` above its other return was never true, with what it was called with;
`let mut best = None;` that the only line setting it never reached; and `find`, `position`, `get`, `first`, `last`,
`pop`, `max` and `min`, which give back None when there is nothing to give. The copy does not read the calls a panic's
backtrace names, so a parameter the call gave None is not followed.

An F# script that stops on None is followed too: `Option.get` given None, which throws `ArgumentException` - *The option
value was None* - and `.Value` read from None, which throws `NullReferenceException`, as None is null underneath. What
held it is the one name `Option.get` is given, `Option.get found` or `age |> Option.get`, or `.Value` is read from - or
the script's own function whose result `Option.get` is given straight away, `Option.get (largest [])`; a line that does
either twice is not followed. An F# name keeps the value its `let` gives it, so the `let` above the line, in the block it
is in, is where the None came from - or, for a `mutable` name, the last `<-` that ran, each one's value printed where it
is given, so a `<-` inside an `if` that never ran is not taken for it. F# reads blocks by their indentation, so each line
the copy prints is a line of its own, indented as the lines beside it, followed by a `#` line directive numbering the
next line as the script does - and the line the copy stops on is the script's. The finding then says why the `let` gave
None: a library call that found nothing - `List.tryFind`, `tryFindBack`, `tryPick`, `tryHead`, `tryLast` and `tryItem`,
the same in `Array` and `Seq`, `Map.tryFind` and `Option.ofObj`, each seen giving None with the .NET 10.0.400 SDK's
dotnet fsi; `let group = None` itself; or
the line of the script's own function that gave None back, with what it was called with. An F# function gives back its
last expression, so the copy marks every place it can: each one-line case of the `match` it ends with, each one-line
branch of its `if`, or its one last line - *`findMember` gave back None on line 4: `| None -> None`* - and a None given
back through the function's calls of itself is followed to the call that made it. When one of those runs over more than
one line, the finding says only that the call gave None. A parameter given None is followed to the call that gave it.
No change is offered: the line that stopped is most often a `let`, whose name the lines after it need, so the fix says
to handle the None - a `match` with a case for Some and one for None, or `Option.defaultValue`.

An Erlang program that stops on undefined is followed too - or on false, none or error, which Erlang/OTP's functions give
back when they find nothing. Erlang names the value - `called as undefined + 100`, `no match of right hand side value
false`, `bad map: undefined`, `called as length(undefined)` - when arithmetic, a match, a map, a built-in such as `length`
or `string:uppercase`, `++`, a `case` or a function with no clause for it is given it; but not which variable held it, and
the compiler can swap an operator's sides: `Base + Extra` stopped saying `undefined + 100`. So a copy of the program prints,
for every variable the line uses, the value it was given where it was given it, and a cause is said only when exactly one of
them held the value Erlang named - `First + Second`, both undefined, is not followed. Erlang does not read lines by their
indentation, so each print is written into the line it is about - around the value an `=` gives a variable alone, or after
the comma that ends a match into a pattern - and the functions that print are written after the program's last line, so no
line moves. An Erlang variable keeps the first value it is given, so the `=` that gave it is where the value came from - or,
when each branch of a `case` gives it one, the branch that ran. The finding then says why: a library call that found
nothing - `proplists:get_value`, `get` and `application:get_env` (undefined), `proplists:lookup` and `gb_trees:lookup`
(none), `lists:keyfind`, `lists:keysearch` and `lists:search` (false), `maps:find`, `dict:find` and `orddict:find` (error),
and `maps:get` given undefined as its default, each seen so with Erlang/OTP 29; the atom written on the line itself; or the
line of the program's own function that gave it back. Each value such a function gives back is marked - the last expression
of each clause, or of each branch of the `case` or `if` it ends with - and one given back through its calls of itself is
followed to the clause that made it. A parameter given the value is followed to the call that gave it, unless the function
calls itself: Erlang keeps no frame for a tail call, so which call gave it cannot be told. A function of the program's own
with no clause for the value stops at its first line, and the value is followed from the line that called it. A library
call on the line that stopped - `{_, Age} = lists:keyfind(Name, 1, People)` - is where the value came from already, and its
guide says to match what it gives in a `case`, with a clause for false. No change is offered.

An OCaml program that stops on None given to `Option.get` is followed too - OCaml raises
`Invalid_argument("option is None")`. What held it is the one name `Option.get` is given, `Option.get age` or
`grace |> Option.get` - or the program's own function whose result `Option.get` is given straight away,
`Option.get (find_member 3 members)`; a line that calls `Option.get` twice is not followed. An OCaml name keeps the value its `let` gives it, so that `let` is where the None came
from - when it is the only place the line could see the name given a value: a name given one twice, by two `let`s or by a
`let` and a pattern, is not followed, as which one the line sees cannot be told from the lines alone. OCaml does not read
blocks by their indentation, so each print is wrapped around the value it is about, on that value's own line, and no line
moves; OCaml has no one way to print any value, so the copy prints only whether each was None. The finding then says why
the `let` gave None: a library call that found nothing - `List.assoc_opt`, `List.find_opt`, `List.nth_opt`,
`Hashtbl.find_opt` and `int_of_string_opt`, each seen giving None with OCaml 5.5.2; `let bonus = None` itself; or the line
of the program's own function that gave None back - each one-line case of the `function` or `match` it is, or its one line
- followed through its calls of itself to the case that made it. A parameter given None is followed to the call that gave
it, unless the function calls itself. A function whose last step is `Option.get` keeps no frame in OCaml's trace, so the
line that called it is the one shown, and it is not followed. No change is offered: the fix says to handle the None - a
`match` with a case for Some and one for None, or `Option.value` with a default. Smart App Control refuses OCaml on the
computer Axiom is written on, so this was measured on GitHub's Windows runner.

A C program that reads or writes through a NULL pointer is followed too, on Windows with gcc. Windows stops it without
a word; AddressSanitizer, or Axiom's own crash report, says on which line, and that it was an access violation at an
address in the first 4,096 bytes - a null pointer. Nothing names the pointer, so what was NULL is read from the line:
the one pointer it reads through with `->`, a `*` or `[ ]` that the function sets or is given as a parameter. An array,
which is never NULL, is not one, and when the line reads through more than one pointer nothing is said. The copy is
built with gcc and Axiom's crash report, so it says where it stopped too. Axiom's functions that print are declared
before the program's first line, with a `#line 1` after them so no line moves, and written after its last. As an
address in the first page that is not NULL stops a program the same way, a cause is kept only when the copy printed
NULL for the pointer. The finding then says the line that gave it NULL and why: a function whose `return NULL;` ran
because the `if` above its other return was never true, with what it was called with - a number as a number, a
`char *` as text, any other pointer as its address, and a struct, or a type the file names for itself, left out;
`found = NULL;` that the only line setting it never reached; the C library calls the C standard says give back NULL -
`fopen`, `malloc`, `calloc`, `realloc`, `strchr`, `strrchr`, `memchr`, `strstr`, `strpbrk`, `getenv`, `bsearch`,
`strtok` and `fgets` - with when each does; and a parameter the call gave NULL, followed to the caller's line that set
what it passed. The change offered runs the line only when the pointer is not NULL. A NULL given to a library
function, as in `strlen(name)`, is not followed: the line reads nothing through it itself.

C++ is followed the same way, built with g++. Its types are read with their namespaces, templates and `*` or `&` -
`std::string *found`, `auto *ada`, `Node* head` - and `delete found;` is not taken for a declaration; a method called
through the pointer is said as a call, *it calls length on `chosen`*; the C library's calls are read as C's when written
`std::strchr`; a call on an object the file declares as one of its classes, `team.find(3)`, is followed into the
class's method whether it is written inside the class or after it as `Member *Team::find(int id)`; and a `dynamic_cast`
to a pointer is said to give back nullptr when the object is not of that type, as the C++ standard says it does. A nullptr is said as NULL, as the copy prints both, and the change offered checks the
pointer against `nullptr`. For `pick(shelf, 2, 1)`, which gave back the array's nullptr, Axiom said here *chosen is
NULL on line 20 - it was made NULL on line 19*, that `pick` gave it back on line 11, `return shelf[at];`, and that its
`return nullptr;` never ran in that call.

A PowerShell script that calls a method on $null - `You cannot call a method on a null-valued expression.` - or takes an
item out of it - `Cannot index into a null array.` - is followed too. PowerShell prints the error and carries on, so the
copy has `trap { break }` written after its last line, which stops it at its first error: the same error on the same
line. Neither message names what was $null, so it is read from the line: the one variable a method is called on,
`$found.ToUpper()`, or through one property, `$found.Name.ToUpper()`, or the one variable an item is taken out of,
`$marks[0]` - only when the line calls one method, or takes one item, and has no `$( )` in it. Through a property, a
cause is kept only when the copy printed $null for the variable itself. The finding then says the line that gave it
$null and why: a function that gave back $null, with the `return $null` that ran, and what it was called with, when it
gave it back with a return; `$best = $null` that the only line changing it never reached; a hashtable given a key it
does not have, `$ages["Grace"]`; and a `Where-Object` that no item passed. A function that gave back a variable -
`return $found`, or `$found` alone on its last line, which writes it out as what the function gives back - has the line
that last set it in that call said too, and the lines setting it that never ran: in `Find-Member`, whose loop never
found the name, `$found` was set to $null on line 2 and line 5, `$found = $candidate`, never ran. Only a variable alone
on the last line is taken for what was given back - a command there, `Write-Host`, may write nothing out - and a
function that wrote out something before it gave back a list, not $null, so nothing is said of it. A function's
parameters are read from its header - `function Find-Member($members, $wanted)` - or from its `param(...)`, on one line
or over several, and after attributes such as `[CmdletBinding()]`; one with anything after the `)` on that line is not
followed. A script is not followed when anything in it can set a variable where the copy's prints would not see it - a
scope such as `$script:`, `${...}`, `Set-Variable`, `-OutVariable`, `[ref]`, `Invoke-Expression` or a dot-sourced script
- when the variable is a foreach's own, or when it writes the variable, or one of its functions' names, in more than one
case, as PowerShell takes `$Found` for `$found`. The change offered runs the line only when the variable is not $null -
`if ($null -ne $found) { ... }` - kept only when a copy with it runs without the error.

A Scala program that stops with a NullPointerException is followed as a Java program is: Scala runs on the JVM, whose
message names what was null - `Cannot invoke "String.toUpperCase()" because "mark" is null` - or the program's own
method whose result was null. A local `var` that the body of a `for` or a `foreach` changes is kept by Scala in a box,
so the message names it `best.elem`; it is read as `best`. Only a method whose body is in braces opened on its header's
line - `def find(marks: Map[String, String], name: String): String = {` - is followed; one written by indentation alone,
as Scala 3 allows, is not read as a method, and a method with more than one list of parameters is not read either. A
Scala method gives back its body's last line without a `return`, so the copy prints at that line as it does at a return,
when it is a value alone - `found`, or `names.find(_ == wanted).orNull` - in a method whose result is not `Unit`: the
line is wrapped as `{ print; found }`, which gives back the same value. The copy writes a value as Scala's own
`toString` does - `Map(Ada -> a, Grace -> b)`, `List(40, 55)` - with text in quotes, an array as its items,
`Array(3, 4, 5)`, and null as null. The finding then says the line that gave the variable null and why: a method whose
`return null` ran, or whose last line gave back null, with what it was called with - and, when that line is a variable
alone, the line that set it to null and the line that would have changed it that never ran, as the `if` above it was
never true; `var best: String = null` that the only line setting it never reached; and a parameter the call gave null,
followed to the caller's line that set what it passed. Scala's own `Map` gives back an `Option` from `get`, never null,
so no library call is said to give it. The change offered runs the line only when the variable is not null -
`if (mark != null) { ... }` - kept only when a copy with it runs without the error; it is not offered for the last line
a method gives back, as skipping that line would change what the method gives back. Measured here with Scala 3.8.4 and
2.13.18.

When the function that gave the missing value gives back a variable - `return best;`, or in Scala a method's last line
that is the variable alone, `best` - the copy also prints what each line of the function setting that variable gave it,
so the finding goes on to say which line gave it the missing value in that call and which lines that would have changed
it never ran - in Java, Scala, JavaScript, TypeScript, C#, Go, PHP, Dart, Lua, Ruby, Perl, Rust and C.
Each of the copy's prints goes before a comment its line ends with, where it would not run. A line that is the one
statement of an if, else, for or while written without braces has its print put inside braces with it, so the print runs
only when the line does. When another line of the function gives the variable a value that the copy cannot print after -
an if and its statement on one line, an else with its statement, a Perl `if` after a statement, a parameter's default,
an assignment inside a condition, C#'s `out` or `ref`, or C's or Go's `&best` given to a call - which line gave it its
value cannot be told from what the copy printed, so it is not said; nor is it for a caller's variable passed as a
parameter when the caller sets it on such a line. `*best = ...` in C or Go writes where `best` points, and is not such a
line.

The copy prints at the returns that start a line in a function's own blocks - its ifs, elses, loops, switches, trys,
catches and finallys, and in Ruby a `do ... end` block, whose return gives back from the method. A return in a function
written inside it gives back from that function instead: the arrow function or `function` given to `forEach` in
JavaScript or TypeScript, a Java lambda's `->`, C#'s `=>` and `delegate`, Go's `func`, a PHP closure, Perl's `sub` with
no name, a Dart function given to a call, Lua's `function(a, b)`, and Ruby's `lambda`, `->` and `define_method` with a
`do ... end` block. So when a function's only return is in one, as in

```js
function findMember(members, wanted) {
  members.forEach((member) => {
    if (member.name === wanted) {
      return member;
    }
  });
}
```

the finding says `findMember` reached its end without a return of its own, and that line 4's gives back from the function
on line 2, not from `findMember`. A return after other code on its line - `if (count($members) == 0) { return null; }` -
or in a block that is none of these, such as a Rust closure, is not printed at all; while a function has one, a call
that printed no return is said only to have given back the missing value, since it may have run that return.

In Java, JavaScript, TypeScript and C#, a method called on an object - `shelf.longest()` - is followed into the method
when the file declares the object as one of its own classes, as `Shelf shelf = new Shelf();` does, and the method is in
that class; a method of a list, a Map or any class the file does not have is not. The call has to be all the line gives:
in `lettersOf("tea").get("last")` the value is get's, not lettersOf's.

In each of these languages, as in Python, the missing value is followed through more than one function, from what the
copy printed: a parameter the call gave one of the caller's own variables is followed to the last line of the caller
that set that variable before the call - the copy prints what each line setting it gave it - and a function whose return
gave back another of its calls' value, `return found;` after `found = findMember(wanted);` or `return lookup(table, key);`
itself, is followed into that call, past the calls made inside it, up to 8 calls deep. The finding then shows How it got
there, as a Python one does. Perl's die names only the line it stopped on, not the call that led there, and the copy
that follows Rust's None does not read the calls a panic's backtrace names, so a parameter in Perl or Rust is not followed
back to its caller.

A crash with no missing value to follow shows How it got there too, read from the calls its own trace lists: the
program's outermost call first, then each line that called the next function in, down to the line it stopped on -
*The top level, line 17 - calls `main()`*, *`main()`, line 13 - calls `load_average("week one")`*,
*`load_average()`, line 9 - calls `average(scores)`*, *`average()`, line 3 - stops on `return total // len(values)`*.
Only the program's own lines are shown, each one the trace named; lines of the language's own code or a library's are
passed over. A call the trace leaves out is never filled in: Lua, Elixir and Erlang drop a function that ended by calling
another, so the step before it says what its line ran and which function the trace went to next - *runs
`local result = loadAverage("week one")`, which leads to `average()`*. A function calling itself from one line is one
step that says how many of those calls the trace lists - or, where Python lists three and says the line was repeated
more times, how many there were. A path through more than one of the program's files names the file of each step, and
the 12 steps nearest the line it stopped on are shown at most. PHP names, at each line of its trace, the function called
there rather than the one the line is in, so a line's function is read from the line the trace lists next. In C and C++
the calls are the ones AddressSanitizer lists, or Axiom's crash report, when a crash that said nothing is run again in a
second build. This is shown in Python, Java, JavaScript, TypeScript, C#, Go, Rust, C, C++, PHP, Dart, Lua, Ruby, Elixir,
Erlang, F# and Fortran - in Fortran, the calls its backtrace lists, read as described above. Perl's die and PowerShell's
error name one line only, so a Perl or PowerShell crash shows none.

A crash traced this way follows from the logic check that names the same function or line, and is shown under it.
Where the line it stopped on is a statement of its own, the change that runs it only when the value is there is offered -
`if member is not None:` in Python, `if (member != null) { ... }` in Java, JavaScript, TypeScript, C# and Dart,
`if member != nil { ... }` in Go, `if ($member !== null) { ... }` in PHP, `if member ~= nil then ... end` in Lua and
`unless member.nil? ... end` in Ruby, `if (defined $member) { ... }` in Perl and `if member.is_some() { ... }` in Rust,
indented as the file indents - kept only when a copy with it runs without the error, and marked as only stopping the
failure.

## What Axiom keeps on this computer

Everything Axiom keeps on this computer - the history of checks, the failing inputs kept from them, the preferences,
its builds, its cache, a saved sign-in, each file as it was before **Apply fix** changed it with a record of what
each fix wrote, for **Undo last fix**, and how each fix rule's fixes did in earlier checks - is in
`%LOCALAPPDATA%\Axiom`, or in the folder the `AXIOM_DATA_FOLDER` environment variable names when it is set: a way to
try Axiom without the checks made going into your own history. Until version 6.3 Axiom was called FixFinder, and kept
these in `%LOCALAPPDATA%\FixFinder`; the first time Axiom starts, it copies the history, the preferences, the saved
sign-in and the files kept before a fix from there into its own folder, and leaves the old folder as it was.
`FIXFINDER_DATA_FOLDER` is still read when `AXIOM_DATA_FOLDER` is not set. With **Save analysis history** turned off in
**Settings**, an analysis is not written to the history at all: it is kept only until Axiom closes, and no failing input
is kept or run again.

**The compiles of fixes' copies are kept between checks.** Each fix is checked by compiling a copy of the file with it
made, and what the compiler said - the lines it printed and its exit code, whether the copy compiled or not - is kept in
the data folder's `fix-checks` folder, so the next check of a program that has not changed uses it rather than compiling
the same copy again. Each is kept under a SHA-256 key of everything the compile depended on: the compiler and the
arguments it was given, which hold the language version the program is built for; the copy itself; every file in the
folders the compile reads; every file beside the compiler, by name, size and when it was written, so a compiler upgraded
where it was is a different check; Axiom's own build, so one build never uses another's; and for Java, the program's
other source roots, class path and processor path as well. A kept compile is read back as the compiler printed it, and
its errors are parsed again by the same parsers, so it says what a new compile would; one that cannot be read, or is not
what its name says, is deleted and compiled again. Up to 2,000 are kept, and past that the quarter used longest ago is
deleted. They are kept for Python, Java, JavaScript, TypeScript, Ruby, PHP, Lua, Dart, PowerShell and Bash, whose check reads
nothing but the copy and its toolchain - or, for Java, nothing the key does not list. C# and F# are not kept: their
compiler is the .NET SDK `dotnet` chooses, which changes when an SDK is installed without `dotnet` itself changing; nor
are C, C++, Go, Rust, Swift, Kotlin, Scala, OCaml, Fortran and Erlang, whose builds read headers, modules or libraries from folders the
key does not list in full; Perl, whose check loads installed modules; or Elixir, which runs on an Erlang installed
elsewhere. Those are remembered only while Axiom is open, as they were before. **Settings** counts them in its
**Cache size**, and **Clear**, beside that, deletes them; `axiom <file> --cold` checks without using or keeping any, and `--benchmark`
always starts cold, as its numbers always have. `--profile` says how many kept compiles a check used and kept.

## How the two checks work

The **syntax check** asks the language's own tools for every error and warning, then runs the program to catch the error
it stops with:

| Language | Checked by |
|---|---|
| Python | `compile()` on every file, with its warnings |
| Java | `javac -Xlint:cast,divzero,empty,fallthrough,finally,overrides,rawtypes,static,unchecked,deprecation` |
| C# | `dotnet build`, with the compiler's and analysers' warnings |
| C, C++ | gcc, clang or MSVC, with `-Wall -Wextra` or `/W3` |
| JavaScript | `node --check` on every file, told whether it is a module or CommonJS (below) |
| Go | `go build`, then `go vet` |
| Scala | Scala CLI's `compile`, offline, with `-deprecation`, and `-Wunused:imports,privates,locals` from Scala 2.13 on |
| Kotlin | the Kotlin compiler, with `-Wextra` from Kotlin 2.1 on |
| Swift | `swiftc`, with Swift's default warnings |
| OCaml | `ocamlc -g`, with OCaml's default warnings |
| Rust | `rustc`, with its default warnings, its messages as JSON so its suggested changes come with them |
| Ruby | `ruby -wc` on every file, with its warnings |
| PHP | `php -l` on every file |
| Lua | `luac -p` on every file |
| Perl | `perl -wc` on every file, with its warnings |
| Dart | `dart analyze` on every file, its errors and warnings |
| Fortran | `gfortran -Wall`, building with `-fcheck=all` |
| PowerShell | PowerShell's own parser, on every file |
| Bash | `bash -n` on every file, with extended patterns on where the script turns them on |
| SQL | SQLite, which runs each statement in a database in memory |
| Elixir | Elixir's own compiler on every file, through a check that runs none of the program |
| Erlang | `erlc -Wall`, with the modules the program calls |
| F# | `dotnet fsi --typecheck-only`, with the files the script loads |
| TypeScript | Node.js itself on every file: its types taken out, and the rest compiled - and its types by `tsc`, when this computer has it |

**JavaScript is told which kind of code it is.** Node.js takes a `.js` file for an ES module by reading it - when no
`package.json` above it says `"type"`, and an `import` or `export` is written in it - but `node --check` does not:
Node.js 24.19 exits 0 for `import fs from "fs";` followed by `const total = (;`. So each file's code is given to
`node --check` on its input, with `--input-type=module` or `--input-type=commonjs` as Node.js takes the file: a `.mjs`
file is a module and a `.cjs` file CommonJS, and a `.js` file is what its `package.json` says, or else a module when it
has an `import` or `export`. The same goes for the copy a change is tried in, which has no `package.json` above it. A
change in JavaScript with JSX in it is not compiled at all: JSX is no JavaScript until a build tool turns it into some.

What a program prints is its own output, not a crash. A run is reported as failing only when the language's runtime says
it failed - a traceback, an uncaught exception, a panic, the java launcher unable to start it - or when it ends with a code
only a crash gives. A program that ends itself with a failing exit code - `System.exit(1)` after printing how to run
it, say - is reported as possibly wrong, quoting the last thing it printed, since that may be just what it should do
without an argument or a file. An exception printed on the way - `printStackTrace` in a `catch` - is a warning when the
program still finishes. A Java class with no main method has nothing to run, and a note says so - as does a Go file of a
package other than `main`, such as one of TheAlgorithms' Go searches, whose `go run` refusal was once reported as a crash. When Windows refuses to
start a program that has just been built, and says so, a note says that too rather than blaming the code. A program that
stops because a connection it made was refused - its database or server not running - is reported as that, in any
language, from what its runtime said: the address, when the error names one, and what usually listens on that port, such
as PostgreSQL on 5432 - not as a mistake in the code. Java's HTTP client gives no reason with its ConnectException, so for
it that is said to be likely rather than certain.

For an error whose message pins the answer down - a missing import, a misspelt name, a semicolon, a loop one step too
long - a **fix rule** works out the change from the code. When the language names the answer itself - Python's `Did you
mean: 'print'?`, gcc's and clang's `did you mean` - that is the change, made on the line it names and credited to Python,
or to the compiler, rather than to a rule of Axiom's. Every fix is made in a copy and checked by the compiler or interpreter, and
only offered if that passes. The copy is then run - built first, for C, C++ and Java - and the fix is said to be verified
only when the copy ran without the failure; a copy that could not be built or started is said to be that, never taken as
a pass. A whole number divided by zero gets an answer for when the divisor is zero, the change that says what an empty
case should give. In C and C++ the line is the one AddressSanitizer, or Axiom's crash report, names as
`int-divide-by-zero`, since Windows stops the program without a word, and the division is given `?:` as in C# and Java.
Go has no `?:`, so a `return` gets an `if` that returns 0 first, and an assignment an `if` that gives the name 0 -
declared first, with its type, when the line declared it; a division anywhere else on a Go line, such as inside a call,
is left as it is. The answer takes in the whole dividend, as the language works the line out: `total * 100 / count`
becomes `(count == 0 ? 0 : total * 100 / count)`, never `total * (count == 0 ? 0 : 100 / count)`, and a divisor that is
only part of what is written, such as `static_cast<int>(marks.size())`, is left as it is. A bracket left open inside a
value put into text - JavaScript's and TypeScript's `${average(marks}`, Python's `f"{marks[0}"`, Ruby's
`"#{average(marks}"`, Scala's `s"${average(marks}"`, C#'s `$"{marks[0}"`, PHP's `"{$marks[0}"` and Dart's
`"${average(marks}"` - is closed just before the `}` that ends the value, where each language's message points. Only
text that takes values counts: a `{` in Python's plain `"..."`, in JavaScript's `'...'` or in C# code is left as it is,
and so is `{{`, a brace written as itself.

The **logic check** reads the code for mistakes that compile and then give the wrong answer: `answer == "yes" or "y"`,
`total = 0` inside the loop that adds to it, `Console.Read()` used as a number, removing items while counting up through
a list. In Go, where neither `go build` nor `go vet` says anything of them, it finds a loop to `i <= len(xs)` that reads
`xs[i]`, `float64(total / count)` of two ints, a new value given to a `range` loop's copy and never used, the error of
`strconv.Atoi` thrown away with `_`, `strings.ToUpper(name)` on a line of its own, `strings.Replace` with a count of 0,
which replaces nothing, a line read with `ReadString('\n')` compared with text, though it still ends with its newline, a
`range` loop with one variable - `for mark := range marks` - which gives the position, 0, 1, 2, not the item, a
percentage that divides first, `math.Pow(side, 1/2)`, a number written with a 0 in front, `total =+ mark`, an odd number
looked for with `n%2 == 1` and a date layout written with letters, and four mistakes with Go's own library, described
below, and an `else if` that can never run, described below with the other code no run can reach. In JavaScript and
TypeScript it finds the same in `for (const mark in marks)` over an array, whose variable is used as an item: `for...in`
gives the positions, as text - `"0"`, `"1"`, `"2"` - so `total += mark` joins them, and Node prints `Total: 0012` for
marks of 70, 80 and 90; the change is `for...of`, and a loop that reads `marks[mark]` is left alone. In Python and
JavaScript it finds a decimal worked out by arithmetic and then compared exactly - `0.1 + 0.2 == 0.3` is false in both -
and a loop that gives its own variable a new value - `mark += 5` inside `for mark in marks` or `for (let mark of
marks)` - which leaves the list as it was; and in Python, Java, C# and JavaScript a search's position compared with `> 0`, which
takes a match at the very start, position 0, for no match - and in Python, JavaScript and TypeScript a search's position
used as true or false, `if (marks.indexOf(70))`, which is wrong both ways: a match at the start, 0, is false, and no
match, -1, is true. The change asks whether it is there, with `includes` or `in`. In C++ it finds an array of numbers
sent to `cout` - `std::cout << marks` - which writes the address of its first item, such as `0x1a535ffcf8`, not its
items; g++ says nothing, and the change writes each item in a loop. In C and C++ it finds a line read with `fgets`
compared with `strcmp`, though its newline is still in it, in Java a `nextLine` straight after `nextInt`, in C++ a
`getline` straight after `cin >>`, and in C and C++ an `fgets` straight after `scanf`, each of which reads the rest of
the number's line - nothing, with 21 and then Ada typed - whose changes read past that newline first; and in Java
`Math.round(price * 100) / 100` given to a double, which divides two whole numbers and prints `12.0` for 12.345; the
change divides by `100.0`. In C, C++, Java and C# it finds rounding by hand that does the same - `(int)(price * 100 +
0.5) / 100` given to a double - which printed `12.00` in C, `12` in C++ and C#, and `12.0` in Java, and none of their
compilers said anything; the change divides by `100.0` too. In Java and Scala it finds whole numbers whose sum or
product is too big for an int - `long millisPerYear = 365 * 24 * 60 * 60 * 1000` - which are worked out as ints and wrap
round, to `1471228928`, before they are stored in the long; the change works it out in longs, `365L * ...`. In Java and
Scala it finds `.`, `|` or `$` given alone to `split`, `replaceAll` or `replaceFirst`, which read a regular expression:
`"3.14".split(".")` gave no parts at all, `"a|b".split("|")` split between every character, and `"3.14".replaceAll(".",
",")` gave `,,,,`. The change escapes the character - `split("\\.")` - or uses `replace`, which takes its text as it is.
gcc warns of it in C and C++, C# refuses it, and Go and Rust printed `31536000000`. In Python, C, C++, Java, C#,
JavaScript and TypeScript it finds a loop run while its counter `!=` its end, whose steps go over the end - `count !=
10` counting from 0 by 3, which is 0, 3, 6, 9, 12 and never 10. In Python and JavaScript the loop never ended; an `int`
counter in Java, C and C# ran on until it wrapped round past the largest `int`, and landed on 10 only after
2,863,311,534 passes. The change stops once the counter reaches the end: `count < 10`. In Python it finds
`marks[random.randint(0, len(marks))]`: `randint` includes both ends, so it can draw `len(marks)`, one past the last
position, and the program stops with `IndexError` only on the runs that draw it; the change ends at `len(marks) - 1`. In
C, C++, Java, C#, JavaScript, Python, Go, Rust, Dart, Ruby, PHP and Perl it finds `^` written as a power - `side ^ 2`
for side squared - where `^` is exclusive or, which compares two whole numbers bit by bit: with side 5 it is 7, not 25,
and none of their compilers or interpreters says anything of it. The change multiplies the number by itself - or, in
Python, Ruby, PHP and Perl, raises it with `**`. In Python, Ruby, JavaScript, TypeScript, PHP, Perl, Fortran and Lua it
finds a root written as a power of one over a number - `side ** 1/2`, or Lua's `side^1/2`, for the square root of side -
where the power is worked out before the division, so it is `side ** 1` divided by 2: with 16 each printed 8 - as `8.0`
in Python and Lua, `8.00000000` in Fortran - not 4, and `27 ** 1/3` printed 9, not 3, with nothing said by `python -W
error`, `ruby -w`, `node --check`, `php -l`, `perl -w`, `gfortran -Wall` or `luac -p`. The change raises the number to
the fraction - `side ** 0.5`, or `side ** (1.0 / 3)` for a cube root, with `1.0` because Ruby and Fortran divide two
whole numbers to a whole number: `27 ** (1 / 3)` printed 1. In C, C++, Java, C#, Go, Rust, Scala, Ruby, F#, Fortran and
OCaml it finds a percentage of two whole numbers worked out by dividing first - `score / total * 100` - where the
division comes first and two whole numbers divide to a whole number, so 45 out of 60 is 0, and 0 * 100 is 0: each
printed 0 where 75 was meant, with nothing said by gcc and g++ `-Wall -Wextra`, `javac -Xlint:all`, `go vet`, rustc,
`ruby -w`, `gfortran -Wall` or ocamlc. The change multiplies first - `score * 100 / total` - which printed 75 in each.
In Java, C#, C, C++ and Go it finds a power written as one whole number over another - `Math.pow(side, 1/2)` - whose
division comes first and gives 0, so the power is 1 whatever `side` is: each printed 1 - `1.0` in Java - for the square
root of 16; the change is `1.0 / 2`, which printed 4. In Java, C, C++ and Go it finds a whole number written with a 0 in
front - `int code = 010` - which each reads in octal, base 8, and printed 8; a file mode such as `chmod(path, 0755)`,
where octal is meant, is left alone, and the change writes `10`. In Java and Scala it finds `compareTo` compared with 1
or -1 - which gives back any negative or positive number, so `"apple".compareTo("cherry")` was -2, and `== -1` false;
the change is `< 0` or `> 0`. In Java and C# it finds two arrays compared with `equals` or `==`, which ask whether they
are the very same array - two arrays of 70 and 80 printed false - and the change compares their items,
`Arrays.equals(first, second)` or `first.SequenceEqual(second)`, which printed true. In Python, Java, C, C++, C#,
JavaScript, TypeScript, Go, Ruby, PHP and PowerShell it finds `total =+ mark` where `total += mark` was meant: `=+` is
`=` and then a plus sign, so `total` is given the mark on its own, and adding 5 and 10 printed 10 in each, with nothing
said by gcc and g++ `-Wall -Wextra`, `javac -Xlint:all`, `go vet` or `ruby -w` - Perl warns of it, and Scala refuses it.
The change is `+=`, and `total =- mark`, with a space after the minus, becomes `-=`. In C, C++, Java, C#, JavaScript,
TypeScript, Go, Rust, Scala, PHP, Fortran, Erlang, Elixir, F#, PowerShell and OCaml it finds an odd number looked for
with `n % 2 == 1` - or `mod(n, 2) == 1`, `rem`, or OCaml's `n mod 2 = 1` - which keeps the sign of the number divided,
so -3 leaves -1, and each printed even for -3, with nothing said; Python, Ruby, Lua, Perl and Dart give 1, and are not
looked at. A length, an unsigned number and a loop counter counting up from 0 cannot be negative, and are left alone.
The change asks whether anything is left over, `n % 2 != 0`. In Python, Ruby, Perl, Elixir, Java, C#, F#, PowerShell, Go
and PHP it finds a date written with the wrong letters, each run for 9:30 on 5 February 2024: strftime's `%M`, which is
the minutes, where the month, `%m`, was meant - `2024-30-05`; in Java, `YYYY`, the year the week belongs to, which gave
2025 for 30 December 2024, `DD`, the day of the year - `2024-02-36` - and `mm`, the minutes; in .NET's formats, `mm`,
and `YYYY` and `DD`, which it prints as they are - `YYYY-02-DD`; Go's `"YYYY-MM-DD"`, printed as it is, as Go writes a
date the way its layout writes 2 January 2006 - `"2006-01-02"`; and PHP's `H:m`, whose `m` is the month - `09:02`. None
of them said anything, and the change writes the letters each means. In Ruby, Lua and Elixir, where only `nil` and
`false` are false, it finds a number asked as a condition - `if n % 2`, `if items.length`, Lua's `if #items then` -
which is always true, 0 too: 4 was called odd, and an empty list had items. The change compares the number with 0. In
Python, Lua, JavaScript, TypeScript, PHP and PowerShell it finds a misspelt name given a value - `totl = total + mark` -
which makes a new variable and leaves `total` as it was, so 0 was printed for 35; Ruby warns of it. It is found only
when the misspelt name is used nowhere else in the file, not even in text, and a name one letter away, which the file
also gives values to, is read on that same line; the change gives the value to that name. In Python it finds `except
ValueError or TypeError:`, which catches ValueError alone, as `ValueError or TypeError` is worked out first and gives
ValueError - a TypeError stopped the program - and the change is `except (ValueError, TypeError):`; and a file that
makes `main()` and never calls it, which printed nothing at all - the change calls it at the end, under `if __name__ ==
"__main__":`. In Python it also finds `if "a" or "e" in word:`, which is always true, as `or` is worked out last and
`"a"` counts as true by itself - "sky" was said to have a vowel - and the change gives each its own `in`. In Java it
finds `if (done = true)`, which gives the boolean the value instead of comparing, so the `if` always ran; the change
asks `if (done)`. In C# it finds a char added to a number or a char, which `Console` prints as a number - `grade + 1`
printed 66, and `'a' + 'b'` 195 - and the change is `(char)(grade + 1)`, or `"" + 'a' + 'b'`. Three more mistakes, which
the compilers refuse, become changes too: a second comparison with no left side - `age > 12 && < 20`, or `age > 12 and <
20` in Python - is given the first's, in Java, C#, Python, JavaScript and TypeScript; a comparison or a sum on a line of
its own - `count == 0;` or `total + mark;`, javac's "not a statement" and C#'s CS0201 - stores its value, `count = 0;`
or `total += mark;`; and C#'s CS1656, a `foreach` variable given a new value, turns the loop into a `for` over the
positions of the array or List, so `mark += 5` becomes `marks[index] += 5` and the items themselves change. In Python,
Ruby, PHP, Lua, Perl, PowerShell and C# it finds a printf code - `%d`, `%s`, `%.2f` - given to a print that fills
nothing in: `print("Total: %d", total)` printed `Total: %d 150` in Python; Ruby's `puts` printed `Total: %d` and 150 on
the line below; PHP's `echo` and Perl's `print` printed `Total: %d150`; Lua's `print` put a tab between the two;
PowerShell's `Write-Host` put a space; and C#'s `Console.WriteLine`, which fills in `{0}`, printed `Total: %d` and no
total at all - with nothing said by any of them. The change fills the text in the language's own way: `%` in Python,
`format` in Ruby, `sprintf` in PHP and Perl, `string.format` in Lua, and `{0}` in C# and PowerShell. Java and Dart
refuse such a call - javac finds no `println` that takes the values, and Dart has too many positional arguments - and
those become changes too: `System.out.printf("Total: %d%n", total)`, and Dart's `print("Total: $total")`. In Python it
also finds `f"{average:.2}"`, where `.2` with no letter after it means two significant figures, so 150.5 printed as
`1.5e+02`; the change asks for decimal places, `.2f`. In JavaScript and TypeScript it finds `const doubled =
marks.forEach(...)`, which gives back `undefined`, not what the function worked out; the change is `map`. In Java, C#,
JavaScript, TypeScript, Scala and PowerShell it finds text and then two numbers joined with `+` - `"Total: " + first +
second` - which `+`, working from left to right, writes as `Total: 7080` for 70 and 80, and which none of them warns of;
brackets add the numbers first. It finds a value meant to be put into text, in text that puts nothing in: Python's
`"Hello, {name}"` with no `f` before it, C#'s and F#'s with no `$`, Scala's `"Hello, $name"` with no `s`, JavaScript's
and TypeScript's `"Hello, ${name}"` in quotes rather than backticks, Ruby's `'Hello, #{name}'` in single quotes, and
PHP's and Perl's `'Hello, $name'`. Each prints the name as it is written - `Hello, {name}` - not its value, and the
change adds the `f`, the `$` or the `s`, or makes the quotes double. In JavaScript and TypeScript it finds `typeof`
compared with a word it never gives - `typeof marks === "array"`, false for an array, as `typeof` gives `"object"` for
it - and in Python `type(age) == "int"`, which compares a type with text and is false for 21; the changes ask what was
meant, with `Array.isArray(marks)` and `isinstance(age, int)`. In JavaScript and TypeScript it also finds
`Math.max(marks)` given an array, which takes numbers one by one and so turns the array into one number from its text,
`70,85,90` - `NaN`; the change spreads it into its items, `Math.max(...marks)`. In Python, Java, C#, JavaScript,
TypeScript, Go, Ruby, PHP, Scala, F#, PowerShell, C and C++ it finds a value compared with NaN - `value ==
float("nan")` - which is false even when the value is NaN, and `!=` always true, as NaN is equal to nothing, not even itself; none of
their toolchains says anything of it, and the change is the language's own test, such as `math.isnan(value)`. Dart and
Rust warn of it themselves. In Python, C# and Dart it finds a map run for what its function does, on a line of its own -
`map(print, marks)`, `marks.Select(...)` with `Console.WriteLine` in it, `marks.map((mark) => print(mark))` - which
works each item out only when its result is read; nothing reads it, so nothing is printed, and none of the three says
anything. The change is a loop, which runs straight away. In Python, Java, C#, JavaScript, TypeScript, Ruby, Dart, Go,
Lua and PowerShell it finds a second name for a list or an array - `backup = marks` - taken as a copy: the list is
changed through one name and the other read after it, though both are the same list, so `backup` printed `[70, 80, 90,
100]` after `marks.append(100)`. The change makes a copy in the language's own way - `marks.copy()`, `marks.clone()`,
`[...marks]`, `marks.ToArray()`, `marks.dup`, `append([]int{}, marks...)`, `{table.unpack(marks)}` or `$marks.Clone()`.
In Python, JavaScript, TypeScript, Ruby and Dart it finds a grid made by repeating one row - `[[0] * 3] * 3` - and then
a row of it changed: every row is that one row, so after `grid[0][0] = 1` Python printed `[[1, 0, 0], [1, 0, 0], [1, 0,
0]]`. The change makes each row its own, as `[[0] * 3 for _ in range(3)]` does. When an expected output was given, it
also runs changed copies of the program to find the one that prints it:

Each language's own library is read for the ways it is used that run, say nothing, and do something else - each was run
with the language's own tools, its warnings on. In Java: a Thread's `run()` called where `start()` was meant, which ran
the work on the main thread; `new BigDecimal(0.1)`, which holds
`0.1000000000000000055511151231257827021181583404541015625` - the change makes it from text, `new BigDecimal("0.1")`,
and a decimal a double holds exactly, such as 0.5, is left alone; `Arrays.asList` of an `int[]`, a list of one item, so
`contains(80)` was false; `Math.abs(key.hashCode()) % 10`, which was -8 for `"polygenelubricants"`, whose hashCode is
the smallest int - the change is `Math.floorMod`; and `get()` straight after `findFirst()`, `findAny()`, `max(...)` or
`min(...)`, which threw `NoSuchElementException: No value present` when no mark passed the filter - it has no change, as
what to use when there is nothing is the program's to say: `orElse(0)`, or `orElseThrow` with a reason. The crash and
the check are one finding, and the Scanner's own NoSuchElementException, out of input, keeps its guide. In C#: a lambda
made in a `for` loop, which keeps the loop's one counter - three printed 3, 3 and 3 - and is given a copy made inside
the loop; and an async method's result kept without `await` and printed, which printed the Task's type name - the change
adds `await` where it can be written. In Python: `worker.run()`, which ran on the main thread; `Decimal(0.1)`;
`groups.get(team, []).append(name)`, which left `groups` as `{}` - the change is `setdefault`; an iterator - `map`,
`filter`, a generator - read twice, whose second read got nothing, so `sum` was 7 and `len(list(...))` 0 - the change
keeps it in a list; `"test.txt".rstrip(".txt")`, which takes off characters, not text, and gave `tes` - the change is
`removesuffix`; a lambda made in a loop, which keeps the loop's variable - `[lambda x: x + step for step in range(3)]`
all added 2 - and is given the value as a default, `step=step`; and `asyncio.run(fetch())` inside an `async def`, which
stopped with `RuntimeError: asyncio.run() cannot be called from a running event loop` - the change is `await fetch()`,
which printed 42, and the crash and the check are one finding. In JavaScript and TypeScript: `new Array(3).map(...)`,
whose three holes `map` passes by - `[ <3 empty items> ]` - the change is `Array.from({ length: 3 })`; `replace("-",
"")`, which replaced the first `-` only - the change is `replaceAll`, offered as possible, as one replacement may be
what was meant; an async function's result used without `await`, which printed `Promise { 3 }`, and a `map` with an
async function, a list of Promises - the change adds `await`, or `await Promise.all(...)`, where it can be written: in
an async function, or at the top of a module, which Node 24 took a `.js` file to be unless it used `require`;
`setTimeout(greet(), 1000)`, which called `greet` at once and stopped with `ERR_INVALID_ARG_TYPE` - a function of the
file's own that gives back a function is left alone; `getYear()`, 124 for 2024; and `getDay()` beside the month or the
year, the day of the week - 1 for Monday 5 February - where `getDate()` was meant. In C: `char word[5] = "hello"`, with
no room for its `'\0'`, which printed `helloabc` - C++ refuses it; `char c = getchar()` compared with `EOF`, which
stopped at a byte 255 and counted 2 of 5 - in C++ too; and `malloc(count)` for ints, which gave 4 bytes for 4 ints - the
change is `malloc(count * sizeof *marks)`. In C++: `"Total: " + count`, which moved along the text and printed `al: ` -
the change is `std::to_string(count)`; and `reserve(3)` and then `marks[0] = 70`, a write past the vector's end, which
C++ leaves undefined - built by gcc 13.2 the program printed a size of 0, and by gcc 15.2 it was stopped - and the
change is `resize`, which printed 3 with both. In Go: `time.Sleep(2)`, two nanoseconds - the change says the unit;
`copy` into a slice made with length 0, which copied nothing; `name[0]` of a string printed, which printed 104 - the
change is `string(name[0])`; and a goroutine `main` never waits for, whose line was never printed, which has no change,
as the ways to wait for one are too many to write one for.

In Ruby it finds `Hash.new([])`, whose one array every missing key shares - `groups[:red] << "Ada"` left the hash `{}` -
and the change gives each key its own, `Hash.new { |hash, key| hash[key] = [] }`. In PHP: a `foreach` by reference whose
variable is used again after it, which wrote over the last item - 10, 20, 30 became 10, 20, 20 - and the change is
`unset($mark);` after the loop; and `rtrim("test.txt", ".txt")`, which takes off characters and gave `tes` - the change
is a `preg_replace` that matches the text at the end. In Perl: `my $name = @_`, the count of the arguments - "Hello,
1" - whose change is `my ($name) = @_`; and `@first == @second`, which compares counts - two arrays of different numbers
were "same" - and is changed to `"@first" eq "@second"`. In Lua, `marks[#marks / 2]`, which is `marks[1.5]` - nil - for
three items; the change divides with `//`. In PowerShell: `"hello world" -contains "world"`, False, as `-contains` looks
for an item of a list - the change is `-like "*world*"`; `$items -eq $null` with an array on the left, which gives back
the items that are `$null` - `@(1, 2, $null, $null) -eq $null` was true, and `@(0, $null) -ne $null` false - and the
change puts `$null` on the left; and two answers from `Read-Host` added, which joined as text - "34" - and the change
reads the first as `[int]`. In Fortran: a value given where a name is declared in a subroutine, which saves it - a
counter set to 0 that way printed 1 and then 2 - and the change gives it the value after the declarations; and a
`character(len=10)` name printed before more text - "Hello Ada       !" - or measured with `len` - 10 for Ada - whose
changes are `trim` and, offered as possible, `len_trim`. In Elixir: `IO.puts` of a list of whole numbers, which wrote
the characters - `[72, 105]` was "Hi" - and the change is `IO.inspect(list, charlists: :as_lists)`, as `IO.inspect`
alone showed it as `~c"Hi"`; `String.split(text, "")`, with an empty piece at each end - the change is
`String.graphemes`; and a map made with text keys read with an atom, which gave nil. In Erlang, `lists:nth` from
position 0, which stopped the program with `function_clause` - the change counts from 1. In Rust, what `sort`,
`reverse`, `dedup` or `push` gives back, kept - `()` - and the change calls it and then copies the Vec. In F#,
`Array.create 3 row`, every row one row - the change is `Array.init` - and `int` of a char, its code - "123" added up to
150 - whose change takes away the code of '0'; and in Scala the same two: `Array.fill(2)(row)`, changed to
`row.clone()`, and `toInt` of a Char, changed to `asDigit`. In OCaml, `Array.make 3 row`, every row one row - the change
is `Array.init` - and `Hashtbl.add` where a binding was to change, both described above with OCaml. In Dart: a String
method's result thrown away - `name.trim();` left the name as it was, with `dart analyze` finding nothing - whose change
keeps the copy; and an async function's Future used as its value, which printed `Instance of 'Future<int>'` - the change
adds `await` inside a function marked async.

Code no run of the program can reach cannot be tested by running it, however many inputs are tried, so it is looked for
in the code. A branch of an if - else if chain that an earlier branch takes every value from - `if score >= 50` before
`else if score >= 70` - is found in Python, Java, C, C++, C#, JavaScript, TypeScript, Dart, PHP, Go, Rust, Scala, Ruby,
Lua, Perl, PowerShell, Fortran, F#, OCaml, Elixir's `cond` and Erlang's `if`: run with a score of 75, each printed C,
not B, with nothing said by any compiler or warning flag. A condition read is one comparison of a name with a number,
two joined by `and`, or Python's `50 <= score < 70`, and the values each lets through are worked out; when every branch
compares the same name the same way, the change puts the branches in order, the strictest first, and each language's
changed program printed B. A ladder whose rungs each take in their own number - `mark >= 70`, `mark >= 60`, `mark >= 50` -
but for one that leaves its number to the rung after, `mark > 40`, or the other way round, is a warning that it may be a
mistake, in the same languages, with the change that writes that rung like the others: run with a mark of 40, the
programs in Python, Java, C, C++, C#, JavaScript, TypeScript, Dart, PHP, Go, Rust, Ruby, Lua, Perl, PowerShell,
Fortran, F#, Elixir and Erlang each printed F, where 50 is given C, and with the change, `mark >= 40`, D; Scala's and
OCaml's are found by the tests, and were not run here. It is said only of three rungs or more comparing one name the
same way round, in order, one alone different, and only when that rung's number is on the others' step - 40 among 70,
60 and 50 - as `mark > 39` among them is `mark >= 40` for whole marks, written another way. Python 3.13's own library,
the npm that comes with Node and the open-source corpus held none. A count down written the way that counts up runs no times at all - `range(10, 0)` in Python,
`(10..1).each` in Ruby, `10..0` in Rust, `10 to 1` in Scala, `for i = 10, 1` in Lua, `10 .. 1` and `for i = 10 to 1` in
F#, `(10..1)` in Perl, `do i = 10, 1` in Fortran, and `for i = 10 to 1` in OCaml - and each counted 0; the change counts
down, `range(10, 0, -1)`, `10.downto(1)`, `(1..=10).rev()`, `by -1`, `, -1`, `downto` or `reverse(1..10)`. `gfortran
-Wall` warns of Fortran's, that it will be executed zero times, and its warning and the check are one finding, which
gives the change. A handler an earlier one takes every error from - `except Exception:` before `except ValueError:`,
`rescue StandardError` before `rescue ArgumentError`, `catch (Exception $e)` before `catch (InvalidArgumentException
$e)` - is found in Python, Ruby, PHP, Dart and C++ by each language's own family of errors and the classes the file
declares, and the change moves it first; each printed the specific message only once it was moved. Dart's analyzer and
g++ warn of it - in each, the warning and the check are one finding - and PowerShell, Java and C# refuse it;
PowerShell's refusal has a fix of its own, which moves the catch first, after which the script printed `not a number`. A
line straight after `return`, `break`, `throw` or `exit` in the same block is found in C, C++, JavaScript, TypeScript,
PHP, Perl, PowerShell, Fortran and Ruby - none of them printed it, and none warned but `ruby -w`, whose warning and the
check are one finding; a second `case` with the value of one before it in JavaScript and PHP, which was never matched;
and a function defined twice in one place in Python, JavaScript, Lua, PowerShell and Ruby, whose first is replaced
before anything calls it - `area(3)` got the second's answer, and in JavaScript, which sets every function up before the
code runs, even a call before the second did. Ruby warns of a method redefined only while a program runs with `-w`, and
`ruby -wc`, which Axiom reads it with, said `Syntax OK`. These have no change, as only the author knows which was
meant. Python's `if __name__ == "main":`, which never runs its block, is changed to `"__main__"`.

A test that never runs, or can never fail, lets a program be wrong while its tests pass, so these are looked for too.
Each was run with its own runner, testing an `add` that subtracts. Python's unittest - run by Axiom's own launcher,
which found 1 test where there were 2 - runs no method of a TestCase whose name does not start with `test`, and no test
in a class that is not a TestCase; the changes name it `test_...` and derive the class from `unittest.TestCase`, and the
tests then found 2 and one failed, `3 != 7`. A set-up spelt `setup` or `set_up` is never called, so its test stopped
with `AttributeError`; the change is `setUp`. `self.assertTrue(add(5, 2), 7)` passed, as the 7 is only the message shown
on failure; the change is `assertEqual`. A test whose assertion is caught by `except AssertionError:` or `except
Exception:` and not raised again, and a test that asserts nothing, passed with `add` wrong; they are found without a
change, the second only as a suggestion. Ruby's minitest runs no method without `test_` at its start - 1 runs, where
there were 2 tests - and `assert add(5, 2), 7` passed; the changes are `test_...` and `assert_equal 7, add(5, 2)`.
Elixir's ExUnit runs no `def test_add` - only `test "..." do` blocks - and the change writes it as one; `go test` runs
no `testAdd` - only `func Test...` - and the change names it `TestAdd`. Neither `ruby -w`, Elixir nor `go vet` says
anything of these. pytest 9.1 - even with `-W error` - collects no function whose name does not start with `test`, and
no class whose name does not start with `Test`: it collected 2 tests of 4. `assert add(5, 2), 7` passed, as what follows
the comma is only the message shown on failure. The changes name them `test_...` and `Test...`, and write `assert add(5,
2) == 7`; each then had 1 failed. JUnit's console launcher 1.11.4 found 3 tests of 8, with nothing said by it or by
`javac -Xlint:all`: it runs no method that asserts without `@Test`, and no `@Test` method that is private, static or
gives back a value, and it never calls a `setUp` with no `@BeforeEach`, whose test stopped with `NullPointerException`.
The changes add `@Test`, take away `private` or `static` - one that gives back a value is found without a change - and
add `@BeforeEach`, or `@AfterEach` for `tearDown`; each wrong `add` then failed a test, and the test that used the
set-up passed. A test whose `assertEquals` sits in a try that catches `AssertionError` printed `expected: <7> but was:
<3>` and passed; it is found without a change. Perl's Test::More passed `ok(add(5, 2), 7)`, only remarking that a test
named 7 is very confusing; the change is `is(add(5, 2), 7)`, which printed `not ok 1`. EUnit runs no `test_add` - only
functions whose names end in `_test`, and those ending in `_test_` that give back tests - and erlc says only that it is
unused; that warning and the check are one finding, whose change names it `add_test`, after which EUnit said `Failed:
1.`. A test the module exports is found without a change. Elixir's warning for `assert result = 7` is left to Elixir.

1. Each run is repeated with coverage on, and every line is scored by how often the wrong runs reached it compared with
   the right ones (the Ochiai formula, with DStar breaking ties). Of lines scored alike, the one a wrong run crashed on
   comes first: in QuixBugs' `find_in_sorted` two lines score the same, and changing the other one first gave the
   expected output for the five runs given but a `RecursionError` on another of the benchmark's tests.
2. On the most suspicious lines, the small edits behind most logic bugs are generated: `<` for `<=`, a bound one out, the
   wrong operator, integer division, `min` for `max`, an `if` / `elif` chain in the wrong order - and, from the bugs of
   the QuixBugs benchmark the search used to miss: two arguments in the wrong order, an argument, an index or a length
   one out, added at the wrong end (`result + digit` for `digit + result`), `any` for `all`, the wrong bitwise operator,
   the wrong variable, a running best replaced rather than kept (`max(longest, length + 1)`), a generator's own call
   yielded whole, a base case that answers nothing (`[]` for `[[]]` or `[n]`) or is one too small (`len(arr) == 0` for
   `<= 1`), a count never checked (`return True` for `return depth == 0`), a recursive base case that does not stop at
   an empty list, a list not shortened like the one beside it, a loop over items already taken, a place value one
   digit out (`n // 100` for `n // 10`, which takes two digits off a number where one was meant), an index passed
   on to a function's call of itself on part of a list without being shifted past the items left behind (`kth(above, k)`
   for `kth(above, k - num_lessoreq)`, the counts tried being those worked out with `len`), and an answer built from the
   function's answer for less that leaves that answer out (`[[first] + subset for subset in rest_subsets]` for
   `rest_subsets + [...]`: the subsets without the first item are subsets too) - and, in Python, an item read from the
   wrong end of a list (`sorted(marks)[0]`, the smallest, for `sorted(marks)[-1]`, the largest). Two edits add a
   line rather than change one: the piece left over when a loop ends (`lines.append(text)` before `return lines`), and
   the item pushed back onto a stack after the stack was popped down to its place.
3. Each edit is made in a private copy, built and run with every input. The first that prints exactly what was expected
   for every run is the answer. More runs, especially ones that go wrong in different ways, make the answer better.
   Several edits are tried at once, so on a busy computer one can be stopped for time, which shows nothing either way:
   it is tried again straight away, on its own and with three times as long, rather than after every edit ranked below it.
   When the edits tried beside it finished in a fifth of the time, though, the computer was not busy and the edit itself
   ran on - as `while n >= 0` does where `n > 0` stopped the loop - so it is not tried again, and the time goes on others.
   The first 40 edits, the likeliest first, are always tried, however long they take, so a busy computer does not decide
   how many are: a CI runner busy with other work once took fourteen seconds for runs that took half a second here. After
   them the search goes on for up to two minutes in all, and never for more than five. The search for the change that
   makes failing tests pass works to the same times.

Measured on the 31 Python programs of the QuixBugs benchmark that come with test inputs, each given at most its first
five inputs that the corrected version answers quickly, with the corrected version's output as what was expected: the
search found a change for 29, and each of the 29 also gives the corrected version's answer on every one of the
benchmark's tests for that program (leaving out one test each for `knapsack` and `levenshtein`, which the corrected
versions themselves do not finish in 30 seconds). 25 make the program the same as the benchmark's corrected one; the other
4 do the same in another way, such as `if perm[j] > perm[i]` for `if perm[i] < perm[j]`. It found none for `sqrt`, nor
for `lis`, whose five inputs do not show its bug.

A run that stops with an error, or is still going when the time runs out, is compared as far as it got and said to have
stopped - never to have run to the end - and an edit only counts if the program then finishes.

In every language it can read, the logic check also **follows every value through the code** (abstract interpretation).
Each language is read by a parser that agrees with its own compiler where there is one to ask - Python's `ast`, javac's
tree API, Roslyn and `go/parser` - and by Axiom's own reader for C, C++, JavaScript, Rust, PHP, Kotlin, Swift and Bash, where this machine has no
parser to ask. Everything lands in one shared form, and each
function becomes a graph of the ways through it. Every variable is tracked as the kinds of value it can hold, its range of
numbers, its range of lengths and whether it can be null, through every branch and loop until nothing changes:

| Check | For example |
|---|---|
| Dividing by something that can be zero | `total / count` when the loop that counts may never run |
| Using something that can be null | a variable set to null and only sometimes given a value; the result of `?.` used unchecked; `map.get(key)` for a key not known to be there - not one just `put`, or tested with `containsKey`, until the key's variable changes or something is removed |
| A position that does not exist | `points[3]` on a list of three |
| Taking an item from something empty | `pop()` on an empty list, `Pop()` on an empty stack - or on one empty only on some ways to it: `items = []`, an `append` only `if flag:`, then `items.pop()` |
| Text that is not a number | `int("twelve")`, `Integer.parseInt("twelve")`, `int.Parse("twelve")` |
| A condition that can never be true, or is always true | `mark > 100 && mark < 0`; `if not marks:` with `marks` still empty, said as written; `return n > 0 \|\| n < 10;`, true for every whole number `n`, said where it is written even when it is given back, kept or passed on |
| A loop that never runs, an assert that always fails | `while (n > 0)` with `n` still 0 |
| A loop that never ends | `while n > 0: print(n)` - nothing inside changes `n` |
| A call that breaks what a function checks for | `root(-4)`, when `root` starts with `if x < 0: raise ValueError` |
| A call with the wrong arguments (Python and PHP) | `area(3)`, when `area` takes a width and a height |
| null where a type leaves no room for it (PHP) | `twice(null)`, when it starts `function twice(int $number)` |
| A value that can never match its type hint (Python) | `def label(score: int) -> str` that returns `score` |
| Using a file after it is closed | `handle.readline()` after the `with` block that opened it |
| Using a connection or a socket after it is closed | `conn.execute(...)` after `conn.close()` - a sqlite3 connection, or a socket in Python, Java or C# |
| Sending on a socket before connecting it | `socket.socket()`, then `sendall` with no `connect`; `new Socket()`, then `getOutputStream()`; `new TcpClient()`, then `GetStream()` |
| A function that never stops calling itself | `return countdown(n - 1)` with no way out, or `is_even` and `is_odd` calling each other - in Python, Java, C#, JavaScript, TypeScript, Go, PHP, PowerShell, Rust, Kotlin, Swift and Bash |
| Text a page was sent, printed as it came (PHP) | `echo $_GET['name']`, as any HTML in it becomes part of the page |
| A number taken below 0 that its type cannot hold (Rust) | `marks.len() - 1` when `marks` is empty, as a `usize` holds nothing below 0 |
| Changing the size of an array (PowerShell) | `$marks = 70, 80`, then `$marks.Add(90)`, as a PowerShell array never changes size |
| A sum too big for an int | `days * 24 * 60 * 60 * 1000` with `days` 365, which wraps round to 1471228928 - Java, C#, C, C++, and Go for an `int32` |
| A lock that is not always released | `lock.lock()`, then a `return` before `unlock()` |
| A value worked out and then lost | `result = width * height`, then `result = width * width` before anything reads `result` |
| A value nothing reads | `reduced = price * 0.9`, then `return price`; or `seen += 1` in a loop when nothing else reads `seen` |
| A total replaced each time round instead of added to | `total = 0`, then `for price in prices: total = price` - 5 for 3, 4 and 5, not 12 |
| An inner loop that counts with the outer loop's variable | `for (i = 0; i < 3; i++)` holding `for (i = 0; i < 2; i++)` - the outer loop runs once, not 3 times |
| A variable declared again inside a block | `int total = 0;`, then `int total = prices[index];` inside the loop - `total` after it is still 0 (C, C++, Go and JavaScript) |
| A change to a parameter that the caller never sees | `void swap(int a, int b)` giving `a` and `b` each other's values - `swap(x, y)` leaves `x` 1 and `y` 2 |
| A value passed in and never used | `quantity = 1` at the start of `total_price(price, quantity)`, before anything reads `quantity` |
| A flag a loop never sets | `found = False` before a search loop that never sets it, then `if found:` after the loop |
| A count left out of step | `push` appends to `items` and adds 1 to `size`, `pop` takes an item out and leaves `size` as it was |
| A yes-or-no function that always gives the same answer | `is_prime` returning `True` when it finds a divisor, as it does at its end |

A loop whose test holds the first time it is made - `i = 0` against `i < 4`, or `range(4)` - goes round at least once, so
what its body certainly does is certain after it: a list it adds to is not empty, and dividing by its length is safe.

**Recursion that never ends** is a function that cannot return - nor raise, nor end the program - without calling
itself, or without calling the next of a ring of functions that each cannot return without calling the next. Every way
from the function's start to a way out is followed, and when each passes a call to the same function, the calls never
end. Only a call certainly made counts: one in a conditional expression's branches - `return 1 if n <= 1 else n *
factorial(n - 1)` - after an `and` or an `or`, or behind a base case, is not; a method a subclass can replace, a
generator and an async function are left alone; and `sys.exit`, `System.exit`, `Environment.Exit`, `process.exit` and
`os.Exit` are ways out. Each is said with what the language did when it was run: Python 3.13 stopped with
`RecursionError: maximum recursion depth exceeded` after a thousand calls, Java with `StackOverflowError`, .NET ended
the whole program with `Stack overflow.` - a `try` and `catch` around the call did not catch it - Node.js with
`RangeError: Maximum call stack size exceeded`, Go with `fatal error: stack overflow`, and PHP, where its limit was 256 MB, with
`Allowed memory size of 268435456 bytes exhausted`. A ring is said once, at its
first function, and a run that crashed in it is the same finding. C and C++ are left to `gcc -Wall`, which warns
`infinite recursion detected`.

**A value worked out and then lost** is a function's own variable given a value and then, on every way on from there,
given another before anything reads it: the work done for the first value is thrown away, and most often the second line
was meant for another variable, or the first value was meant to be used before it. Every way through the function is
followed from the line, the ways an exception can go among them - a handler that reads the variable keeps the value in
use - and a way that reaches the function's end without giving the variable another value makes it a value nothing
reads, said as **a value nothing reads** below. A starting value - a literal, None or null, an empty list, a new object made with
nothing - is left alone, as code often gives a variable one first; so is each item a for loop gives its variable, a name
starting with an underscore, the top level of a file, whose names a function it calls can read, a variable a nested
function or a lambda uses, one whose address is taken, a C++ reference and a variable one is bound to - after
`int& alias = rows;`, `alias = 10;` gives `rows` the value - and Python's global and nonlocal names. On the open-source
programs Axiom's checks are tried on - 144 Python, 182 Java, 16 C#, 24 JavaScript and 14 C files - it found
nothing.

**A value nothing reads** is a function's own variable given a value that no way on from there reads before the function
ends - or one whose only readers are the lines giving it its next value, such as a total added to in a loop and never
given back. It leaves alone what the check above leaves alone, and besides: a value given inside a `try`, which may be
worked out only to see whether it raises; a variable kept between calls (`static` in C and C++); the variable a `with` or
`using` statement names; in C++, a value made by a call or a constructor, as a lock guard does its work by being made;
`a = b = None`; and any name the function writes again after the line, outside a comment and not after a dot, so a read
inside a format or a computed key is never mistaken for none. A value a call gives back is said as a suggestion, as the
call still runs. On 69 modules of Python 3.13's standard library and 37 JavaScript files of open-source projects it said
`code = co.co_code` in `modulefinder.py`, never read, as a warning, and five calls whose results are never used as
suggestions. A total or a list handed to a call that may do something with it - `paths = install(paths)` - is used by the
function, whoever else reads it.

**What these checks say was read against code that works.** Python 3.13's own library, 1,093 files read one at a time, is
code thousands of people have checked, so what Axiom says of it is mostly either a small thing true of it or a mistake
of Axiom's own. On 2026-12-28 every claim the analyses of paths and values made on it was listed and read against the
code, but for the searches in loops, of which 26 picked at random were. They made 469, and too many were false; what made
each of those false was put right, and they now make 223. What was missing, each now a test with a program that is right
beside one that is not:

- a call that never comes back - a function of the program's own that always raises, a test's `self.fail()` - ends the way
  through the code, so `if user is None: refuse(name)` leaves no None after it;
- what a call takes out of a list, or puts in, is followed wherever in a statement the call is - `top = stack.pop()` as
  much as `stack.pop()` on a line alone - and through a method kept by name, `pop = stack.pop`;
- facts that go together are kept together: where `kept` is None only when `keep` is false, `if keep: kept.append(row)`
  uses no None. Each way through a function is followed with whether each variable it tests is nothing, false or true, up
  to 256 ways at one place, past which nothing is concluded;
- whether a name has a value after an error is worked out from which line can fail, not from the name being given its
  value inside the `try`;
- and a value tested to be of a type, or found in a list, is not None; a pattern that matches any text always finds
  something; a number compared with a constant of the program's own is as far from 0 as that constant is.

What is still said of that library and is not a mistake in it: 121 searches of a collection in a loop, which are true of
the code and cost little there, 36 values never read, and ones marked *possible* where the program's own test says a
value can be nothing and only what its callers do rules it out.

**A total replaced each time round instead of added to** is a variable that starts at 0 (or empty text) just before a
loop, is given a value with `=` on one line of the loop's own body - not under a test - that does not use its old value
but does use the loop's item or counter, is read nowhere else in the loop, and is read after it. Each time round throws
the last value away, so after the loop it holds only what the last time round gave: run in Python 3.13 and Node.js,
3, 4 and 5 give 5 where `+=` gives 12. A loop with a `break` is left alone, as the last value is then the one it stopped
at, and so is a variable that starts at None or null, which is how code keeps the last one seen. So is a loop that
follows a chain to its end - `while (tree) { max = tree->value; tree = tree->right; }`, where the last node's value is the
one wanted, as in a search tree's largest item; built with gcc, a walk down 2, 5 and 9 gives 9 - and a position a search
moves on by what an inner loop finds, such as Duval's `ans = i` in TheAlgorithms' `strings/duval.cpp`, which keeps the
start of the last stretch looked at. It found nothing on the same files.

**An inner loop that counts with the outer loop's variable** is a loop inside another that starts the outer loop's
counter or item again - a counted loop whose setup gives it a value not worked out from its old one, or a for-each loop
over it - so one variable is shared where two were meant. A counted outer loop carries on from wherever the inner loop
left the counter, and nothing else in its body may give the counter a value. When both loops count up by one from and to
whole numbers written in them, the inner loop sits in the outer loop's own body, and neither has a `break`, `continue`,
`return` or `throw`, the finding works out how the outer loop ends: `for (i = 0; i < 3; i++)` holding `for (i = 0; i < 2;
i++)` runs once instead of 3 times - 2 rounds, not 6, run in C (gcc 13.2), Java 25, C#, Go and Node.js - and with
`i < 5` it never ends: the C program was still printing after 3 seconds and 30 million lines. In a loop over items the
outer loop still takes its next item, so only a line after the inner loop that reads the item before giving it a value
is said: Python's `for row in rows:` holding `for row in row.split(","):` then `print(row)` prints `b` where the row was
`a,b`. A counter declared again in the inner loop - `int i`, Go's `i :=`, JavaScript's `let` and `const` - is a variable
of its own and is left alone, but JavaScript's `var` is one variable for the whole function, so `for (var i ...)` inside
`for (var i ...)` is said. A loop that carries on from the counter, such as `while (i < n && text[i] == ' ') i++`, moves
it on on purpose and is left alone. On 2,948 files of TheAlgorithms in C, C#, Go and Java it said one: line 47 of
`C/misc/longest_subsequence.c`, whose loop copying the answer reuses the outer loop's `i` - given `{100, 50, 1, 60, 61, 2,
3, 4}` the program prints `3: 50 60 61`, and with a counter of its own `4: 1 2 3 4`. It said nothing on the 69 Python
standard-library modules and 37 JavaScript files.

**A variable declared again inside a block** is, in C, C++, Go and JavaScript, a new variable with the same name as one
outside the block - declared inside a loop, an `if`, a `switch` or a `try`, or in a `for` loop's own setup - while a line
after the block reads the outer one, which no line gave another value. What the inner one is given is gone when the block
ends. Built with gcc 13.2, a C loop holding `int total = prices[index];` prints 3, 4 and 5 and then the outer `total`, 0;
a `for (int i = 0; ...)` that stops at the first mark over 70 leaves the outer `i` at 0, so the program prints `first pass
at 0` where 1 was meant; Go's `total := total + price` in a loop over 3, 4 and 5 prints `3 [3] 4 [4] 5 [5]` and then `0
[]`; and in Node.js `let letter = "P";` inside an `if` leaves `grade(70)` giving back `F`. JavaScript's `let total = total
+ price` reads the new `total` before it has a value, and Node.js stops with `ReferenceError: Cannot access 'total' before
initialization`, so that one is said as an error. The fix is to take the declaration off the inner line - `=` in place of
`:=` in Go, the type off in C and C++, `let` or `const` off in JavaScript. Left alone: an outer variable declared constant
or kept between calls (`static`), whose address is taken, that a function written inside the block uses, a C or C++
array, one any line gives another value or calls a method on, and in C++ one handed to a call that may change it through
a reference; an inner variable given no value, or followed in its block by a `return` or `throw`; and JavaScript's `var`,
which is one variable for the whole function. It said nothing on TheAlgorithms' C (407 files), C++ (362), Go (272) and
TypeScript (207), or on 1,164 JavaScript files from three real projects.

**A change to a parameter that the caller never sees** is a parameter given a value that no line of the function reads
after: the parameter holds a copy of what the caller passed, so the change is gone when the function returns. When the
program has one function of that name, called with a plain variable in that place, and the caller reads the variable
after the call before giving it a value, the finding names the call and the line that reads it. Run, C's `swap(x, y)` with
`void swap(int a, int b)` printed `1 2`, as the same did in Java and Python; Python's `tidy(name)`, whose `text =
text.strip()` is never given back, left `name` as `' Ann '`; and giving a parameter 0 left the caller's variable at 4 in
Node.js, Go and C#. The fix is the language's own way to change the caller's variable - in C a pointer (`int *a`, `*a =
...`, `&x`), in C++ a reference (`int &a`), `ref` in C#, a pointer in Go - and in every language giving the new value
back with `return` and assigning it at the call. Left alone: a parameter passed by reference, such as C++'s `int &a` and
C#'s `ref` and `out`; one given null or None, which lets go of what it refers to; and one handed to a call in its new value
- `ptr = shrink_array(ptr, size)` - which may change what it refers to and give the same one back, so the caller sees the
change, unless it is a plain number copied whole or the call is a text method such as `strip` that changes nothing.
On the same files and 69 Python standard-library modules it said nothing; the one thing it and the value-never-read
check had said, `ptr = shrink_array(ptr, ptr->capacity)` in TheAlgorithms' C stack, was such a call: `shrink_array` changes
the stack through the pointer and gives the same pointer back.

**C and C++ as the reader now reads them.** Tried on 362 files of TheAlgorithms' C++, downloaded for the purpose, Axiom's
own reader went round for hours in `data_structures/tree_234.cpp` and then read 3 of its 49 functions. It now reads a
constructor's initialiser list whole, braces and all (`: items({{item, 0, 0}})`); a constructor after `explicit` and a
destructor after `virtual`; a field given its value in braces (`Node *root_{nullptr};`), whose closing brace was taken for the end of the
class; a constructor or destructor written outside its class (`Tree234::~Tree234() { ... }`), after which the rest of the
namespace was skipped; a template call (`extract_byte<uint32_t>(512, 1)`), which was read as two comparisons; and a
`switch`'s `default`, which was read as the end of the case above it, so its code seemed never to run and a value no
case named seemed to go past the switch - built with gcc, `pick(3)` reaches the `default` and stops with `Assertion
failed: kind == 1`, where the proofs had said no way reaches it. C and C++'s `assert(x)` is read as the assert it is: the
code after it runs only where `x` holds, so `assert(tree != NULL); tree->value` is no longer said to go through a NULL
pointer, and an assert at the top of a function that reads only its parameters is a requirement its callers are checked
against, as Python's is - `halve(0)` against `assert(count > 0)` is said to stop the program, as the gcc build did with
`Assertion failed: count > 0`. A pointer an assert tests on its own is said as NULL or nullptr in the inputs that break
it, not as false. A leak is said only of a pointer that goes when the function returns - a parameter or one of its own
locals - so `array = malloc(...)` then `assert(array)` in a function that fills in a file's own `array` is not one. On
the 2,481 files above, no line was then said to be unreadable (`tree_234.cpp`'s 49 functions in about 4 seconds), and 21,386
functions were read in all where 21,163 were - though some were still left out without a word, as told below; 12 NULL-pointer findings are gone, each on a pointer an assert had just checked, and
one finding is new: `cnt` in `data_structures/trie_using_hashmap.cpp`'s `delete_word`, counted and never used.

**Every function of a C or C++ file, or a word about it.** A function the reader passes over is one nothing is checked in,
and a report that says nothing of it reads as if all was well. So the names of the functions gcc 13.2 finds in 668 files
of TheAlgorithms' C and C++ were set beside those Axiom reads. The reader had been skipping from a declaration it could
not take in to the next `;`, which is inside the function after it: `API int area(int side) {`, `T Stack<T>::pop() {`,
`TEST(Stack, Pops) {`, a class inside a class. Of the 2,977 lines gcc has a function on, Axiom now has one on all but 13:
eleven are members written `= default`, with no code to check, and two have so many parameters that gcc gives a line
further down. A line that still cannot be read leaves out the one function it is in, and the report says which: "line 161:
..., so what caml_find_code_fragment_by_digest does was not followed". It used to leave out the whole file. On the 100 C
files of OCaml 5.5.0's own runtime and libraries, that is now the one function not followed.

**What an `#if` leaves out.** Of the ways through an `#if`, one can be read. It is the one the file itself says is taken -
by its own `#define`, by a `0` or a `1`, by being C and not C++ - and otherwise the first that does not always leave:
after `#ifdef FAST`, `return quick(n);`, `#endif`, the lines below do run wherever FAST is not defined, and are not said
never to. What the other ways read or give a value to is kept in mind, so a variable only they use is not called unused.

**A guard whose call may not come back.** `if user is None: abort(404)` is how a Flask page refuses, and `abort` is not in
the file. Whether such a call comes back cannot be known, so after one that ends what an `if` guards, what the `if` asked
about is taken as not known, in Python, JavaScript, TypeScript, Java, C#, Go, PHP and C; and Go's `t.Fatalf` never comes
back. A guard that prints, logs or adds to a list does go on, and `if user is None: print("nobody")` before `user.name` is
still said to fail.

**Every value of an enum.** In Java, PHP and Python an enum's value is one of its cases, so after a `switch` with a case
for each, a variable every case gives a value has one. A C# or C enum may hold any whole number, a Python `Flag` two
cases at once, and a Java variable null where nothing has ruled it out, so there "none of them" is still a way through.

**What an example says has to be so.** "`chosen` is null when `item.size` is 4" is no help where 4 is just what makes it
something. An example is told of the time round a loop that fails, not of one before it; a value whose field was read is
something; a loop's variable is called what the program calls it; and a length is never -1.

**What C's macros do.** `SWAP(left, right)` reads like a call that is handed two numbers, and changes both: the compiler puts
the macro's text there before it reads the program. So the text of every `#define` of a file is read for what it does with
what it is handed - which of it is given a value, `CLEAR(x)`, `NEXT(p)`, `scanf("%d", &(x))`; whether it leaves the
function, or the loop, `CHECK(p)` for `if (!(p)) return -1`; whether it begins a loop or an if, `EACH(i, 3)` - and through
the macros it uses itself. Before, a program built with gcc that printed `10 7 97 2 2 3` drew five claims that its
own output went against, one of them a certain one that `text` is NULL just after `ALLOC(text, 10)` had filled it. A macro
that is the smaller or the larger of two is read as that whatever its name says: `MIN` defined with its `>` the wrong
way round gives the larger. One whose text is not in the file, as it comes from a header of the program's own, may do
anything to what it is handed when its name is in capitals.

**A number is what its type keeps of it.** 2147483647 + 1 is -2147483648 in a Java, C# or C `int`, and 2147483648 in a
`long`; 300 kept in a `uint8_t` is 44; and in C's `-1 < size`, with `size` a `size_t`, -1 becomes the largest number there is, so the test
is false. A Java program of eighteen such sums was run, and what the analyses say of each is held to what it printed. What
a language calls its limits - `INT_MAX`, `Integer.MAX_VALUE`, `int.MaxValue`, `math.MaxInt64`, `Number.MAX_SAFE_INTEGER` -
are read as the numbers they are; the ones that turn on the machine, such as `LONG_MAX`, are not given a value.

**Two names for one thing.** `if (at->data < least) { least = at->data; before_best = before; best = at; }` is how the
smallest item of a list is found with the one before it, and `before_best` is NULL just when the smallest is the first,
which the code asks with `best == head`. So each way through a function is followed with which of its variables are the
same thing as well - `p = p1 = front`, `tail = tail->next` after `tail->next = fresh` - as what is asked of one is then
answered for the other. A struct copied from another in C or Go is a thing of its own once either is written into, where
one reached through a pointer, or an object in Java, Python or JavaScript, is not. A C++ reference, `int &first =
marks[0]`, and a C# `ref` are other names for the place they were made from: what is given to one is given to the other.
Correct code that takes the smallest item out of a list, joins two lists, or keeps the last node of one it is
building draws nothing in the languages it was tried in, beside the same code with a line of it forgotten, which does.

**Which way a loop is left.** The solver took a loop test's false way as the way out of every loop. A loop written
`while (!finished && iterations < 30000)` is tested as `finished` with the two ways swapped, so its false way goes into the body,
and the body was then worked out without the widening that lets a count settle: `iterations` grew by one on every pass, the
passes ran out first, and what was left said a test inside could never be true. Built with gcc, a loop over three turns
counting the pairs `i != n` of two loops on the same count prints 18, where Axiom had said `i != n` can never be true and
`iterations < 30000` always is; the same came up in TheAlgorithms' `numerical_methods/durand_kerner_roots.cpp`. The way out is
now the one of the test's two ways that does not come back round. The loop-never-runs check had the same gap: in `while
(backlog > 5 || orders > 0)` the loop's first test is `backlog > 5` alone, and that `backlog` stays 0 was said to mean the
loop never runs, where gcc's build of `drain(3)` prints 3. A loop is now said never to run only where failing its first test
leaves the loop. States left unsettled also misjudged code before such a loop: in a topological order ending in `while
(!ready.empty())` with `placed[count++]` inside, the loop gathering the nodes nothing points at was said never to run,
where g++'s build prints `0 1 2`, as were loops in TheAlgorithms' `graph/topological_sort_by_kahns_algo.cpp` and
`graph/kosaraju.cpp`.

In Ruby, Lua, Perl, Dart, Scala and Fortran, whose values are not followed through the code, a logic check - which
PHP and PowerShell have too - finds the plainest case of it: two lines one after the other, at the same indentation, each the whole of a
statement giving the same plain variable a value - `$result = $width * $height;`, then `$result = $width * $width;` - the
second neither declaring it again, nor reading it, even inside its text, nor given only under a modifier such as `if
ready`. A starting value given first is left alone, and so is a second value that names a function or method the file
defines, which may read the variable from where it is, and two lines inside a block whose rescue, catch or except reads
the variable, as an error on the second line takes the first value there. Rust's compiler says it itself - value assigned is never read - as Elixir's, OCaml's and F#'s say a
variable is unused, and Erlang does not let a variable be given a second value.

**A value passed in and never used** is a parameter given a new value, on every way through the function, before
anything reads the one the caller passed - `quantity = 1` at the start of `total_price(price, quantity)` - so the function
works the same whatever it is given: `total_price(4, 3)` gave 4 where 12 was meant in fifteen of its sixteen languages
here, OCaml not being run. Python, Java, C#, JavaScript, TypeScript, Go, C, C++, PHP and PowerShell have it followed through the code, with
the ways an exception can go; a way that reaches the end without a new value leaves the parameter unread rather than
replaced, which
is not said. A C++ reference and a C# `ref` or `out` parameter are left alone, as giving one a value gives the caller's
variable it, and so is a parameter a nested function or a lambda uses. Ruby, PHP, Lua, Perl, Dart and PowerShell have a logic check for the plainest case: the first line of the function to name the parameter is at the
function's own depth, not inside an if or a loop, and gives it a value that does not read it, even inside its text.
PHP's `&$counts`, PowerShell's `[ref]`, Dart's `this.width` and Ruby's `&block` are left alone. F# and OCaml do not give
a variable a new value, so their check finds a `let` of the parameter's name that hides it before anything reads it.
Rust's compiler warns that the value passed is never read, and Elixir's that the parameter is unused; Scala's parameters
cannot be given a value, Erlang's variables cannot be given a second one, and Fortran's arguments are the caller's own
variables unless declared `value`.

**A flag a loop never sets** is a flag set to false - or 0 - just before a loop with an if in it, and tested by an if after
the loop, when nothing in the function ever gives it another value: `if found` after the loop is never true and `if not
found` always is, so a search for 2 in 1, 2, 3 printed `found it` and then `missing` in eighteen of its nineteen
languages here, OCaml not being run. Python, Java, C#, JavaScript, TypeScript, Go, C, C++, PHP, PowerShell, Kotlin, Swift and Bash have it followed through the
code: no assignment, increment, loop variable, handler or call it is passed to as C#'s `out` or `ref` may give it a value, and a
parameter, a name a nested function or a lambda shares, and one whose address is taken are left alone. A switch such as
`debug = False` is not one: nothing is said unless the flag is set just before a loop that searches. Ruby, PHP, Lua, Perl, Dart, PowerShell, Scala, Fortran, Rust, F# and OCaml have a logic check: the flag set off on the line
before the loop's header, no line naming it but conditions that read it, and the first line from the loop's end to name
it an if of the flag or of not the flag - `unless found`, `if (-not $found)`, `if (.not. found) then`, OCaml's `if
!found`. A line handing the flag to a call - as PHP's references, Perl's `\$found`, PowerShell's `[ref]` and Fortran's
arguments let a call set it - leaves it alone. Elixir and Erlang do not let a loop change a variable outside it.

**A count left out of step** is a class keeping a list and a number saying how many it holds, where one method changes
both - `push` puts an item in and adds 1 - and another changes only one: `pop` takes an item out and leaves the number
as it was, so three pushes and a pop said 3 where 2 were left, in all fifteen of its languages here. Python, Java, C#,
JavaScript, TypeScript, Go, C++ and PHP have it found by comparing what each method does to the object's fields - `append`, `push_back`,
`Add`, `pop`, `RemoveAt`, Go's `append` and slicing, PHP's `$this->items[] =`, `array_push` and `array_pop`, and Rust's `push` and `pop` - and Ruby, PHP, Lua, Perl, Dart, PowerShell, Scala and Rust by a logic check reading each method's lines in the language's own words: `@items << item`,
`$this->items[] = $item`, `table.insert(self.items, item)`, `push @{ $self->{items} }, $item`, `$this.size++`. The two
are kept together when one method adds an item and 1, or takes one out and 1, and the number's name has to say it
counts - size, count, length, len, num, top or n - so a running total of pushes is not taken for one. A method calling
another of the class's methods, which may keep the rule for it, a method giving either field a value of another kind -
`size = len(items)`, `items = []` - and a constructor are left alone. C has no classes, and F#, OCaml, Fortran, Elixir
and Erlang have no check of it.

**A yes-or-no function that always gives the same answer** is one named as a question - `is_prime`, `hasDuplicates`,
`IsValidMark`, a name starting is, has, can, should, contains, was, are, does, needs, allows or matches - whose every
return gives back the same true, or the same false, written out: an `is_prime` that returns True when it finds a
divisor, as it does at its end, says every number is prime, and every `if` that asks it goes the same way. It is a
warning on the function, naming the lines of its returns - *`is_prime` always says True, whatever it is asked about:
each of its 3 returns gives back True - on lines 3, 6 and 7 - so asking it tells the caller nothing* - in Python, Java,
C#, JavaScript, Go, C and C++; C's are `stdbool.h`'s true and false, so one returning 1 and 0 is not read as yes or no.
It takes two returns or more, so a placeholder with one - `is_admin` returning True until it is written, or a base
class's `readable()` returning False for a subclass to change - is left alone; and a function that can reach its end
without a return gives back None, or undefined, there, so its last line has to be a return or a throw. Python 3.13's own
library, in 1,094 files, the npm that comes with Node, in 1,174, and the 397 programs of the open-source corpus had none.

**A binary search given a list out of order** is a search that looks at the middle item and throws away half - the
program's own, or the library's `bisect`, `Arrays.binarySearch`, `Array.BinarySearch`, `std::binary_search`,
`sort.SearchInts`, `binary_search`, `bsearch`, Scala's `search` or PowerShell's `[Array]::BinarySearch` - given a list
of numbers written out of order: asked for 5 in `5, 1, 4, 9`, every one answered no in eighteen of its nineteen
languages here, OCaml not being run. The contract, a list in order, is read from the search itself: a function working
out a middle by halving two bounds, testing its list's item there, moving a bound to the middle or searching again
beside it, and never writing into the list - so quicksort's middle pivot, merge sort and binary insertion sort, given
lists out of order on purpose, are left alone. The list is checked where the call writes it, or in the nearest line
before that gives the name it passes, with no line between naming it, so a list sorted before the search, added to or
read in is left alone. The change writes the list in order. Elixir and Erlang have no check of it.

**A not-found answer used as a position** is a function of the program answering -1 when it finds nothing - `return -1`
after a loop returning the place it finds - and a caller reading a list at its answer with nothing checking for -1
first: `place = find(names, "dan")`, then `names[place]`. What -1 does there was run in each language: Python, Ruby,
Perl and PowerShell printed `cat`, the last name, as if it had been found; JavaScript and TypeScript printed
`undefined`, Lua `nil`, and PHP warned `Undefined array key -1`; Java and Scala stopped with
`ArrayIndexOutOfBoundsException`, C# with `IndexOutOfRangeException`, Dart with a `RangeError`, Go with `index out of
range [-1]`, Rust with a panic, and C++'s `at` with `std::out_of_range`; C printed stray bytes from before the list, and
Fortran a blank line, but for a build with bounds checked, which stopped. The answer is read straight from the call -
`names[find(names, "dan")]` - or through a variable given it whose first use after is the read; a line comparing it, or
a condition naming it, checks it, and the read is left alone. Scala's and Fortran's reads look like calls, so only a list
the file declares is taken as one. F#, OCaml, Elixir and Erlang answer not found with an option or an atom a caller
has to match, and have no check of it.

The ten languages whose values are not followed through the code - Ruby, Lua, Perl, Dart, Scala, Fortran, Elixir, Erlang, F# and OCaml - and PHP, PowerShell and Rust have a logic check for **two comparisons of one number** that decide less
than they seem to, which the analyses find in Python, Java, C#, JavaScript, TypeScript, Go, C, C++, Kotlin and Swift as a condition that can never be true or is always true:
`mark > 100 && mark < 0`, which no number makes true, so what it decides never happens; `answer != 1 || answer != 2`,
which every number makes true; and `score >= 50 && score > 40`, whose second half adds nothing - often a range with one
side facing the wrong way. Each comparison is of the same name with a number, written either way round, in the
language's own words - `-gt` and `-and` in PowerShell, `.and.` and `/=` in Fortran, `=<`, `=/=` and `andalso` in Erlang,
`<>` in F# and OCaml, `~=` in Lua - and the two are joined by one and or one or with nothing else between them. An or
whose half an and on either side would take first is passed over, and so is a half after a not. What a pair decides is
worked out for every number, whole or not, so `x > 5 && x < 6` is not said to be never true.

**A loop that stops after its first item** - an if in the loop that returns when the item matches, and an else that
returns when it does not - is found in Python, Java, C#, JavaScript, TypeScript, C and C++, and by a logic check of its
own in Go, Rust, Dart, PHP, Perl, Scala, PowerShell, Ruby, Lua and Fortran: `if item == wanted { return true } else {
return false }` looks only at the first item, and `contains([3, 5, 7], 7)` said no in all ten here. The if must start
its chain and end with a return, the else hold nothing but a return - in Fortran, after the value it gives the
function's result - and the loop end where the else does. Left alone: an else giving back the loop's own variable, the
first item itself; an if whose return is inside a further if; an else-if chain that skips some items before deciding;
and PowerShell's `ForEach-Object`, whose `return` goes on to the next item. The change takes the else out where the line
after the loop already gives back the same, and puts its return after the loop where the loop ends its function or an
if; where other code follows the loop, or the loop is inside another, none is offered, as moving the return would change
what runs. Elixir, Erlang, F# and OCaml have no return to leave a loop early.

**A list filled and never read** - every line naming it after it is made only adds to it, and nothing gives it back,
prints it or passes it on - has a logic check in Python, Java, C#, JavaScript, TypeScript, Go, C++, Rust, Ruby, PHP, Lua,
Perl, Dart, PowerShell, Scala and F#. Most often the function gives back what it was given: `result.append(mark * 2)` in
the loop and then `return marks`, which gave back 1, 2, 3 where 2, 4, 6 was meant in all sixteen here. The list must be
made empty inside a block, in the language's own words - `[]`, `new ArrayList<>()`, `Vec::new()`, `my @result`, `@()` -
and every later line naming it must be a whole statement that only adds to it, with what is added never naming it. Left
alone: a set read through a membership test or through what its add says - `if (!seen.add(mark))` - a map whose every
update reads it, and any list another line names. The change gives back the filled list in place of a parameter the
function gives back, when the parameter is of the list's type, or as Scala's `toList` and F#'s `List.ofSeq` make it; where
the function gives back another local, or a parameter of another type, none is offered. C and Fortran fill arrays by
position rather than adding to them, and Elixir's, Erlang's and OCaml's lists are not changed in place.

**A sum too big for an int** is int arithmetic whose values the code shows and whose result passes what an int holds -
2,147,483,647, or -2,147,483,648 below. Java and C# work it out as an int, and it wraps round: `long millis = days *
24 * 60 * 60 * 1000`, with `days` 365, printed 1471228928 in Java 21 and in .NET 10, not 31536000000, as it is made a
long only after it has wrapped. C and C++ leave what happens then undefined - gcc 13.2, building as Axiom does,
printed 1471228928 too, with no warning even with `-Wall -Wextra` - and Go wraps an `int32` round, as its rules say:
with `days` an `int32`, Go 1.27 printed 1471228928, and neither `go vet` nor `go build` said anything. Go's own `int`
is 64 bits, and holds it. The finding works out the exact value and the one it wraps to, and its change makes the
arithmetic 64 bits from its first number: `(long) days * ...`, or an `L` after a written number, in Java and C#;
`(long long) days * ...`, or `LL`, in C and C++, as a `long` is 32 bits on Windows - `(long) days` printed 1471228928
there; and `int64(days) * ...` in Go, only when the rest are written numbers, as Go refuses to build an `int64` beside
an `int32` - mismatched types int64 and int32. A long, an `L`, a cast to long, a value the code does not show, a
result that fits, C's `long` and its unsigned types, and Go's `int` are left alone. Arithmetic written all in numbers
is the logic check's in Java and Scala; C#'s compiler refuses it (CS0220), Go's refuses it for an `int32`, and gcc
warns of it in C and C++, with -Woverflow.

The checks look across functions. A call to one of the program's own functions is matched to it, so the call can be
checked against the arguments the function takes, the type hints it gives and the guards it starts with - its
**contract**. A guard that ends the whole program instead of raising - `sys.exit`, `System.exit`, C's `exit` - is where the
program stops rather than a contract, so a call that reaches it is not reported as breaking one. What a function returns
is worked out once and used at every call, which is how a function that always returns None is caught where its result
is used. That is the function's **promise** - its postcondition - read from every way out of it: the values its returns
can give, and whether every one of them gives a value that is never None or null. A caller's test the promise rules out
can never be true, and the finding says why: `if place is None:` after `place = find(items, 3)`, where `find` gives back
a position or -1, is told that `place` is what `find` gave back on line 9, and `find` gives back a whole number of -1 or
more, never None - it returns on lines 4 and 5; `place == -1`, where `find` gives back a position or None, is told the
same way. A function promises never to give nothing only when every way out of it gives a value known not to be nothing:
one that can run off its end after calling a function that comes back, gives back what `dict.get` or a parameter gave,
is wrapped by a decorator, or in JavaScript ends without a `return`, promises nothing either way. A function that
divides by what it is given - `sum(values) / len(values)` - is followed from every call the program makes to it, with
that call's own arguments: when none of them can make the divisor zero, the finding stays, since the
function still does not check what it is given, but as a warning that says every call gives it what keeps this from
happening. When one call can, nothing calls the function, the function is handed around as a value, or it is called from
more than twenty places, the finding is reported as it was found. What a method returns is never assumed, because a subclass can
replace it. A variable's declared type also sets its range, so `b < 0` for a C# `byte` can never be true, and a number
kept in a `double` divides into infinity rather than failing, since dividing a double by zero is no error.

**Across files**, a program is checked as one. A call is matched to the function it runs wherever that is written:

| Language | Followed through |
|---|---|
| Python | `import helpers` then `helpers.total()`; `from helpers import total as sum`; relative imports inside a package; star imports |
| JavaScript | `require` - kept whole, destructured, or `require('./helpers').total` - and `import` of a named, default or `* as` export, found in the other file's `module.exports`, `exports.total` or `export` |
| C, C++ | the function of that name defined in another `.c` file - one in the caller's own file first, as a `static` function there hides the rest |
| Java, C#, Go | the classes, and the package, the files share |

A call is followed only when one function is certainly meant. A name bound twice, set again after it is declared, or
exported inside a branch or a function; a module that is not one of the program's own files; two functions that could
both be meant - each leaves the call alone rather than guess. Top-level code runs in order, so a call written above the
`def` or `const` it uses fails there with a NameError or ReferenceError, and is not followed either; a JavaScript
`function` declaration is ready from the first line. What the function in the other file returns, the guards it
starts with and the text it runs are all checked at the call, and a finding that points at a line in another file names
the file: `when x < 0 it raises ValueError (line 2 of maths.py)`. Every Python module has variables of its own, so a
function in another file that changes its `items` is not taken to change the caller's.

The order things happen in is checked too (**temporal properties**): once a file or stream is closed it must not be
used, and a lock that is taken must be released on every way out of the function.

Protocols are followed as **state machines** along every way through a function: a file is opened, used, then closed; a
database connection - `sqlite3.connect` - or a socket is made, connected, used, then closed, and is reported when it is
used once closed, sent on or received from before it is connected, or left open when the function returns. Each failure
is said as the language raised it on this computer: `sqlite3.ProgrammingError: Cannot operate on a closed database.`,
Python's `OSError`, Java's `SocketException: Socket is not connected`, .NET's `InvalidOperationException` and
`ObjectDisposedException`. The end of a `with` block closes a file or a socket, but not a sqlite3 connection - its
`with` block commits and leaves it open, as Python 3.13 did, reading from it after the block - so the advice for one
left open is `contextlib.closing`; and a server socket, which binds, listens and accepts, is never taken to send before
connecting; a lock is taken, then released; a thread is made, then started - once - and only then waited for. Starting a
thread a second time, or joining one never started, is found - including a thread made before a loop and started inside
it.

**Exception flow**: a `return`, `break` or `continue` in a `finally` block replaces what the `try` block returned and
throws its error away, so it is reported in Java and Python (C# refuses to compile one). In Python, a variable given its
value only inside a `try` has none if the `try` failed before that line, so reading it in the `finally` block, or after an
`except` block that carries on without giving it one, raises `UnboundLocalError` - and a read behind a condition, which a
flag set by the `try` may guard, is not claimed.

A failure the code **catches on purpose** is not reported: trying first and handling what goes wrong - `int(text)` inside
a `try` with `except ValueError` - or a test checking that bad input is refused, in `with pytest.raises(ValueError):` or
`with self.assertRaises(ValueError):`, in a JUnit 4 test marked `@Test(expected = X.class)`, or in a lambda handed to
JUnit's `assertThrows(X.class, ...)`, to `Assert.Throws<X>(...)`, or to Jest's `expect(...).toThrow()`. An assertion
that wants exactly one type - `assertThrowsExactly`, MSTest's `ThrowsException` - is held to it, and a test that expects
another exception, or none with `.not.toThrow()`, is still reported. Only a handler in the same function counts, and
only one that certainly catches:
it names the exception the failure raises, or a type the language's own documentation puts above it - `except
ArithmeticError` catches a `ZeroDivisionError`, `catch (IllegalArgumentException e)` a `NumberFormatException` - or one
of the program's own classes the exception extends; it has no `when` test that could let the exception past; and it does
not raise it again. Where the code does not show which exception a failure raises, every one it could be has to be
caught: an index outside a C# array raises an `IndexOutOfRangeException`, and outside a `List` an
`ArgumentOutOfRangeException`. A caller's `try` around a call is not enough, since another caller need not have one.

**Loops** are reasoned about with **relations between variables**, settled by the constraint solver. A counted loop's
counter is tied to its limit - inside `for i in range(len(a))`, `i ≤ len(a) - 1` - so `a[i + 1]` is found past the end
on the last time round whatever the list's length, as is `a[i]` under `i <= a.length`, a loop counting down from
`a.length`, or `a[i - 1]` on a Java loop's first time round. A read that waits on a test - `i > 0 ? a[i - 1] : 0`,
`a[i + 1] if i + 1 < len(a) else a[i]`, the right of `&&`, `||`, `and` or `or` - counts only where the test lets it
through, so a knapsack table with a row for no items is left alone; where the test lets a bad index through one time
round in, `i > 0 ? a[i - 2] : 0`, the failure is put there, when `i` is `1`. A while loop's **candidate invariants** - its condition's
relation, such as `lo <= hi`, and the bounds its starting values give - are kept only when the solver shows them
**inductive**: true on entry, and kept by every way through the body. They are proven together (the Houdini method):
each must be kept given all the others still standing, and any that is not is dropped and the rest tried again - so in
TheAlgorithms' C# Fibonacci search, `fibonacciNum >= 1` and `fibonacciNumPrevious >= 1` each keep the other, where neither
is kept on its own, and the loop is no longer said to be able to get stuck with every number 0. A starting value given
from another of the loop's variables - `fibonacciNum = fibonacciNumPrevious` just after `fibonacciNumPrevious = 1` - is
followed too. Within them, a state that one time round leaves
unchanged is a loop that never ends - the binary search that sets `lo = mid` gets stuck when `hi` is `lo + 1`, and the
finding shows that state and the invariants that make it reachable. How the middle is worked out is each language's own: a
whole number cut down in Java, C, C#, Go and Rust, and by `//`, `int(...)` or `Math.floor(...)` in Python and JavaScript;
rounded to the nearest, a half to the even number, by PowerShell's `[int]`, so a search there stays on 0 and 1 but not on 1
and 2; and between the two for decimals, where nothing is said, as a decimal between 0 and 1 is neither. A state is only one the
loop can be in where each number in it can be what it says. A parameter may be given any number its type holds - none below
0 for Go's `uint` or Rust's `usize` - what is typed in may be any, and so may what a list holds; but what a call or a sum
that is not followed gave is one number, and not a known one, so `while left > 0` that takes away a `step` such a call gave
is not said to be able to get stuck. Changed to be so on 2026-12-28, the check was run before and after over 4,672 files of
Python's library, Go's own source, and open-source C, C++, Go, JavaScript and TypeScript: it says two more loops can get
stuck, and none fewer. Both can: TheAlgorithms' C++ `modular_inverse(-1, 0)` adds 0 to a number below 0 until it is not
below 0, and its JavaScript `gridGetX(0, 0)` takes 0 columns away until none are left over.

**Taint**: text the person running the program controls - what they type, the program's arguments, its environment -
is followed through assignments, joining and formatting text, and the program's own functions in both directions, to
where it becomes something that runs: `eval` and `exec`, a shell command, SQL. Turning it into a number ends it, and a
query given its values separately (`execute("... WHERE name = ?", (name,))`) is safe, since only a query's own text
is checked. What code Axiom cannot see returns is never assumed to carry taint. In PHP, what a page is sent - `$_GET`,
`$_POST`, `$_REQUEST` and `$_COOKIE` - is followed as well, into `eval`, `exec` and its kin, backticks and a database's
`query`, and to one more place: printed into a page as it came, where the browser reads it as HTML, a `<script>` in it
included (CWE-79). `htmlspecialchars`, `escapeshellarg`, `mysqli_real_escape_string` and `(int)` end it, and so does a test
of it: `in_array($sort, $columns)`, `isset($titles[$page])`, `preg_match`, `is_numeric`. Whether a pattern lets too much
past is not looked into, and nothing is said of a program whose `header` says that what it prints is not HTML. Run in PHP,
`' OR '1'='1` joined into a query for one name gave back both rows of a table of two, and given to `execute`, neither.

**Resource ownership**: a file or stream a function opens is its own until it is closed or handed on - returned, stored,
passed to a call, or wrapped in another stream, which owns it from then on (**escape analysis**). One still its own and
still open on a way out of the function is never closed, and for a writer that can mean the file is left empty. Python's
top-level code is left out: the interpreter closes its files when the program ends. So is PHP, which closed a file as soon as
no variable held it. Ownership crosses functions: one of
the program's own functions that gives back a file it has just opened on every way it returns - `return open(path, "a")`,
or a variable given one once, never closed, and returned - opens a file for whoever calls it, so the caller owns it and
the finding names the helper and the line where it opens the file. A call is taken to run such a helper only when it
certainly does - never a method a class made from its own could replace - and a helper that gives back a file on some
ways only is never taken to open one. On the 69 Python standard-library modules the other checks were tried on, it
reported nothing more.

A throw is a way out too. A file still open where a `throw` or `raise` leaves the function - nothing in the function
catching it - is reported with that line: a writer given 60 and 70 before `throw new IllegalArgumentException(...)` on a
negative mark left the file empty when run, with Java 25 and with .NET 10 (after a garbage collection and its finalizers
too), and with Python 3.13 the file was still empty inside the caller's `except` block. A failed `assert` and a call that
ends the program, such as `sys.exit` or `System.exit`, are left out, as the operating system closes every file when a
program ends. A file that a return leaves open as well is reported for the return. Cleanup written as a test of what the
variable holds is understood: on the way past `if (writer != null) writer.close();`, `if f is not None:` or
`if target is not sys.stdout:` that skips the close, the variable cannot hold a file the function opened - `open` and
`new` never give back null, None or an object the program already had - so it is not reported, while
`if (writer == null) writer.close();` still is. A file returned inside an object a call makes, as `return _ProxyFile(f)`
in the standard library's `mailbox`, is handed on. Those three, and the `null` and `None` tests, were each reported
before as a file never closed. Over the 81 real files tried that open a file - 23 Java and 1 C# from TheAlgorithms and
57 Python standard-library modules - throws reported nothing; one report left is `tarfile`'s, where Axiom takes any
call inside a `try` as one that may raise what its `except` catches.

Python also has a logic check that reads the code as text for a file opened into a variable and never closed. It leaves
alone a file handed on the same ways: returned or yielded - alone, in a tuple, list or dictionary, or inside a call to a
class, which PEP 8 names in CapWords - given whole to another name, an attribute or an item, as `self.file = f`, or added
to a collection. A file passed to a function that only uses it, as `json.dump(data, f)` or `return json.load(f)`, is
still reported. Over the 57 standard-library modules it reported one file fewer, in `os`'s `fwalk`, which puts the file
it opens on a stack beside the function that closes it, and yields it.

**Aliasing** is followed: after `b = a`, both names hold the one list until either is given another value, so `b.clear()`
empties `a` too - and a finding about `a` says that `b` is the same list. Where two ways through the code meet, two names
share a list only if they do on both.

Each function has an **effect summary**: which of its parameters' lists, dictionaries and sets it adds to or removes
from, which fields of its object, which module variables - with the line that does it, followed through the functions it
calls. With aliasing, that makes changing a collection while a loop walks over it a matter of meaning, not spelling:
`passed.remove(mark)` inside `for mark in marks:` when `passed = marks`, or `drop(marks, mark)` when `drop` removes from
the list it is given. A list then skips items, a Python dictionary or set raises `RuntimeError`, Java can throw
`ConcurrentModificationException` and C# throws `InvalidOperationException`.

**Threads** are followed from where the program starts them - `new Thread(...)`, `Task.Run`, `Parallel.For`,
`threading.Thread(target=...)`, an executor - to the code they run, and whether more than one copy of it runs at once:

| Check | For example |
|---|---|
| An update two threads can lose | `count++` in a `Runnable` given to two threads, `total += x` in a `Parallel.For` body |
| A flag a thread may never see change (the memory model) | `while (running)` on a field that is not `volatile` |
| Locks taken in opposite orders | `synchronized (a) { synchronized (b) ... }` in one place, `b` then `a` in another |
| Locks taken round a circle, of any length | `first` then `second`, `second` then `third`, `third` then `first` - three threads, one at each |
| A Python `Lock` taken again by the thread holding it | `with self.lock:` around a call to a method that takes `self.lock` too |
| A result read before the threads changing it have finished | `print(total)` between `worker.start()` and `worker.join()` |
| Shared data used without the lock that guards it elsewhere | a `synchronized` `deposit()` and a `getBalance()` that is not, called on another thread |
| `wait` or `notify` without its lock, or `wait` outside a loop | `wait()` in a method that is not `synchronized` |
| `run()` called instead of `start()` | `worker.run()`, which runs the work on the calling thread |
| A lock let go when it is not held | `lock.release()` twice, `mu.Unlock()` after it was already unlocked, `Monitor.Exit` with no `Monitor.Enter` |

Deadlocks are found in a **lock-order graph**: an edge from one lock to another wherever the second is taken while the
first is held, including inside a function called while it is held - with that function's parameters replaced by what
the call passes, so `transfer(a, b)` on one thread and `transfer(b, a)` on another are seen to take the same two locks
in opposite orders. Any cycle in the graph is a possible deadlock, however many locks it goes through, but only when
threads could be at all its places at once: a lock held around all of them lets one thread in at a time, and the main
thread cannot be at two places together, so neither is reported. Java's and C#'s locks can be taken again by the thread
holding them; a Python `threading.Lock` cannot, which is why taking one twice is a deadlock with no second thread.

Races come from two relations. **Happens-before** orders the code that starts threads against the threads: what comes
before `start()` happens before everything the thread does, and everything the thread does happens before the `join()`
that waits for it - so code between the two runs at the same time as the thread. A thread handed to other code, which
could join it anywhere, is never claimed to be unfinished. The **lockset** of each access is every lock held at it - by
`synchronized`, `lock` or `with`, by `lock()` and an `unlock()` in a `finally`, or by the code that called the function
it is in. Two accesses to the same field or variable race when nothing orders them, one changes it, and no lock is held
at both. A field of an object is only shared by threads using that same object. When nothing waits for a thread that one
name holds - `worker`, started with `worker.start()` - a result read before it is waited for gets a change that waits
first, on the line before: `worker.join()` in Python, `worker.Join()` in C#, and `worker.join()` in Java only where the
method already says it throws `InterruptedException`, as Java will not build the call otherwise. Run, the read printed 0
in Java 21 and .NET 10, and in Python 3.13 the whole total four times in five and 749561121 once; with the change, all
three printed 4999950000.

**Properties the code states** are proven or broken by **formal verification**. A property is an assert - Python's
`assert`, Java's `assert`, C and C++'s `assert`, C#'s `Debug.Assert`, `Trace.Assert` and `Contract.Assert`,
JavaScript's `console.assert` and Node's `assert` - or a contract the code declares explicitly: icontract's `@require`,
`@ensure` and `@invariant` and deal's `@pre`, `@post`, `@ensure` and `@inv`, read only in a file that imports the
library; JML's `requires`, `ensures`, `invariant` and `loop_invariant` clauses in `//@` and `/*@ @*/` comments; and Code
Contracts' `Contract.Requires`, `Contract.Ensures` and `Contract.Invariant`. A comment's wording and a function's name
are never read as a contract. Every way to each property is followed with exact numbers, as the symbolic executor
follows them, and each property comes out as one of four answers, listed under **Properties checked**:

| Answer | What it means |
|---|---|
| PROVEN | Every way to it was followed to its end, and Axiom's solver showed none of them can break it |
| COUNTEREXAMPLE | Inputs that break it were worked out, and the finding gives them, with the tests the breaking way goes through |
| INCONCLUSIVE | Neither: a limit was reached, a test could not be followed, a sum could pass its type's limits, or the solvers disagreed |
| UNSUPPORTED | It holds something Axiom does not model - a division whose answer is a floating-point number, a condition it could not read |

INCONCLUSIVE and UNSUPPORTED are never taken as proven. Each answer says what it rests on: the requirements and
invariants assumed as the function starts, fields given any value they could hold, a value of no declared type taken as
a number, calls to code outside the program, and that a proof shows what holds whenever the line is reached - not that
it is always reached, nor that the function always finishes. Python's whole numbers have no limit; Java's, C#'s, Go's,
C's and C++'s are checked against their type's, and a way on which a sum could pass them is INCONCLUSIVE, as is one past
2⁵³ in JavaScript, where whole numbers stop being exact.

A loop is cut with an invariant - its JML `loop_invariant`, or an assert at the top of its body taken as one - when the
function has that one loop, at its top level, with no `break` or `continue`: the invariant is proven where the loop
starts and kept by one time round from any state it allows, and then everything after the loop is followed from any
state the invariant allows with the loop's test false. Without a cut, a loop is followed only as many times round as
its bound allows when that is fixed. The questions asked are written in SMT-LIB 2 - the first 12 of each property,
behind **The questions asked** - so any solver can check them; when Z3 or cvc5 is on the PATH, or named by the
`AXIOM_SMT_SOLVER` environment variable, it is asked them as well, and when the two disagree neither answer is taken
and the property is INCONCLUSIVE. The tests run with Z3 5.5.0 installed, so a test that expects PROVEN or COUNTEREXAMPLE
fails if Z3 disagrees with Axiom's own solver. One
check spends at most 30 seconds on proofs, 5 each time it follows a function through, 60 functions and 60 questions to
an installed solver; functions the escalation plan puts at level 4, proof, go first, with 10 seconds a time.

Contracts are checked across functions as each form defines them. A requirement no values can meet is reported, with
the requirements that contradict each other. JML joins an override's specification cases with `also`, and Code
Contracts passes requirements and promises down to every override: there, the override's own body is held to every
promise it inherits. In a Python class built on icontract's `DBC`, an override's requirements are joined to the
inherited ones with or and its promises with and - and one that adds requirements to a method with none is reported, as
icontract then raises TypeError when the class is defined. Elsewhere Python's contracts stand alone, and an override
whose requirements ask more than the method it overrides, or whose promises allow a result that method's promise rules
out, is reported with values that show it. Methods decorated with deal's `@inherit` are not followed. Each of these was
run against icontract 2.7.3 and deal 4.24.6.

| Check | For example |
|---|---|
| An assert or contract that can fail | `assert low <= result <= high` when `low` is 1 and `high` is 0 |
| Requirements no call can meet | `@require(lambda count: count > 10)` and `@require(lambda count: count < 5)` |
| An override that asks more, or promises less, than the method it replaces | `@require(lambda self, amount: amount > 100)` over `amount > 0` |
| An override the base class calls with the wrong arguments | `self.area()` in `Shape.describe`, and a `Square.area(self, scale)` |
| A change made before a call is refused | `self.balance -= amount`, then `raise ValueError` when it is below 0 |
| A result checked for nothing everywhere but one place | `find_user(name)` tested for `None` at three places and used straight away at a fourth |

Each finding the analyses make says how far it was shown: **Reproduced** when a run given the inputs worked out failed
as predicted, **Rejected** when a run given every value the failing way turns on went to its end, **Symbolically
demonstrated** when inputs - or an order of two threads' steps - were worked out and nothing has run them, and
**Unverified** when nothing was. A lost update lists the order of the two threads' reads and writes that loses one,
with the value each step reads and writes from the field's starting value. The coverage names the edges of what was
followed across functions, so nothing found rests on what lies past them: the calls to code outside the program, which
were not followed into; calls sharing a name with one of the program's own functions that could not be tied to it - a
method called on an object whose class was not worked out, or a library function of the same name - which were not
followed into either; calls to a method a class made from
its own could replace, and how many of them a class of the program does replace, whose results are taken as unknown as
which one runs depends on the object; calls through a variable holding what is called; and the functions that call
themselves, directly or round a ring, whose calls are followed only by a summary of what each gives back, worked out
from the others' in at most 3 rounds.

Each finding that is an instance of a weakness in MITRE's **Common Weakness Enumeration** says which - CWE-89 for SQL
injection, CWE-833 for a deadlock, CWE-835 for a loop that never ends, and so on - with a link to the entry, an
authoritative description independent of Axiom's own. Every entry was fetched and its title copied from it; CWE
numbers are permanent, so the links do not move. A rule is classified only where the entry's own description fits
everything the rule reports, in that language: CWE-584 is a `return` in a `finally` block, and Axiom's rule also
reports `break` and `continue`; CWE-129 is an index that comes in from outside unchecked, and Axiom's index rule
also reports one worked out a step too far inside the function; CWE-476 is a NULL *pointer*, which Java's `null` and
Go's `nil` are and Python's `None` is not. The command line's JSON carries the CWE too.

Each language keeps its own rules, and a finding says what that language actually does:

| | |
|---|---|
| **Go** | A nil slice has no items and a nil map reads as missing, so `len`, indexing and `range` on them are all fine, while reading a field through a nil pointer is a panic - and a method with a nil receiver is ordinary Go, so `if c == nil` at the top of one is not a test that can never be true. Both sides of a division have the same type, so a whole-number divisor means whole-number division. `panic` is what a guard raises, while `os.Exit` and `log.Fatal` end the program, so nothing after one runs; a deferred call runs on every way out, so a lock released by `defer` is never reported as left locked, and one taken by `defer` is taken for the caller. A slice is a value, so handing it to other code cannot change how long it is. Goroutines started with `go` are followed like any other thread. |
| **JavaScript** | Dividing by zero gives Infinity rather than failing, and a position past the end gives `undefined`, so neither is reported. Every object and array is true however empty, only `0`, `""`, `null` and `undefined` are false, and `a?.b.c` gives nothing when `a` is nothing - the whole chain is skipped, not just the next step. `typeof x === "number"` says x is something. A variable declared with no value is `undefined`, so reading a field of it is a TypeError. `process.exit` ends the program, so nothing after it runs. Only one arm of `?:` runs, and the right of `&&` or `||` only when the left does not decide, so what they assign may not have happened; a comma list is worked out one value after another, so in `(seen = new Set(), seen.add("."))` `seen` is a Set by the time `.add` is read. |
| **C and C++** | Dividing by zero, going through a null pointer and reading past the end of an array are undefined behaviour, which usually stops the program. `malloc` and its like can come back with nothing, so what they return is checked before it is used. `exit` and `abort` never return, so nothing after one runs. In C++ an overloaded operator is read as a function of its own - `operator*`, `operator<<` - and `<<` and `>>` on a stream are the stream's writes and reads, not shifts: `std::cin >> count` gives `count` the number typed, as `scanf("%d", &count);` on a line of its own does. A variable whose address is handed out - `&end` to `strtoll`, `&count` to a function of the program's own - is changed by the calls given the address and by writes through a pointer that holds it, when the address only goes to C's own functions that keep none of it (`scanf`, `strtol`, `printf` and the like) or to the program's functions that only read and write through it; once it may be kept anywhere, any call at all can change it. A tie two variables keep through a call is not followed - that a function adds to `count` only when it gives `items` memory - so `if (count > 0)` after the loop that fills them does not show `items` has memory, and a read of it there can be reported as possibly NULL. |
| **Python** | Dividing by zero is ZeroDivisionError whatever the numbers are; an empty list is false; text and numbers cannot be added. `sys.exit`, `exit` and `quit` end the program, so nothing after one runs - unless the program defines an `exit` of its own. |
| **Java and C#** | Whole-number division by zero fails while real division gives infinity; a declared type sets what a variable can hold and how large it can be. `System.exit` and `Environment.Exit` end the program, so nothing after one runs. |

For **C and C++** the same walk through the graph also checks what happens to memory:

| Check | For example |
|---|---|
| Memory used after it is freed | `free(node); printf("%d", node->value);` - including `n = n->next` after `free(n)` in a loop |
| Memory freed twice | `free(buffer);` on a way through the function that already freed it |
| Memory nobody frees | `malloc` into a local that is never freed, never returned and never handed on |
| The address of something that is about to go | `return &count;` or `return &scores[0];`, where `count` or the array `scores` belongs to the function that is returning - not a global, a `static` or a C++ reference, whose memory outlasts the call |
| A value read before it is given one | `int total; printf("%d", total);` - unless its address was taken first, as `scanf("%d", &total)` does. A `static` starts at zero, and on later calls holds what the last one left |

These findings say **Found by abstract interpretation**. Anything the analysis cannot follow - a variable a lambda or
local function can change, a field another method can change, the result of an unknown call - is treated as unknown, so
the checks stay quiet rather than guess.

Then **symbolic execution** follows each function one path at a time, with a symbol for each value it does not know,
and asks a constraint solver which ways through are possible. The solver is Axiom's own: an exact simplex over
fractions, with branching for whole numbers.

- A line that can fail gets the inputs that make it fail: *Fails when `values` is empty*, *Fails when `person` is null*.
- A possible mistake no path can actually reach is dropped as a false alarm, once every path has been followed - for
  example a `None` that only one branch gives, guarded later by the same test.
- A line that some path cannot help failing on is reported even where the values seen together could not show it: `if a
  == b:` and then `1 / (a - b)`. Its input is given as an example of that way through, never as all of it: for `if a ==
  b: return 1 / (a - b)` the solver's `a` is 0 and `b` is 0 is one of every equal pair that fails.
- Dividing by a number someone types is reported with the number that breaks it.

A loop is followed as many times as its bound when the code shows one (`for i in range(10)`, `for (i = 0; i < n; i++)`
with `n` known), and a few times otherwise. A search cut short like that never drops a finding. Paths, steps and the
solver's work are all capped - 256 paths, 20,000 steps and 50,000 constraints handed to the solver for each function,
counting a question's constraints again for each branch the solver takes, and 1,000,000 for the whole program - so a
large program still checks quickly. The work is counted, not timed, so a slow or busy computer finds what a fast one
does, only later: on the computer the limits were set on, an AMD Ryzen 9 270, 50,000 was about a quarter of a second's
work and 1,000,000 about five seconds'. Time is only a guard - ten seconds for one function, a minute for the whole
check - and when it stops a search, *Not looked for* says so.

Each of these findings also shows **the lines that decide it**, found by **program slicing**: working backwards from the
value that goes wrong, through the assignments that can reach it and the conditions that decide whether they run. For
`return total / count` that is the `def` line, `count = 0`, the loop and `count += 1` - not the lines that only add up
`total`.

For Python, a finding with inputs that break it is then **tried for real**: the function is called with exactly those
inputs - or, for top-level code, the program is run with them typed in - under a line tracer. Only if it stops with the
predicted error on the predicted line does the finding become Certain, and it says what happened: *Running
`average(values=[])` stopped with ZeroDivisionError on line 8, where `count` was 0. Lines it ran: 1-5, 8.* A parameter
the inputs leave free - one the failing way does not turn on - is given what the first of the program's own calls to
the function that passes it a value written out passes it, or else 0, and it says so: *Running `ratio(parts=[])` - `total`
given 10, as the call on line 5 gives it - stopped with ZeroDivisionError: division by zero on line 2, where `total` was
10 and `parts` was []. Lines it ran: 1-2.* Such a run can make a finding Certain, but is never held against it. The
lines it ran are compressed, so a loop that went round three times shows as `(5-7)×3`; in a notebook they are given cell by cell,
`cell 2: 1-4; cell 3: 2`. A method, which needs its object, is left as it was. A static Java method - a private one too -
is tried the same way: a small class compiled beside a copy of its file calls it through reflection with the inputs
written as Java writes them - `new int[0]`, `""`, `null`, a list of zeros - so the program's own `main` never runs, and
only the predicted exception on the predicted line makes the finding Certain: *Running `average(new int[0])` stopped
with ArithmeticException: / by zero on line 7.* It is compiled with its variables' names kept, so a NullPointerException
names the one that was null - *because "chosen" is null*. A method of an instance, a file that does not compile on its
own and an input Java cannot write down leave the finding as it was. A Go function - not a method - is tried from a
small file built beside a copy of its own, whose `main` is renamed so the program's own never runs: the inputs are
written as Go writes them - `[]int{}`, `""`, `nil`, `make([]int, 3)` - and a parameter the inputs leave free, which
takes the same way through the function whatever it holds, is given Go's zero value. The panic is recovered and its line
read from the stack, and only the predicted panic on the predicted line makes the finding Certain: *Running
`share(0, 0, "")` stopped with a panic - runtime error: integer divide by zero - on line 9.* Go builds it without
downloading anything, so a file that needs a module or the other files of its package leaves the finding as it was.
A JavaScript function declared at the top of its file is tried from the end of a copy of the file that keeps only what
the file defines - its functions, classes, constants and requires - and leaves every other top-level line empty, so the
program's own code never runs and every line keeps its number. Node compiles the copy as the program's own file, so its
requires find the program's other files, and a parameter the inputs leave free is given `undefined`, as a call that
leaves it out gives it. JavaScript divides by zero into Infinity and reads past the end of a list as `undefined`, so
only a value read from null or undefined is tried, and only a TypeError on the predicted line makes the finding Certain:
*Running `greet(null)` stopped with TypeError: Cannot read properties of null (reading 'name') on line 5.* A module - a
file with an `import` or an `export` - is copied as one, its imports finding what they find when the program runs, and a
TypeScript file is copied with its types, for Node.js to take out as it does when it runs the file itself. A method and a
function kept in a constant leave the finding as it was. A PowerShell function is called only when working out values is
all it does, as a script can delete files, and to many commands a path left out means every file there is. PowerShell's own
parser reads the function, and every function of the file it can come to call, before any of them runs: each command, each
type and each kind of statement in them has to be on Axiom's lists - `Where-Object` and `[math]` are, `Remove-Item`, `& $command`
and `> file` are not - or nothing is called and the finding is left as it was. The copy keeps the functions called, and the
names the script gives a plain value, on their own lines. An error stops only the statement it happens in, so what counts
is the error PowerShell gave: *Running `Get-Mean -Marks @()` gave the error "Attempted to divide by zero." on line 4.* An
error the function catches, or silences, neither makes the finding Certain nor is held against it. A Rust function is called
from a `main` written at the end of a copy of its file, built by rustc as a debug build, and the program's own `main` never
runs. It is called only when nothing it can come to run - by a name, a method, a macro or a value's `drop` - reaches a file,
another program, a connection or the computer's settings, or is `unsafe`: *Running `average(&[])` stopped with a panic -
attempt to divide by zero - on line 3.* A PHP function, or a method of an object made from nothing, is called from a copy of
its file that holds only what the call can come to run, on its own lines, with everything else left out. It is called only
when all of that is on Axiom's list of what only works out values: a call through a variable, a function handed over by name
that is not on it, `include`, backticks, `global` and `$_GET` each leave the finding as it was. As PHP goes on past a
warning, a warning counts too where a warning is what was predicted: *Running `named(null)` gave the warning "Attempt to read
property "name" on null" on line 5.*

Each of these runs is held up against the claim, too - a **prosecutor's pass**. When the inputs worked out are every
value the failing way turns on - each a parameter's, written exactly as a whole number, nothing, true or false, or a
list or text of at most 100 items, with nothing on the way decided by what a call gave back, a field, an item of a list
or what is typed - and every parameter is given one, a call that goes to its end without stopping shows that the failure
did not happen with the values it was predicted for. The finding is kept, as other values may still break the line, but
as possible at most: its inputs are said as *worked out to fail when*, it has no way to see it happen, a fix for it is
no more than possible, and the card says what the run did - *Not reproduced: Running `greet(null)`, with every value it
was worked out to fail with, went to its end without stopping.* - and lists the same run, marked ✕, under why Axiom
thinks it. That `greet` tests `typeof person === "object"` before it reads `person.name`, and in JavaScript `typeof
null` is `"object"`, which the analysis does not follow - so it returned first. A Python call says whether the line ran:
*line 5 ran, and did not fail*, or *it never reached line 7*. Run here, the same was shown of Java's int wrapping round
past its largest value - `share(1500000001)`, whose `count + count` came out below zero - of a nil pointer kept in a Go
interface, which is not a nil interface - `greet(nil)` - and of Python text compared with text, which the analysis does
not follow either, so a name worked out only to have 3 items was given `[0, 0, 0]`.

When the program's own run crashes at a
line the analysis shows can fail, the two are one mistake, so they are **one finding**: what the language said, with the
input that fails, the lines that decide it and the run that confirmed it - `take(False)` stopping with `IndexError: pop
from empty list` is one finding that says *On one way through the code `items` is always empty here - for example when
`flag` is False*. A crash is matched to its check by its exception and, where one exception means more than one mistake,
by its message: Python's `IndexError` is `pop from empty list` or `list index out of range`, Java's
`NoSuchElementException` an empty list's `getFirst()` but not `Optional.get()`, C#'s `InvalidOperationException` `Stack
empty.` or `Sequence contains no elements`. A crash raised by a broken contract's own check is one finding with the call
that broke it - `divide(10, 0)`, when `divide` raises `ValueError` for a count of 0 - at the call, where the fix
belongs. And an error the program raised itself, at its own `raise` or `throw`, is explained as that: a check refusing a
value, with the mistake in what gave it that value - not by the guide for the error's name, whose `ValueError` is
`int("forty-two")`.

Every fix for Python, Java or C# code is also checked for **what it changes** (semantic diffing). The fix is made in a
copy, both versions are read, and each function it touches is followed path by path in both - the same parameter, list
length or typed number is the same symbol in each - so the solver can find the inputs for which the two versions end
differently. The finding then says, under **What the fix changes**:

- *When `values` is empty: before, `average` stopped with ZeroDivisionError on line 5; now it returns 0.*
- *When `score` is 50: before, `grade` returned "fail"; now it returns "pass". For every other input it behaves exactly
  as before.*
- *`double` behaves exactly as before for every input - only the code changes*, for a rewrite that changes nothing.

"Exactly as before" is only said when every pair of paths was compared. A path that depends on something the analysis
cannot follow - an unknown call, a value it had to approximate - means the finding says it could not compare every input
instead. The same operation on the same inputs counts as the same value in both versions, so `total / people` in both
agrees without being worked out.

The **Speed** tab lists work a program repeats as its data grows. Axiom reports a list, an array or a string
searched from the start on every pass of a loop that does not change it - `if word in stop_words:` inside
`for word in text.split():` - and only where the code shows what is searched: a set, a dictionary or a range goes
straight to the item, so searching one is never reported, and a parameter with no type is reported as *possible*, with
the finding saying that Axiom cannot see which kind of collection it is. What the function does with a collection shows
its kind as well: one asked for `prices.items()`, or for `prices[name]` where `name in prices` is asked, is a dictionary.
A loop whose number of passes is written into the code - over `["-v", "-q"]` - a text written into it, such as `vowels =
"aeiou"`, which is as long whatever the program is given, and a collection each pass goes through anew, such as the line a
loop over a file has just read, are left alone. So is a search the loop is always over after - `at = names.index(wanted)`
and then `break`, or `return wanted in names` - which is made once, if at all.

Where Axiom can show that a change gives exactly the same answers, the finding shows it on your own lines - a set
made once before the loop and searched instead - and says why it is quicker. That takes all of these: the list is the
function's own, made from a literal or a copy, and is never handed to other code or seen by a nested function; the loop
only reads it; it has its value on every way to the loop; its items compare the same way in a set (plain values in
Python, `String`, `Integer` and the like in Java, `string`, `int` and the like in C#, anything in JavaScript, whose
`Set.has` compares exactly as `includes` does); and the new line cannot land inside anything else, such as an `if`
written without braces. A Java or C# change also has to compile before it is shown. Searching text for a piece of text
is never changed this way. C and C++ are not checked for this: Axiom's reader does not follow C++'s template types,
and a member `count` or `find` there belongs to a set or a map as often as to a string.

Text built a piece at a time in a Java or C# loop - `text += name` - is reported too (CWE-1046): a string there never
changes once made, so each `+=` makes a new one and copies all the text built so far into it, and the work grows with
the square of the number of pieces. Python and JavaScript are left out, since CPython usually grows the string in place
and JavaScript engines join strings lazily. The change offered builds the text in a `StringBuilder` - made from it before
the loop, added to inside, and turned back into the text after - and only where it gives the same text: the text is the
function's own and starts as written text, so it is never null; each piece is text, a character, a number or a truth
value, which a `StringBuilder` writes exactly as `+` does, and `text = text + a + b` adds `a` and then `b` rather than
their sum; nothing reads the text inside the loop or from a lambda written in the function; and the loop is not inside a
`try`, where a `catch` could read the text half built. A `var` counts as a string when it is given written text, and a
loop's `var` takes the type of the items its collection is declared to hold - `List<string>`, `String[]`. The logic
lane's own pattern for the same `+=` is folded into this finding, so the line is reported once.

Taking the first item out of a list, or putting one in front of it, inside a loop is reported as well - `queue.pop(0)`,
`del queue[0]` or `history.insert(0, line)` in Python, `remove(0)` or `add(0, x)` on a Java `ArrayList`, `RemoveAt(0)` or
`Insert(0, x)` on a C# `List`. Each language's documentation says these move every other item one place, so doing one on
every pass makes the work grow with the passes times the length of the list, and a queue emptied from the front costs the
square of its length. Only a list the code shows moves its items is reported: a Java list only when every value it can
hold is made as an `ArrayList`, since a `LinkedList` takes from its front without moving anything, and never a deque, a
dictionary or a parameter nothing describes. A loop with a number of passes written into the code - `range(3)`, a list
written out in full, `i < 3` - does the moving a fixed number of times and is left alone, as is a loop over the same list,
which the check for a collection changed while looping covers, a loop that is over once it has taken one, and a list each
pass makes anew, such as `parts = row.split(",")`, since making it takes as long as moving its items. No change is offered: a `deque`, an `ArrayDeque` or a
`Queue` does not do everything a list does - a deque has no slices, an `ArrayDeque` holds no nulls, and neither an
`ArrayDeque` nor a `Queue` can be read by position - so the guide shows what to use, and whether it fits is left to
whoever knows the rest of the program. JavaScript's `shift()` is left out, since how long it takes is up to the engine rather than the language.

A Python list **sorted again on every pass of a loop** that never changes it is reported as well - `sorted(scores)`,
with or without its `key` and `reverse`, inside a loop that neither gives `scores` a new value, changes one of its
items, adds to it or takes from it, nor walks over it as its own variable. `sorted` makes a new list and sorts it each
time, so the loop sorts the same items into the same order on every pass, and the work grows with the passes times the
sort: *`sorted(scores, reverse=True)` sorts `scores` again on every pass of the loop that begins on line 2, though
nothing in the loop changes `scores` - the same sorted list, made again each time, so the work grows with the number of
passes times sorting `scores`.* A loop with a number of passes written into the code is left alone, as is a program with
a `sorted` of its own. No change is offered - where to keep the sorted list, and under what name, is for whoever knows
the program - and the guide shows the list sorted once before the loop. Over the 144 Python programs of the open-source
corpus and Python 3.13's own library, 1,093 files, read a file at a time, it reported nothing.

A Python function that **works out the same answers again and again** is reported too, and a JavaScript one at the top
of a CommonJS file: one at the top of its file, of one parameter, that calls itself twice or more and nothing else -
`return fib(n - 1) + fib(n - 2)` - and sets nothing but names of its own, so that it gives back the same answer for the
same number every time. It is called with 5, 10, 15, 20 and 25 from a copy of its file's definitions alone, as the
algorithm trials call one, each call counted - as it is, and again with each answer kept once it is worked out, by
`functools.cache` in Python and in a `Map` in JavaScript - and it is reported only when the kept answers were the same
and, at the largest number both finished, took a tenth of the calls or fewer: *Called with 5, 10, 15, 20 and 25, `fib`
was called 15, 177, 1,973, 21,891 and 242,785 times, counting the first call; kept with `@functools.cache`, 6, 11, 16,
21 and 26 times, and it gave back the same answers both ways: 5, 55, 610, 6765 and 75025.* An arrow function given to a
`const` - `const fib = (n) => ...` - is not tried, nor is a JavaScript function whose name cannot be given another
value, as its calls are counted through its name. Past 5,000,000 calls, or with a Python call still going after 2
seconds, a trial ends at the number before it. The guide shows `@functools.cache` on the line above `def`, with `import
functools`, or a `Map` the function looks in first; no change is made, as keeping a function's answers is right only for
a function whose answers never change, which whoever knows the program can say.

Within a session, **only what an edit could change is analysed again**. Axiom keeps what each function's analysis
found, filed under everything that analysis depends on: the function's own lines and where they are; every function it
can call - found by name, so a call through any object still counts, and by following its calls through what its module
imports, so a function imported under a name of its own counts too - and every function those can call; every line
outside a function in every file; and the list of every function, with what each declares global. After an edit, a
function is analysed again only if one of those changed, and the logic lane says how many were unchanged. The summaries
of what each function returns, and the checks across the whole program - threads, locks, text from outside, repeated
work - are always worked out afresh. The tests compare every result taken from the cache with a fresh analysis of the
same code.

The two checks run side by side. The only wait is that the expected output can be checked once the program builds.

## How much is checked

Python, Java and C# are checked most thoroughly.

| Language | Fix rules | Logic checks | Guides |
|---|---:|---:|---:|
| Python | 92 | 117 | 42 |
| Java | 67 | 104 | 53 |
| C# | 53 | 91 | 49 |
| C | 47 | 69 | 43 |
| C++ | 46 | 85 | 43 |
| JavaScript | 45 | 95 | 16 |
| Go | 39 | 67 | 18 |
| Scala | 7 | 68 | 28 |
| Kotlin | 64 | 60 | 135 |
| Swift | 61 | 53 | 107 |
| SQL | 33 | 44 | 48 |
| OCaml | 6 | 28 | 27 |
| Rust | 7 | 56 | 33 |
| Ruby | 14 | 78 | 26 |
| PHP | 17 | 74 | 18 |
| Lua | 12 | 66 | 25 |
| Perl | 14 | 71 | 26 |
| Dart | 16 | 63 | 23 |
| Fortran | 14 | 50 | 19 |
| PowerShell | 11 | 75 | 16 |
| Bash | 33 | 34 | 41 |
| Elixir | 15 | 38 | 29 |
| Erlang | 13 | 29 | 24 |
| F# | 17 | 42 | 34 |
| TypeScript | 49 | 96 | 26 |

A guide is the explanation, the reason it matters and the example shown for one kind of mistake. Every logic check has
one. Every compiler warning is reported too, rated as an error, warning or suggestion; a warning Axiom has no guide
for is explained as a warning, in the compiler's own words, rather than as a mistake it may not be.

A crash is read in twenty-five languages: Python, C#, Java, JavaScript, Go, C, C++, Rust, Swift, Ruby, PHP, PowerShell, Bash, Dart,
Elixir, Erlang, F#, Perl, Lua, OCaml, Fortran and SQL, each with its own stack-trace parser, and Scala and Kotlin, whose crash is the
JVM's stack trace, read as Java's is and placed at the first frame in the program's own code, and TypeScript, whose
crash is JavaScript's once its types are taken out, read as JavaScript's is. Anything else gets a generic reading of its
file and line.

### What each language gets

Not every language goes through every step. The table below is what `axiom --languages` prints, and it is worked out
from the code that does each step: each column asks that step, through the same test the step makes before it starts,
about a file of each of the language's kinds, and one of Axiom's own tests fails if this table and the code part. A cell
that names extensions covers files of those kinds alone; a project, a solution, an archive or a notebook - `.csproj`,
`.sln`, `.jar`, `.ipynb` - is a way in to a language's files, and is not asked about.

| Language | Built and run | Axiom's own form | Shown by running | Missing value followed back | What if nothing | Fix's effect | Read in parts |
|---|---|---|---|---|---|---|---|
| Python | yes | yes | .py | yes | yes | .py | .py |
| Java | yes | yes | yes | yes | yes | yes | yes |
| C | yes | yes | no | yes | yes | yes | no |
| C++ | yes | .cpp, .cc, .cxx | no | yes | yes | .cpp, .cc | no |
| C# | yes | yes | no | yes | yes | yes | no |
| JavaScript | yes | yes | yes | yes | yes | yes | no |
| Go | yes | yes | yes | yes | yes | yes | no |
| Scala | yes | no | no | yes | .scala | no | no |
| Kotlin | yes | yes | no | yes | no | no | no |
| Swift | yes | yes | no | no | no | no | no |
| OCaml | yes | no | no | yes | yes | no | no |
| Rust | yes | yes | yes | yes | yes | no | no |
| Ruby | yes | no | no | yes | yes | no | no |
| PHP | yes | yes | yes | yes | yes | no | no |
| Lua | yes | no | no | yes | yes | no | no |
| Perl | yes | no | no | yes | .pl | no | no |
| Dart | yes | no | no | yes | yes | no | no |
| Fortran | yes | no | no | no | no | no | no |
| PowerShell | yes | yes | yes | yes | yes | no | no |
| Bash | yes | yes | no | no | no | no | no |
| SQL | yes | no | no | no | no | no | no |
| Elixir | yes | no | no | yes | yes | no | no |
| Erlang | yes | no | no | yes | yes | no | no |
| F# | yes | no | no | yes | yes | no | no |
| TypeScript | yes | yes | yes | yes | yes | yes | no |
| HTML | no | no | no | no | no | no | no |
| CSS | no | no | no | no | no | no | no |
| SCSS | no | no | no | no | no | no | no |
| JSX | no | no | no | no | no | no | no |
| Vue | no | no | no | no | no | no | no |

- **Built and run** - the program is built where it has to be and run, and its crashes and what it printed are read;
  otherwise it is only read, as saved, and none of the steps that run it apply.
- **Axiom's own form** - read by its language's parser into Axiom's own form, where every value is followed, paths are
  searched for an input that breaks a line, and proofs are made. A program is read so only when every one of its files
  is of one of these languages - C and C++ together count as one.
- **Shown by running** - a failing input worked out by reading the code is run, to show the mistake happens. For
  JavaScript and TypeScript, only an input that leaves a value missing is run; for PowerShell, only a function that does
  nothing but work out values, and the same for PHP; for Rust, only a function that reaches no file, program or connection
  outside its own.
- **Missing value followed back** - after a crash on a missing value - None, null, nil, undefined - a second run follows
  it back to the line that gave it.
- **What if nothing** - the program is run again with a function of its own giving back nothing where it gave back a
  value, to say what it does with that; only for a program that ran to its end without an error, given no arguments,
  that opens no window and is no server.
- **Fix's effect** - what a fix changes in what the program does is worked out, by reading the file before and after it.
- **Read in parts** - a file too large to read whole on the computer checking it is read in parts, every line of it.

A step that needs a language's own tools - Python, a JDK, Go, Node.js, PowerShell, rustc, Kotlin, Swift - runs only where they are installed.

### The hundred languages it is being built towards

Axiom is being built to check a hundred languages as deeply as each other. The list is fixed as the TIOBE Index's of
December 2026, so it cannot change to suit what is done, and the order is Axiom's own. **It reads 25 of them today, and
follows every value through 14**: Python, Java, C, C++, C#, JavaScript, TypeScript, Go, PHP, PowerShell, Rust, Kotlin, Swift and Bash. A dialect is a language of its
own here - that OCaml is read says nothing of Caml, nor JavaScript of JScript - and no language counts as read because
its files can be opened, or a pattern matched in them.

| Group | Read today | Not read yet |
|---|---|---|
| 1 | Java, Python, JavaScript, TypeScript, C, C++, C#, Go, Rust, PHP, Kotlin, Swift, SQL, Bash, PowerShell | none |
| 2 | Ruby, Dart, Scala, Lua, Perl, Fortran, Elixir, Erlang, F#, OCaml | Objective-C, R, MATLAB, Julia, Solidity, COBOL, Assembly, Ada, Haskell, Groovy |
| 3 | none | all 25, from ABAP and PL/SQL to Structured Text |
| 4 | none | all 20, from Ladder Logic and Simulink to Caml |
| 5 | none | all 20, from ML and Q to Scratch |

`axiom --languages` names every one not read yet, and `axiom --languages --json` gives all hundred for a program to read:
each with how many of the rules and checks read it, and what each step in the table above does for it.

Some limits are part of how Axiom works:

- **Time.** Each run of a program is given the time chosen in **Settings**, under **Memory and time limits** - a minute unless chosen; Go and
  C# are built first, given six minutes, as Go's first build compiles its standard library - and is stopped when its
  time runs out. A server runs until it is stopped, so it is always stopped this way, and so is a program with a window
  unless it is let run until it is closed: what it did until then is checked, and what it would do when someone uses the
  window, or something connects, is not.
- **Libraries.** A check never downloads anything. Restoring the libraries a project names is off unless chosen, and
  covers `requirements.txt`, `package.json`, `go.mod` and `pubspec.yaml` - not a Ruby `Gemfile`, Rust's crates, C#'s
  NuGet packages, or Maven, Gradle and Composer projects. Any other library a project names that is not on this computer
  is said once, in a note, with where Axiom looked; opening the project in its IDE, or building it once with its
  build tool, downloads it.
- **Files.** The code is read for logic mistakes from at most 200 of a program's files: the file chosen and the files its
  code uses come first, and a note says how many were left out. Python's and JavaScript's own syntax checks look at the
  same files; the program still runs whole, and Java, C# and Go are built as their own tools build them. A C or C++ file
  is built as its Makefile or CMakeLists.txt builds it; without one, it is built with the other source files beside it
  only when its folder holds no more than 200 files and exactly one of them has a `main`, and otherwise on its own.
- **Size.** A file is read whole up to 64 MB, over a million lines of code; from 2 MB each of its logic checks has a
  time of its own, and the report names any that ran out of it. A Java or Python file too large to read whole on
  the computer it is checked on is read in parts instead, every line of it; a Java one larger than 64 MB is not built or
  run, and a Python one still is run. A file of another language larger than 64 MB is still built and run, but the logic checks do not read it and no fix is
  worked out in it, and a note says so. There is no limit on lines: what each size holds, how long checks of up to
  100,000 lines took, and how a file of 2.5 million lines read in parts went, is under How big a program can be, below.
- **Build files.** A Makefile or CMakeLists.txt is read, never run, so what it would only know by running something -
  `$(shell ...)`, `execute_process`, which CMake runs it, a package `find_package` looks for, a file a command writes while
  it builds - is not known: how the program ran names each, and a program whose files depend on one is built as if
  there were no build file. A program built from C and C++ files together is not built as one.
- **Reading the code.** The values are followed through the code by its own language's parser - Python's, javac's, Go's -
  run by the program's own tools; when that cannot run, a note says the code was checked against the logic patterns
  alone.

Each check is written to stay quiet when it is not sure, because a check that fires on correct code teaches people to
ignore it. The newest checks were run over large bodies of working code - Python's standard library, part of the JDK's
own library, npm, and Axiom itself - and each false alarm found there was fixed and kept as a test. So are
fifty-two correct programs written the way each language is really written - Python dataclasses, match statements
and threads; Java records, streams and executors; C# LINQ and pattern matching; JavaScript classes, prototypes and
async functions; C that manages its own memory; C++ templates, lambdas, RAII and overloaded operators; Go generics and
goroutines - and correct code written to look like the mistakes the patterns look for. Each must be read whole and draw
no error or warning, beside programs split into modules whose mistakes cross from one file to another and must be found
where the call is made.

### What one check runs

A check of a program does all of this, as far as its language allows - Python, Java and C# furthest:

1. **Builds and runs it** with its own compiler or interpreter - the time chosen in Settings for each run, a minute
   unless chosen - and reads everything they say: every error and warning, and a crash's stack trace.
2. **Works out a fix** for each of the first 12 errors and 20 warnings, from 747 fix rules across the languages; an error
   past the twelfth is listed without one.
3. **Reads the code for logic mistakes** with 1,489 logic checks, each written for one language or several - the table
   above counts each language's, and 77 read only a web page's HTML, CSS, SCSS, JSX or Vue - over at most 200 of the
   program's files, and says which of a Python, JavaScript or TypeScript program's own files use which.
4. **Follows every value through the code** with 56 analyses, for Python, Java, C#, JavaScript, TypeScript, Go, C, C++, PHP, PowerShell, Rust, Kotlin, Swift and Bash,
   each read by its own language's parser or a reader of Axiom's own, and recognises from the same reading which of 18 algorithms a function is written as,
   and from their names which pairs of functions are meant to undo each other; for Python and CommonJS JavaScript, it
   also plays out the program's imports from the file that is run, to find any that go round in a circle and stop it, or
   leave a name undefined; it finds functions written twice, and classes of 250 methods or more; and it works out
   how complex each function is. A Python `match` is read as the `if` and `elif` it does the work of, and a method a
   Python class defines inside an `if`, a `try` or a `with`, or in a class written inside it, is read as that class's.
5. **Proves its fixes**: up to 3 fixes a check - of an error, or of any finding when Axiom is told what the program
   should print - are each made in a copy of the program, which is built and run again; a fix is marked as verified only
   when the copy no longer fails that way, and prints what it should when that was given. Up to 5 fixes have what they
   change in the program's behaviour worked out by reading the code before and after them, and up to 3 have their file
   read again with them made, to find which of the other findings each removes.
6. **Tries what it predicted for real**, in Python, Java, Go, JavaScript, TypeScript, PHP, PowerShell and Rust: a crash the analyses predict is run with
   the values that should cause it - up to 6 runs, 10 seconds each, or 60 for Go and Rust, which build each run first, no more
   of them going at once than the computer has processors and each one's time counted from when it starts, and with
   more predicted than that, those in the functions to look at first are run and the check says how many were not - and a
   Python, Java or C# program that asks questions is given an answer for each way through it, up to 6 sets of answers,
   10 seconds each - a Java or C# one once it has built, and a sort, a reversal, a test of order, a search - for a
   value, or for the largest or smallest item - a prime test, a leap-year test, a factorial, a greatest common divisor,
   the Fibonacci numbers, a merge, a palindrome test, an average or a test of whether a number is even or odd recognised
   in a Python, JavaScript or Java program is called on lists, numbers, years or words of Axiom's own - and a pair named
   to undo each other is called one after the other, on words or numbers of Axiom's own.
7. **Searches for the change that fixes what it prints**, when it is told what that is: up to 400 small changes on the
   most suspicious lines, the 40 likeliest always tried, then more for up to 2 minutes, and never longer than 5.
8. **Runs the program's own tests**: unittest, pytest and doctest for Python, JUnit for Java, node:test for JavaScript
   and TypeScript, and a program that checks itself with assert or console.assert - a test that fails reported on the
   line it failed on, and tests in a file of their own that all pass measured with up to 24 small changes to the code
   they call, each made in a copy, none started once a minute has gone.
9. **Follows a crash back**, when the program stopped with an error in its own code: a Python program is run a second
   time recording what each variable held and what the conditions around the line read; a Java, Kotlin, Scala, JavaScript,
   TypeScript, C#, Go, Rust, PHP, Dart, Lua, Ruby, Elixir, Perl or C program that stopped on a missing value, or a PowerShell
   script that printed an error on $null, is copied and run again with a line printed wherever the value could have come
   from; and one of those languages that stopped - or, in PowerShell, printed its error - inside an if, an else or a
   while is copied and run once more, printing what each of those conditions read - beside the copies that prove the
   fixes, not after them.
10. **Runs again the failing inputs it kept**: for a Python program checked in the window while **Save analysis
    history** is on, each call a run showed failing as worked out is kept - the newest 20 for a program, in
    `failing-inputs.json` - and each later check of the program runs every one kept again, 10 seconds each, before its
    own runs. Each is said, under **Failing inputs kept from earlier checks**, to still stop with the error it was kept
    for, to stop with another, to run to its end - after which it is no longer kept - or not to have been run again, as
    the function or a parameter it was given is no longer in the file: *`average(values=[])`, kept since the check of 1
    December 2026, still stops with ZeroDivisionError: division by zero on line 8*. The command line keeps none, as it
    keeps no history.
11. **Asks what if a function gave back nothing**, for a program in Python, Java, Scala, C#, JavaScript, TypeScript, Go,
    Rust, C, C++, PHP, Dart, Lua, Ruby, Perl, PowerShell, Elixir, Erlang, F# or OCaml, run on its own with no arguments - not a notebook, a window, a
    server or a file of tests - that ends without an error. Each function or method whose own returns give back a value in
    one place and nothing in another - None, null, undefined, nil, undef, NULL, nullptr, $null or Java's `Optional.empty()`, or a
    `return` alone where the language makes that one of them - is tried, up to 6 of them in the order they are written,
    10 seconds each. A copy of the program is run as the program was, with what was typed in, and the first of the
    function's calls to give back a value gives back nothing instead; what that copy did is said under **What if a
    function gave back nothing**, and printed by the command line as `what if:`: *`find_member` gives back None on line
    5, `return None`. In a copy of the program in which its call on line 9, which gave back `{'name': 'Ada', 'age':
    36}`, gave back None instead, the program stopped on line 10 with TypeError: 'NoneType' object is not subscriptable -
    as it is, it runs to its end.* A copy that still runs to its end is said to, one that printed a warning of Perl's or
    PHP's or an error of PowerShell's and carried on is said to have done that, and a function none of whose calls gave
    back a value is said not to have been tried. Only the first such call is changed.

    In every language but Python the copy is built once and run again for each function - given 30 seconds to end as the
    program is, and each time after that 10 seconds or three times as long as that first run took, whichever is longer -
    and the program's lines are read rather than its running code, so a function is left out when one of its returns cannot be read for certain: it gives
    back more than one value, as a Go function that also returns an error does, gives them bit by bit, or ends on a block
    whose value Ruby, Perl, Rust or PowerShell gives back. A copy that does not build says nothing. In C the line of the
    call is not said, as a C program keeps no record of it that can be read while it runs. C++ is asked as C is, built by
    g++, for a function or a method that gives back a pointer - one written inside its class or after it as
    `Team::find`, with `const` or `noexcept` after its parameters, or a template's `T *` - and the line of its call is
    not said either. A C++ function with a lambda written in it is left out, as the lambda's returns are its own, and a
    file with a raw string in it, `R"(...)"`, or a number with a `'` between its digits, `1'000`, is read as having no
    functions, as C's way of telling code from text knows neither.

    Elixir has no `return`: a function gives back what its last expression gives. A function is tried when `nil` is
    written where one of its clauses ends - a clause on one line, `do: nil`, or the branch of an `if`, `unless`, `case`
    or `cond` a clause ends with - and something else where another ends; a `nil` it gives without one written, as an
    `if` with no `else` does, is not said to be one of its places. In the copy each of its clauses is renamed on its own
    line, and a function of the old name, put on the line the last clause ends on, passes what they give back through
    Axiom's own, so the first call to give back a value is the first as the program runs, whichever clause gave it. Its
    call's line is read from the stack as the function is entered; when a call the function made to itself as its last
    expression gave the value, Elixir has left no record of that call, and the line is not said. A function with a
    parameter given a default (`\\`), one an `@impl` names, and one with a clause written over more than one line before
    its body are left out. An error the copy printed names the program's own function, never the copy's renamed one:
    *`price` gives back nil on line 16, `:error -> nil`. In a copy of the program in which its call on line 25, which
    gave back `3`, gave back nil instead, the program stopped on line 25 with ArithmeticError: bad argument in
    arithmetic expression: nil * 2 - as it is, it runs to its end.*

    Erlang, F# and OCaml have no `return` either, and are asked the same way: the function is renamed in the copy, and one
    of its old name passes what it gives back through Axiom's own. What is read as nothing is a word written where the
    function ends, past the branches it ends with: in F# and OCaml `None`, and in Erlang, which has no one word for it,
    `undefined` - or `false`, `none` or `error` in a function that gives back a tuple in another place, as `error` beside
    `{ok, Value}` is, while `false` beside `true` is an answer and `error` beside `ok` says how something went. In F# a
    function of the script or of a module in it is tried; in OCaml, one whose `let` is at the very start of a line. Left
    out are, in Erlang, a function that asks its own name with `?FUNCTION_NAME` or is written twice for an `-ifdef`; in
    F#, one written `inline`, with its types after its name, with an `#if` or text between `"""` in it, and an active
    pattern; in OCaml, one with a labelled or an optional parameter, and every function of a file with text between `{|`
    and `|}`; and in both of those, one that gives back a function. OCaml does not keep a value's type as the program
    runs, so what a call gave back is said only to be `Some _`. A Fortran program is not asked.

### How big a program can be

There is no limit on lines. A file is read whole up to 64 MB (67,108,864 bytes); a larger one is data or a dump, as a
rule. How many lines 64 MB holds depends on how long they are: about 1.9 million lines of the open-source programs
Axiom's checks are tried on, which average 34.6 bytes a line; 2.5 million of the test programs written for them, at
26.7; and 1.3 million of Axiom's own C#, whose lines average 51.7.

A file of 2 MB or more is large. Each of its logic checks is given a time of its own - 60 seconds unless chosen in
Settings - and they run up to 4 at once, or half the computer's logical processors when that is fewer. A check still
reading when its time runs out is left unfinished and the report names it, so a mistake only it looks for is not taken
as looked for. Reading a large file again for its fixes - a fix tried in a copy, a fix compared with the code it
changes - waits until the check's own reading has finished and then takes turns, one reading at a time in the whole of
Axiom: on the 150,000-line Java benchmark, those readings held 7.6 GB at once beside the check's own. Every reading
still happens, only later.

A Java or Python file too large to read whole on the computer is read in parts, as *Reading a file in parts* says, below.
A file of another language larger than 64 MB is still built and run, but the logic checks do not read it and no fix is
worked out in it, and a note says so.

Beyond that, a check reads the code of at most 200 of a program's files. A fix is tried in a copy of the program's
folder, or of its source files alone when the folder holds more than 300 files or 50 MB. A folder is checked as at most
100 programs, 12 folders deep.

How long a whole check took on this computer, in seconds, for one file of each size - many small functions, then one
whose square is written with `^`, on one of the file's last few lines, which every check named. Each was the
Release build of `axiom`, given no expected output, with nothing else running:

| Lines | Python | Java | C# | JavaScript | C | C++ | Go |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 100 | 2.7 | 4.0 | 10.1 | 1.5 | - (1) | 7.2 | 2.9 |
| 1,000 | 3.1 | 4.5 | 8.4 | 1.8 | 6.2 | - (1) | 2.9 |
| 10,000 | 8.6 | 9.2 | 10.7 | 5.2 | 8.6 | 10.0 | 5.3 |
| 50,000 | 26.7 | 23.6 | 30.4 (2) | 18.5 | 18.1 | 22.1 | 15.5 |
| 100,000 | 47.6 | 13.2 (3) | 31.3 (2) (3) | 24.7 | 30.4 | 31.9 | 19.9 |

(1) Windows' Smart App Control would not let the built program start in three tries, so no whole check was timed.
(2) Windows would not let the built program start: the time is the build and the reading, without the run.
(3) 2.1 MB and 2.2 MB. These were timed when Axiom read no file of more than 2 MB, so the logic checks did not read them -
which is why Java's took less than at 50,000 lines - and the report said so in a note. Axiom now reads them, which was not
timed.

A C# program is built with `dotnet build` before it runs, which took 6 seconds of the 100-line program's check. Telling
Axiom what the program should print adds a run for each change the search for a fix tries.

### Reading a file in parts

A Java or Python file is read in parts when a whole reading of it would not fit in half the computer's memory, as
measured: a whole check of the 3,402,076-byte Java file of 150 seeded mistakes in `benchmarks/java-mega-150k` held 2,831
MB, 873 bytes of memory for each byte of the file. That puts the line at 18 MB on a computer of 32 GB and 2 MB on one of 4
GB, never above 64 MB. A whole check of 1,414,588 bytes of Python - functions and classes of Python 3.13's own library,
one after another - held 3,070 MB, 2,276 bytes for each byte, which puts Python's line at 7 MB on a computer of 32 GB and
1 MB on one of 4 GB; files of 693,014 and 2,856,699 bytes made the same way held less for each byte, 1,353 and 692. Both
lines can be chosen in Settings. What follows is how a Java file is read; *A Python file in parts*, below, says what is
different for Python.

The file is read once to find where to cut it - always between two members of a class, so no method is split, at about
20,000 lines a part and never more than 4 MB of code - and to outline its classes and their fields. Then each part is
written to a file of its own, after a line of Axiom's that declares the file's classes and fields, and is read by every
logic check and every analysis a small file is read by, and each finding is said at the file's own line. Each part's
findings are kept as the part ends, so a check that was stopped - or whose computer slept or restarted - goes on from the
parts it had finished, when the file is the same, unchanged, and is cut the same way by the same build of Axiom. With
what a finished part found, what it told the other parts is kept too - what its static methods give back and the calls
it makes to methods it does not hold, below - so the parts that call its methods are still read again for them, and a
check that went on finds what a check never stopped finds.

A call from one part to a static method written in another is followed in a second reading. As each part is read, the
analysis offers what each of its static methods gives back - always 0, never null, a text of four characters - when that
says more than the method's declared type does, and notes the calls it makes to methods it does not hold. No part is
given another's while the first reading goes on, as which parts end first changes with the pace. Then each part that
calls such a method is read again, given what it gives back, and only what the analyses find that the first reading
did not is added. A method is used across parts only when no other method of its class has its name and as many
parameters, none of its name takes a variable number of arguments, and its class is the one class of its name in the
file - which the reading that plans the parts notes as it goes, counting each method's parameters (a comma inside a
type's angle brackets or an annotation's parentheses is not between two) and keeping each class's methods only while
the class is open. So a call is never taken to run an overload it does not run, while overloads that take different
numbers of arguments are told apart, as they are when the file is read whole. For the same reason a part does not take
a call to run the method of its name that it holds when the file writes another with as many parameters: before
this, a part holding perBox(int), which gives back 0, took perBox("large") to run it and said its division divided by
zero, when perBox(String) in another part is the one it runs; read whole, nothing was said, and now nothing is in
parts either - a test holds both readings to that. The reading that plans the parts notes the methods that never come
back, too - whose last statement is a `throw` that always runs, with no `return` anywhere - so a part that calls one another
part holds, `if (count == 0) refuse("none");`, is not read as going on past the call with the 0. A part read
again offers what its own methods give back once more, now knowing what the methods it calls give back, and where that
says more than before, the parts that call those methods are read again in another round: a method that gives back
what a method in a third part gives back is known where it is called, after two rounds. Each round is given only what
the rounds before it worked out, so the pace does not change what is found. Not followed from one part to another, and
said so in the report: a method a subclass can replace (as when a file is read whole), a name written more than once
in its class with as many parameters, or with a variable number, and a chain of methods across parts longer than 4
rounds of reading again pass along - which the report says only when one was
left. Past 2,000,000 calls across parts, no part is read again, and the report says that too. Measured on 2026-12-26 with a file of
64,022 lines whose two static methods at the top - one always giving back null, one always 0 - are used at the bottom:
read whole, a null used and a division by zero were found; read in parts of 20,000 lines, neither was before this, and
both are now, on the same lines, the one part that calls them read again in 1 second. The 150,000-line and
1,500,000-line benchmarks call no static method of another part, so no part of either was read again: on v5.1 as of
that change, the same 61 and 536 findings as before, the 150,000-line file's still the same in every part as when it is
read whole. Later checks find more in both - 111 in the 150,000-line file on v5.1 as of 4b684ad, still with no part of
it read again.

Two logic checks say what no line of the file does: that no line ever adds anything to the set of places a search has
visited, and that none ever puts an answer into a memo. A part holds only some of the lines, so what one of them finds in
a part is held until every part has been read, and the file's other lines are then looked through, once for all of them,
for the names it turns on: the collection, and any function it is handed to. If a line of another part has one of those
names, outside a comment that takes up the end of a line, the finding is left out and the report counts it, as that line
may be the one that fills the collection. Before this, a search whose places were marked by a method in another part was
said to mark none. And where a finding counts - a result checked for null in 3 of the 4 places that keep it - a part counts
over its own lines, and the finding now says which lines those are.

What else the parts cannot show is said in the report as not followed: the call graph, criticality, the most relied-on
functions and functions written twice across the whole file. A finding's change is
compiled in a copy of the file, as any finding's is, when the file is 64 MB or less; in a larger file it is shown, but
not compiled, and a change that reaches past its part is left out. What a change does to what the program does, and
which other mistakes it takes away, are not worked out, and the report says so: each is found by reading the whole file
again with the change made, which needs the memory reading it in parts saves. A check of the 1,500,000-line file of
`benchmarks/java-monster-1500k` at standard depth, with the Release build, spent 569 of its 884 seconds on those
readings, and Axiom held up to 11,781 MB; without them the same check took 408 seconds and held up to 5,605 MB, and
found the same 536 things on the same lines. Most of what is left is the 25 string comparisons' changes, each compiled
in a copy of the whole file one after another - 10 to 26 seconds each, 363 in all - while every other part had been
read by 75 seconds.

The fix engine, which works out every candidate fix for the first findings in the report's order, has no reading of the
whole file when it is read in parts. So each part keeps its reading of the method round each of its findings - that
method and what is written inside it - and the check holds on to it for the findings that come first in the report's
order, as many as a deep check's fix engine examines, four times over for those it passes by; the rest are let go of.
The fix engine is given that method, and says what it examined as it does for a file read whole: the method, and what is
known of the names the line uses. The 150,000-line file of `benchmarks/java-mega-150k` was checked whole and in parts of
20,000 lines on 2026-12-26: the same 61 findings in the same order, every part of each the same but the file's path,
in 104 seconds whole and 28 seconds in parts.

#### A Python file in parts

A Python file is cut between two statements written directly in the file, or directly in a class - never inside a
function, a block, a bracket or a text, before an `else`, `except` or `finally`, or between a decorator and what it
decorates. A part is written with lines of the file round it, each as the file has it: the imports the file makes, and,
for a part that starts inside a class, the class's statement and the lines that give its names their values. Each part is
read by a run of its own of the program's Python, by every check a small file is read by. One of Axiom's own tests cuts
every file of the library of the Python it runs with this way, and holds each cut to the statements Python's own `ast`
module says the file has; another holds the logic checks to saying nothing of a part that they do not say of the whole
file.

A call to a function written in another part is followed as Java's static methods are, but by the function's name alone,
as Python tells functions apart: a function is followed only when the file gives its name to nothing else - no second
`def`, assignment, import or loop - and imports no module's every name with `*`. A function or a method of the class that
always raises ends the way that calls it, as a Java method that always throws does. What rests on no line of the file doing
something - a `main` never called, a name that nothing else spells - is held until every part has been read, as Java's
is, and left out when a line of another part has the name. A finding's change is compiled in a copy of the part it is in,
which a Python part can be alone, whatever the file's size, and the finding says of which lines it was a copy. A mistake
in how the file is written stops Python's reading of its part, not of the others.

Measured on 2026-12-28 with the Release build, on 80,007 lines (2,856,699 bytes) of functions and classes of Python
3.13's own library, one after another: read whole, 419 seconds, 308 of them compiling 237 changes in copies of the whole
file; in 4 parts of 20,000 lines, one at a time, 74 seconds. 433 findings are the same. 47 are made only of the whole file: 35
calls judged by a function written in another part, 10 functions written twice, which the report says are not looked for
across parts, a `main` never called and a result most other places check for `None`. 6 are made only in parts, each a
variable that hides one of Python's own functions, which a check says once of what it reads: of the file, or of a part.
Comparing the two showed 13 more made of the whole file that were wrong - a name in one function taken for the same name
in another - and the checks that made them were corrected; the figures here are from after that.

#### How many parts at once

How many parts are read at once is the pace chosen in Settings:

| Pace | Parts at once |
|---|---|
| Automatic | as many as fit in half the memory free when the check starts, once 1 GB or 15% of all the memory - whichever is more - is left for everything else; and no more than one fewer than the logical processors |
| Eco | one at a time: the least memory and processor time, and the longest |
| Balanced | as Automatic, but no more than half of one fewer than the logical processors |
| Performance | as Automatic, in three quarters of the free memory rather than half |
| Custom | the parts at once and the lines in a part chosen in Settings, whatever the memory |

What a part needs was measured with Axiom's Debug build, for parts of 20,000 lines of the billion-line file's workload
classes. One part at a time: 387 MB for Axiom - it finished within a .NET heap limit of 320 MB, and held 67 MB besides
its heap - and 331 MB for a run of Java's parser, which reads four parts at a time. Each part at once past the first:
107 MB for Axiom, and a quarter of a parser run. For Python, with the Release build and that library's functions: one part
at a time, 320 MB for Axiom, held within the least .NET heap limit it finished within, 192 MB, and 321 MB for a run of
Python's parser, which reads one part; each part at once past the first, 64 MB for Axiom, and a parser run. When not even one part of the chosen size fits in the memory free, the
parts are cut to a quarter of the lines, and the report says so, as a smaller part follows fewer of the calls between
its methods.

The memory free is read again before each run of parts starts, as the rest of the computer uses memory too, and other
programs start and end during a long reading. With every pace but Custom, when one more run - a run of Java's parser and
Axiom's share of the four parts it reads, 759 MB by the figures above - would not fit in what is free past the room left
for everything else, the next run waits for one of those going to finish reading its parts, however many the pace
allowed. Once two more would fit, one more run is allowed again, up to what the pace allowed, so memory free between the
two leaves the number where it is rather than moving it up and down with every small change. A run already going is never stopped, every part
is still read, and the report says when there were fewer runs at once, how few and how little memory was free.

A finding's change in a file of 64 MB or less is compiled in a copy of the whole file, and the findings of every part
share one count of how many of those compiles may run at once, worked out when the reading starts and said in the
report. It is no more than Java's compile server runs at once (half the logical processors, up to 4); no more than fit in
the heap the server's Java takes when given none, a quarter of the memory; and no more than fit in what is free past the
room left for everything else, at two compiles for each change - until the server has twice given the same answer as
javac run on its own, each change is compiled both ways - and the file's bytes and the copy's. javac 21.0.12 was
measured compiling the 1,500,000-line file of `benchmarks/java-monster-1500k`, 31,775,370 bytes, on 2026-12-26: it
finished within a heap of 768 MB and not within one of 512 MB, and held 959 MB at most - taken as 26 and 32 bytes for
each byte of the file. A run of parts gives its turn back once its parts are read and analysed, before what they
found is reported, so the next run starts while the changes compile. A part's findings are reported side by side -
those with a change within that count, those without one at once - and kept in the order found. All 25 of that file's string comparisons are in its first part.
Timed with the Release build on 2026-12-26, with Axiom's own window open beside it holding 5.6 GB: the build before this
change, which compiled the changes one after another, took 424 seconds with 9.3 GB free when it started (the 25
compiles, 385 s); with this change and 10.9 GB free, 2 at once, 289 seconds (the 25 compiles, 235 s, each 16 to 25
seconds rather than 14 to 22); with 8.3 GB free, 1 at a time and one run of parts at a time, 467 seconds. All three
found the same 536 things on the same lines, with the same changes. Giving a run's turn back before its findings are
reported was timed the same day, both builds reading one run of 4 parts at a time and compiling 4 changes at once, with
16 GB free: 257 seconds before, every other part reported by 238 s; 210 seconds after, every other part reported by 137
s while the first part's changes went on compiling to 191 s. Axiom held at most 2,803 MB before and 3,412 MB after,
and both found the same 536 things in the same order.

The copy a change is compiled in is made as one array of its bytes - the bytes counted first, each line written straight
in - where it used to be the lines joined into a text, that text again with its last line ending, its bytes, and its
bytes again after the byte order mark: five copies of a 31.8 MB file at once, for every change. A Java file's copy is
no longer turned back into a text and a million lines to look for C#'s and C's `#` lines, which Java has none of; and a
file read in parts is read whole once for all of its findings' changes, not once for each. Sampled with the Release
build on 2026-12-26 on the 1,500,000-line file, one run of 4 parts at a time: Axiom allocated 200,537 MB before and
170,433 MB after, read 36,664 MB from the disk before and 20,391 MB after, and paused for garbage collection for 54 s
before and 44 s after; its processor time was 386 s before and 349 s after. Both found the same 536 things, the same in
every field and in the same order.

The C-like logic checks read the copy of a file with its strings and comments blanked that every other check reads,
worked out once for each file, rather than each blanking the whole file again; and two checks that built a regular
expression from each function's names - one for its parameter, one for its own name - build it only when a line of the
function holds that name, and once for each name. Timed with the Release build on 2026-12-26, reading the 150,000-line
file of `benchmarks/java-mega-150k` in parts, the build before this change and the build with it run twice each, one
after the other: the logic checks took 36 and 35 seconds over its 8 parts before and 27 and 28 after, and Axiom used 69
and 69 seconds of processor time before and 60 and 63 after; the check took 33 to 34 seconds either way, as following
values through each part takes longer. Both found the same 111 things, every report the same, byte for byte.

Where a Java file's packages are named from - found by reading the file for its package line - is kept for each file with
the size and time last written it had, and found again only when either changes. Compiling one change asked for it
several times, and every time read the whole file: measured with allocation stacks on v5.1 as of 4b684ad, reading the
150,000-line file of `benchmarks/java-mega-150k` in parts, that was 7,228 MB of the 20,278 MB Axiom allocated. What
keeping it and compiling a type at a time (below) save together is measured below; keeping it was not timed alone.

For a Java file read in parts, that a copy with a finding's change compiles can be shown without compiling the whole copy.
The file as it is is compiled once, as a copy is, which gives every type's class files; then only the top-level type the
change is in is compiled against them - the package and imports kept, every other line left blank, so each line keeps its
number - before the change and after it. That stands for the whole copy only when the file as it is compiles with no
error; the type alone before the change gives class files the same, byte for byte, as the whole file did; the type alone
with the change compiles with no error; and what the type shows other types - its member classes, and the names, types,
flags, generic signatures, declared exceptions and constant values of all that is not private to it, read from its class
files - is the same after the change as before. The other types then compile against the changed type as they did, and
the changed type against the others' class files as it would against their source, which declares the same. Otherwise,
and for a file with a Unicode escape, an annotation processor, a module, warnings made errors, an annotation on what
other types can use, a record, or a type that does not begin and end on lines of its own, the whole copy is compiled as
before; and a copy that does not compile is always compiled whole, so the errors reported are the compiler's for the
whole copy. The first changes are compiled whole, both by javac kept running and by javac run on its own, until the two
have agreed often enough for the one kept running to be trusted; then the file as it is is compiled, and a change asked
about meanwhile waits for it rather than compiling a whole copy beside it on the same compiler. Before this, such
changes were compiled whole: on the 1,500,000-line file, 12 of its 75 changes, in three rounds of 15 to 27 seconds each
at 4 at once, while the other 63 took 23.6 seconds summed - the end of the check. Timed with the Release build on
2026-12-27, alternating the two builds and running each twice: 70.4 and 70.2 seconds waiting against 83.8 and 83.6
without, 4 changes compiled whole against 12, and the same 661 findings in all four, every field the same; its test
was run on GitHub's runners, as Smart App Control refused that test build on this computer. Before
that, letting javac kept running compile 8 at once rather than 4 on this computer's 16 logical processors gained
nothing - 82.9 and 89.1 seconds against 82.9 and 83.6 - as the memory free allowed 5, and the whole copies were still
compiled beside the file's own compile; it was left at 4. Measured on
2026-12-26 with javac 25.0.4 on the 1,500,000-line file of `benchmarks/java-monster-1500k`: compiling all of it took 10.5
seconds, and compiling one of its 311 top-level types alone against the others' class files 0.9 seconds, giving the same
class file byte for byte. Timed with the Release build on 2026-12-26 against v5.1 as of 4b684ad, with a file's package
line read once as well: the 1,500,000-line file took 111 seconds against 413, Axiom used 297 seconds of processor time
against 602 and allocated 108,559 MB against 296,561, and reporting its 661 findings took 302 seconds summed over them
against 1,494; the 150,000-line file read in parts took 29 and 30 seconds against 34 and 35 (run twice each), with 10,899
and 11,704 MB allocated against 19,009 and 19,149. Every report was the same, byte for byte, as before. The tests of
compiling a type at a time were run on GitHub's runners, as Smart App Control refused the test build with it on the
computer it was written on.

A report that explains every finding - the command line's JSON and a saved report - reads each file once for them all.
Each finding's steps quote the code on its line, and the file was read for each finding again, whole, to see by its hash
that it had not changed; and the history of checks, which knows a finding again by the code on its line, read the file
from the top as far as each finding's line, three times over for each finding - for the check's own record, for the
comparison with the last check, and for how many checks in a row found it. Sampled with `dotnet-trace` on the
1,500,000-line file of `benchmarks/java-monster-1500k` on v5.1 as of 3a173b1, after every stage of the check had ended,
those reads kept one processor busy for about 15 and 9 seconds; the process took about 120 seconds, its own profile 100.
A finding's code is now read with one pass over each file for all the findings of a record, keeping only the lines they
name, the same way as before - lines split where the file has a line ending, the code trimmed - so the fingerprints are
the ones the history kept before; a test makes them both ways and compares them, for a file with carriage returns alone,
a form feed and a line separator in a line, and a line past its end. How long the check takes with this change was not
measured on the computer it was written on, as Smart App Control refused the build with it; its tests are run on
GitHub's runners.

How many parts are read at once changes how long it takes. Measured with the Release build on 2026-12-26, for a quick
check of 2,502,850 lines (78 MB) of the billion-line file's workload classes - 126 parts of 20,000 lines - on a laptop
with a Ryzen 9 270 and 16 logical processors:

| Parts at once | Time | Axiom's processor time | Axiom's peak working set |
|---|---|---|---|
| 1 | 210 s | 168 s | 747 MB |
| 2 | 148 s | 182 s | 782 MB |
| 4 | 120 s | 211 s | 851 MB |
| 6 | 115 s | 207 s | 853 MB |
| 8 | 81 s | 271 s | 893 MB |
| 12 | 80 s | 358 s | 1,131 MB |

Java's parser runs as processes of its own, four parts to a run, so its memory and time are not in the last two
columns. On another computer the times will differ; the pace in Settings works out the parts at once from that
computer's memory and processors, not from these figures.

### Graphics cards

Axiom does all its work on the processor, and a graphics card would not make it faster. A graphics card is built to do
the same arithmetic on many values at once; profiling shows where a check's time goes, and none of it is work of that
kind. A check of the 1,500,000-line file of `benchmarks/java-monster-1500k` with `--profile`, at standard depth with the
Release build on v5.1 as of 3a173b1, on 2026-12-26, took 111 seconds and spent its time - each stage summed over the
parts that ran side by side - on:

| Stage | Time | What it is |
|---|---:|---|
| Logic checks | 335 s | patterns matched against the code's lines, a different one for each check |
| Reporting the findings | 302 s | mostly showing each fix compiles - javac, a program of its own - one type at a time where that stands for the whole file |
| Following values | 294 s | going from statement to statement, through each branch, with what each variable can hold |
| Java's parser | 69 s | a program of its own |
| Waiting for a turn to read parts | 67 s | at most 3 runs of parts are read at once, so the memory they hold stays inside the budget |
| Turning its trees into Axiom's form | 39 s | building Axiom's own form of each method, node by node |

Two of these are other programs, which Axiom cannot move onto a graphics card. The rest, sampled while Axiom's own
threads were busy - the same check run again under `dotnet-trace` with its sampling profiler - went 36% to following
values and walking Axiom's form of the code, 33% to matching regular expressions, 17% to the rest of the logic checks,
6% to reading Java's parser's output and 8% to everything else: work that branches at every step on what the code says
and goes from one object to the next, where a graphics card's way of working does not help. Nor was the processor the
limit: Axiom's own process used 297 seconds of processor time in the 111 seconds - the compiles and Java's parser,
programs of their own, are not counted in it - 17% of what the laptop's 16 logical processors could give. Its threads
were waiting four-fifths of the time they were sampled: for a turn to read parts, for Java's parser, for javac. This
laptop has two graphics processors, an NVIDIA GeForce RTX 5060 Laptop GPU and the AMD Radeon 780M built into its
processor, and Axiom uses neither. A version of any of these stages on a graphics card would have to give exactly the
findings the processor gives, checked against it, and be faster end to end, the copying to and from the card included;
nothing in these figures points to one that would. What is left to speed up is the waiting, not the arithmetic.

### On an older computer

Axiom is built with .NET 10. `publish-exe.ps1` makes a `win-x64` exe, for a 64-bit processor and a 64-bit Windows, and,
given `-Runtime win-x86`, a 32-bit exe for a 32-bit Windows, written to `publish-win-x86`. Of a 64-bit Intel or AMD
processor, .NET 10 asks only for what every one has, x86-64-v1 (`CMOV`, `CX8`, `SSE` and `SSE2`); it is .NET 11 that
asks for more
([Microsoft: minimum hardware requirements updated](https://learn.microsoft.com/dotnet/core/compatibility/jit/11/minimum-hardware-requirements)).
The versions of Windows .NET 10 supports are in its
[list](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md), which gives x64, x86 and Arm64 for
them all: Windows 11 26H1, 25H2 and 24H2; 23H2 only in the editions it marks E; and Windows 10 21H2 only in those it
marks E or IoT, and 1809 and 1607 only in those it marks E. Windows 10 22H2 is not on it, nor are Windows 7 and 8.1.
Microsoft supports .NET 10 until 14 November 2028, and its support for .NET 8, which Axiom was built with before, ended
on 10 November 2026 ([.NET support policy](https://dotnet.microsoft.com/platform/support/policy/dotnet-core)).

What a check needs was measured on this computer only - an AMD Ryzen 9 270, with 16 logical processors and 31 GB of
memory, on Windows 11 - with every processor, and with Windows letting the check use only 2 of them, which stands in
for a computer with two cores but not for a slower one. Other programs were running at the same time. The command line,
the window and the runs below were measured with Axiom built with .NET 8, before it moved to .NET 10; the exe was
measured with both. The window, and the exe's first two tables, were measured with the window Axiom had until version
6.6, drawn by WPF; the third table has the one drawn by Avalonia that took its place.

- **The command line**, `axiom`, held at most 98 MB to 182 MB (its peak working set) checking a file of 24 lines and
  Python programs of 5,413 and 10,213 lines, quick and standard, three times each, not counting the programs it ran. The
  10,213-line program's quick check took 10.6 s with every processor and 10.3 s with 2, the fastest of the three.
- **The window** held 201 MB (its working set) when a 5-line program's check ended, and 294 MB when the check of the
  10,213-line program, with its 600 findings, ended - 335 MB at most once every page had been drawn and the Project page
  scrolled to its end - as only the finding cards the page shows are built.
- **The runs of the failing inputs worked out** - up to 24 in a deep check - go no more at once than the computer has
  processors. In a deep check of a Java program with 30 functions that each divide by an array's length, Axiom and the
  compilers and runs it started held at most 283 MB together with 2 processors, taking 25.6 s, and 1,349 MB with all
  16, taking 6.2 s.
- **The exe** that `publish-exe.ps1` makes is not compressed unless it is given `-Compress`. A compressed exe is less
  than half the size, but the .NET code in it - Axiom's and .NET's own - is unpacked into memory as it starts, where
  from an exe that is not compressed it is read from the disk a part at a time, as each part is needed. From starting
  the exe to its first page being there, the middle of five tries with every processor and with 2, built with .NET 8:

  | The exe | Its size | Open in, every processor | Open in, 2 processors | Memory held, open |
  |---|---:|---:|---:|---:|
  | Compressed (`-Compress`) | 73.1 MB | 0.92 s | 0.95 s | 242 MB |
  | Not compressed | 163.8 MB | 0.72 s | 0.75 s | 131 MB |
  | Not compressed, with `-ReadyToRun` | 247.6 MB | 0.59 s | 0.60 s | 145 MB |

  `-ReadyToRun` compiles Axiom's code to machine code as the exe is built, so less of it is compiled as it runs.
  Compressed as well, it opened no sooner, in a run of its own - 1.19 s against 1.20 s without it with every processor,
  1.15 s against 0.96 s with 2 - and held 336 MB against 242 MB.

  Built with .NET 10, not compressed, each measured the same way later the same day, in turn with the .NET 8 exe not
  compressed above, which opened later than it had that morning - so the computer's other work moved these more than the builds differ:

  | The exe | Its size | Open in, every processor | Open in, 2 processors | Memory held, open |
  |---|---:|---:|---:|---:|
  | .NET 8, 64-bit | 163.8 MB | 0.88 s | 0.93 s | 130 MB |
  | .NET 10, 64-bit | 151.5 MB | 0.86 s | 0.97 s | 129 MB |
  | .NET 10, 32-bit (`-Runtime win-x86`) | 144.1 MB | 0.88 s | 0.93 s | 119 MB |

  The exe with the new window beside version 6.6.0's, on 2027-01-02, from starting each to its window being there, in
  turn, the middle of three tries with every processor - timed another way than the tables above, so not to be set
  beside them:

  | The exe | Its size | Open in | Memory held, open |
  |---|---:|---:|---:|
  | Version 6.6.0, 64-bit | 168.6 MB | 2.28 s | 135 MB |
  | The new window, 64-bit | 150.3 MB | 1.50 s | 157 MB |
  | The new window, 32-bit | 143.8 MB | 1.61 s | 133 MB |

  The first time each new exe was started it took longer, 7.1 s and 7.4 s.

How fast the computer is does not decide what the searches through each function find: their work is counted, not
timed, as *How the two checks work* says, so a slower computer finds the same, later. What is still timed is each run
of the program, the search for a fix and the program's own tests, as *What one check runs* says, and a run a slower
computer cannot finish in its time is stopped there.

Not measured: on an older or slower processor, with less memory than this computer has, from a hard disk rather than
this computer's solid-state one, on Windows 10, with an older graphics card, or on a 32-bit Windows - the 32-bit exe
was opened here, on this 64-bit Windows, which runs 32-bit programs too.

### Temporary files

What Axiom makes while it checks a program - copies with a fix made in them, what compilers write, what Java's and
Python's parsers print - goes in folders named `FixFinder-...` and `axiom-...` in the computer's temp folder, each deleted
by the step that made it. One is kept for longer: a large Java file is compiled whole once and kept until Axiom closes,
or four others have been, so each fix is compiled against it rather than with it. Until 2026-12-28 that one was never
deleted: on this computer 27 were left, 51 MB each, 1.4 GB in all. It is now deleted as Axiom closes, and anything left
by an Axiom that was ended in the middle of a check - closed from Task Manager, or by the computer going off - is
deleted by the next check once it is a day old and no Axiom still open holds it. Only folders named the way Axiom names
one used once are ever deleted: the parsers built once for every check, a notebook's script and pasted code stay.

`--profile` says the most those folders held at once while the check ran, looked at every 3 seconds, and what the
programs Axiom started - compilers, Java's parser, the program itself - read and wrote beside what Axiom did itself.
Windows counts files and what passes from one program to another together, so those are not disk use alone.

Two checks of the 1,500,000-line file of `benchmarks/java-monster-1500k`, 31.8 MB of Java, were measured on 2026-12-28
with the Release build at standard depth, the second with what the first had kept. The temp folder was watched from
outside Axiom as well, twice a second; 37 MB of files were in Axiom's folders there before the first:

| | First check | Second check |
|---|---:|---:|
| The check took | 118 s | 99 s |
| Most in the temp folder at once, as `--profile` said | 133 MB | 235 MB |
| Most in the temp folder at once, watched from outside | 158 MB | 271 MB |
| Read and written by Axiom itself | 1,055 MB and 311 MB | 1,024 MB and 311 MB |
| Read and written by the programs it started | 783 MB and 694 MB | 695 MB and 694 MB |

Both found the same 661 findings, line for line. The most held at once differs from one check to the next with which
compiles run side by side, each with a copy of the file, and `--profile`, looking less often, can miss the highest moment.
Nothing of either check was left in the temp folder once it ended. During the second, the disk lost 7.8 GB of free
space in one step, none of it in the temp folder: Windows' page file, which grows when the programs open ask for more
memory together than it has set aside, was 15.4 GB afterwards, with another program holding 10 GB of memory open. How big
it was before was not looked at.

### What Axiom keeps, and when it clears it

Some of what is in Axiom's data folder is there only to save doing it again. Each kind is kept for so long after it was last
used, and no more of it than its most; what was used longest ago goes first, and anything used in the last day stays:

| Folder | What | Kept unused for | At most |
|---|---|---:|---:|
| `build` | each program built, in a folder of its own | 14 days | 1 GB |
| `fix-checks` | what compiling each fix's copy said | 30 days | 256 MB, and 2,000 of them |
| `cache` | answers from searching online | 30 days | 64 MB |
| `parts` | what was found so far in a large file stopped part-way | 30 days | 512 MB |
| `Logs` | the window's logs | 30 days | 64 MB |

The clearing is done once each time Axiom is opened, as the first analysis starts, on a thread the computer runs last, and stops
after a minute. **Settings** says how much there is - **Cache size**, added up from the files as the page opens - and **Clear**
deletes all of it. The history, the settings, the keys, the files kept from before a fix, the pictures a page is compared with
and the benchmark runs are a person's own: none of them is ever cleared.

Until 2027-01-02 nothing cleared `build`. On the computer Axiom is made and tested on it held 31,404 folders and 30.9 GB, 22 GB
of it debug files of Microsoft's C++ compiler, whose second build of a program that crashed, with AddressSanitizer, is now
deleted as soon as it has run. Axiom's own tests now build in a folder of their own, deleted as they end.

**When the disk is nearly full**, a large file's parts are read one run at a time once less than a hundredth of the disk would be
left - never less than 200 MB, nor more than 1 GB - and when even the next run's files would not fit, the analysis pauses, says how
much room it needs, and goes on by itself once there is that much. What is found is the same either way. A compiler that stops for
want of room says nothing of the code, so a program it was building is reported as not built because the disk is full, and a fix it
was checking as not checked. An analysis no longer ends because its log or its place in a large file could not be written down.

### The tests Axiom itself passes

Axiom's own tests are in `FixFinder.Tests`, most of them run once for each program, mistake or language they are
given. Every push to `main`, and every run started by hand, runs them on GitHub's Windows runner in five jobs at once,
from `.github/workflows/tests.yml`. On commit 3fd5326 (run 46325290499) there were 2,684 test methods in 465 classes,
128,330 test cases in all, and every one of them passed:

| Job | Test cases | What it runs |
|---|---:|---|
| dotnet test | 128,330 | every test, with the compilers and interpreters the runner has, and the ones the workflow installs - JUnit and Lombok, pytest and plotly, TypeScript's compiler - the job took 55 minutes 30 seconds |
| Java 25 | 1,130 | the tests that build and run Java, again with Java 25 |
| Java 27 | 1,130 | the same with Java 27 |
| Scala | 85 | the Scala tests, with Scala 3.8.4 and 2.13.18 |
| OCaml | 94 | the OCaml tests, with OCaml 5 |

That is 130,769 test cases a run. Since commit 52d8512 the dotnet test job also installs Erlang/OTP 29.0.6 and Elixir
1.20.4, with erlef/setup-beam; before, the runner had neither, and the tests that run them passed over. On run
49023249599, of commit b09cf7c, all 87 of the Erlang and Elixir live tests passed: 85 ran a program, most taking 8 to 14
seconds, and the other 2 check that a program is not run. The job's 133,567 test cases all passed. On run 49159785857,
of commit 32f7148, its 135,852 test cases all passed, in a job of 53 minutes 15 seconds. By folder of
`FixFinder.Tests`, from the dotnet test job of commit 3fd5326:

| Folder | Test cases | Classes | What they test |
|---|---:|---:|---|
| `Robustness` | 109,538 | 6 | every program the other tests hold, tried on each check in ways it was not written for - below |
| `Logic` | 9,279 | 176 | the logic checks - each mistake in every language it is read in, its change, and correct code left alone - and every guide's example |
| `Parsing` | 3,938 | 11 | reading stack traces and compiler messages in every language, among them the output of real runs, captured |
| `Analysis` | 1,683 | 93 | following the values through the code |
| `LocalFixes` | 1,246 | 34 | the fix rules |
| `Execution` | 1,169 | 68 | finding compilers and interpreters, building and running programs, and running a program's own tests |
| `Checking` | 536 | 43 | whole checks of programs - coursework among them - and fixes run in copies |
| `Engine` | 484 | 8 | the command line, comparing one check with the last, and answering what a program asks for |
| `Sources` | 152 | 3 | searching GitHub and Stack Overflow, and reading a missing package or library out of an error |
| `Patching` | 100 | 7 | reading the changes search results hold and where they would go |
| `Teaching` | 79 | 6 | the ideas behind mistakes and each finding's own explanation - its steps, how to make it happen, what its message says - the mistakes that keep turning up, and the runner the tests run a mistake and its change with |
| `Reporting` | 39 | 3 | the report, as a page and as lines |
| `Ranking` | 30 | 2 | ranking search results |
| `Http` | 21 | 2 | fetching and keeping what was fetched |
| `Fingerprinting` | 21 | 1 | the search made from an error |
| `Security` | 9 | 1 | keeping the GitHub token |
| `Display` | 6 | 1 | fitting a window to its screen |

Most of the cases are the robustness tests, which take every program the other tests hold - the guides' examples, the
captured programs and the tests' own snippets - and try each check on it in ways it was not written for:

| Robustness class | Test cases | What each case asks |
|---|---:|---|
| `LogicCheckRobustnessTests` | 45,809 | each logic check, on code no one would write on purpose but anyone can paste, finishes, throws nothing, and points only at lines the file has |
| `HarmlessChangeTests` | 44,836 | each program read again after a change that leaves what it does as it was - Windows line endings, a byte-order mark, spaces at the ends of lines, blank lines after the end, a comment line above the first - draws the same findings on the same lines |
| `FixRuleRobustnessTests` | 10,161 | each fix rule, given an oddly shaped report - no place, line 0 or line 99,999, an empty file, a 100,000-character line - answers and throws nothing |
| `OwnChangeTests` | 3,812 | each change a logic check offers, made, leaves one fewer of that check's mistakes in the file, and no more of any other |
| `MaskingTests` | 2,881 | blanking a program's strings and comments, as the checks read it, keeps every line and its length, under every language's rules |
| `FindingShapeTests` | 2,039 | each finding names a line the file has, and its change takes away only lines the file has |

141 classes, named `...LiveTests`, hold 1,444 cases that build and run real programs with their own language's tools,
through Axiom or the part of it being tested, and check what came of it: the mistake named on its line, a fix proved
by a copy of the program that ran with it, a crash followed back to where its value came from, a mistake and its change
each doing what it was seen to. The other cases read code, run Axiom's parts on their own, or run a program without
the whole check.

On this computer the tests outside the live classes at that commit - 126,721 cases - ran in 22 minutes 50 seconds. The
few that fail here are tests whose built programs Windows' Smart App Control would not start, which a run on GitHub,
with no Smart App Control, passes.

## Benchmarks

A benchmark measures how accurately Axiom finds mistakes that are already known. Reporting something near a mistake
is not the same as finding it, so each finding is paired with a known mistake only by rules set down before the run,
and everything left over is counted apart.

**A dataset** is a folder with a `manifest.json`: the programs to check and the depth to check them at, an answer key
(a CSV of each known mistake's id, file, line, kind, severity and, where known, the code put there), and a family for
each kind of mistake. A family names the checks whose findings count as finding that kind - the answer key's "division
by zero" counts `analysis-division-by-zero` and nothing else - and how sure anyone can be of it: **Provable** (the
mistake happens on every run, such as a division by a zero), **ContractDependent** (it is a mistake only against what
the code is meant to do, such as a best score that starts at 0) or **Heuristic** (a pattern that is usually a mistake,
such as comparing two strings with `==` in Java). A kind of mistake no check looks for has a family with no checks, so
it can only be missed or found by place. A dataset can instead be **pairs** - each program wrong and corrected, the
first line that differs taken as its mistake - or **mutations**: correct programs changed one operator at a time, each
change kept only when the changed program prints something different or ends differently, which Axiom runs to see.

**A run** copies the programs into a folder of its own, never changing the dataset; the answer key and any corrected
versions are not copied, so nothing checked can read them. A file the manifest renames - the 150,000-line Java file
was downloaded as `Download AxiomMegaStressTest.java`, and Java needs a public class in a file of its own name - is
renamed in the copy and the rename is recorded as a setup step, not as a mistake. Before the run, the answer key is
checked against the programs: each mistake whose code it gives has to be on the line it gives, or the run says which
are not. Each program is then checked as any program is, with the depth and large-file budget given, searching nothing
online.

**Pairing.** A finding can be paired with a known mistake in the same file within the dataset's line tolerance (2
lines unless the manifest says otherwise). First, a finding alone on a mistake's own line, of a check its family
counts, is paired; the rest are paired so the total weight is the most it can be - the Hungarian method, on each group
of findings and mistakes that could be paired - where a check the family counts weighs more than one it does not, and a
nearer line more than a farther one. Each pairing is **Exact** (the family's check, on the line), **Nearby** (the
family's check, within the tolerance) or **PlaceOnly** (another check, at the place). A finding left over is a
**duplicate** when it is the family's check beside a mistake already paired; otherwise it takes the verdict a person
gave it in the manifest; otherwise it is a **false positive** on a dataset of programs known to be correct, and
**needs review** anywhere else, because the answer key may simply not list a real mistake it found.

**What is counted.** Recall is the share of known mistakes found - Exact or Nearby; finding by place only is counted
apart as a looser recall. Precision is worked out only over findings someone has decided about: paired findings and
reviewed or known-false findings, never those needing review; the least precision, which takes every finding needing
review to be wrong, is given beside it. F1 is worked out from those two. Also counted: how many were found on the exact
line, the mean distance in lines, and each of these by severity, by kind, by family class and by category. The fixes
are counted apart, never folded into one percentage: how many mistakes found came with a fix, and of what status, and -
for up to the number the manifest asks for - each fix applied in a copy that is checked again, to see whether the
finding went and what new findings came. The recommended actions are counted apart too: an action can group many
findings, so 7 actions for 52 findings is never 7 mistakes found; how many known mistakes the actions cover, how many
actions mix kinds and how many mistakes are split over more than one action are counted instead.

**Kept and compared.** A run is saved in Axiom's data folder, under `benchmarks`, as JSON - every finding, every
pairing and why, the computer, the toolchains, the depth, the budget, the time and the most memory Axiom's own process
held - and as a web page. It is compared with the last run of the same dataset with the same answer key: recall and
precision then and now, and which mistakes are found now that were not, and missed now that were found. A manifest can
set a **gate** - the least recall, the least precision, the most false positives, the most seconds, the most recall may
fall from the run before - and a run held to it fails when any is not met.

**Running one.** The **Benchmarks** page runs any dataset found beside Axiom, or any manifest chosen. From the command
line:

```
axiom --benchmark benchmarks/seeded-multi-language/manifest.json --gate
```

`--out` chooses where the results go, `--compare` names a run to compare with, `--depth` sets the depth and
`--dataset-root` says where a dataset kept outside the repository is, such as QuixBugs; `--progress` says what each
program's check is doing as it goes. The exit code is 1 when a gate was not met and 2 when the benchmark could not
run. On GitHub, the `benchmark` workflow runs chosen datasets by hand, held to their gates, and keeps the results; it
runs on no schedule. Given more than one resource profile - Automatic, Eco, Balanced, Performance - it runs each dataset
with each, every profile with a data folder of its own whose settings choose it, and with **in-parts** ticked every Java
file of 1 MB or more is read in parts, so the profiles pace its reading; then it compares every finding of each dataset
across the profiles - its file, line, rule, title, severity, confidence, whether a fix was offered and what checking the
fix showed - and fails if any profile found anything another did not. Findings that are the same but reported in another
order are said and do not fail it. The same is held on a small file by the test `EveryPaceFindsTheSameMistakesAtTheSameLines`.

**Not reading the answers.** A test, `NoCheckNamesADatasetOrHoldsItsSeededCode`, searches every file of Axiom's code
outside the benchmark code itself, leaving out comments, for each dataset file's name and each piece of seeded code of
24 characters or more that an answer key gives, and fails if it finds one: a mistake has to be found by reading the
code, as anyone's would be. Running a dataset also never changes its programs or its tests.

The datasets in `benchmarks`, each run on 2026-12-21 on a Windows 11 laptop unless its row gives another day:

| Dataset | What it is | Result |
|---|---|---|
| `seeded-multi-language` | 17 mistakes written into 5 short programs - Python, Java, JavaScript, C#, C - each line checked against the code; run on 2026-12-26 | 13 found (76.5%), all on their exact line - 11 before a test given back that is true for every value and a division of two whole-number parameters were found; no false positives; 8 came with a fix, and 6 of 6 fixes rechecked made their finding go with nothing new |
| `clean` | 5 correct programs in the same languages | no findings |
| `adversarial` | 3 correct programs written to look like common mistakes | no findings; the first run found one, a loop said it could run forever when its middle was worked out with `>>> 1`, which Axiom did not then reason about, and that is fixed |
| `mutation` | `clean`'s Python and JavaScript programs changed one operator at a time | 5 changes printed something different and were kept, 9 printed the same and were not used; 1 of the 5 found (20%) |
| `java-mega-150k` | the 150,000-line Java file with its 150 known mistakes, run on 2026-12-26 | 110 found (73.3%), each on its line: all 10 of each of the 11 kinds a check is named for - division by zero, an index past the end, a null used, text read as a number when it is not one, a total replaced each time, strings compared with `==`, a binary search's bounds, a value compared with itself, a whole-number division kept as a decimal, a string's `trim()` thrown away, and an `\|\|` always true; none of the 40 no check is named for - a negative array size, a wrong sort order, a nested loop's wrong index, a wrong minimum or maximum; 1 finding to review, a class too big, and no false positives; 30 came with a fix - the string comparisons, the divisions and the thrown-away `trim()`s; 108 s and 1,579 MB at standard depth, with the Release build on v5.1 as of 3a173b1 (113 s and 1,912 MB as of 4b684ad the same hour, with the same report byte for byte) - the code before 3996fc4 found 60 in 101 s and 1,619 MB earlier that day. The solver did 333,305 constraints of its 1,000,000, shared out equally among the 152 functions that could hold a mistake, and all were followed to the end; sharing costs 86,547 more than following each in turn, as a function its share stops is followed again from its start. On 2026-12-23 the first run found 60 (40%): 20 functions' searches used 92% of the solver's work and 5 functions were not followed. Working out a division of two known whole numbers, such as `(lo + hi) / 2`, found the binary searches' reads past the end (70 found); reading each statement of a line found the thrown-away `trim()`s, each on a line with other statements; working out a division of two written numbers found the whole-number divisions kept as decimals; and judging a `?:`'s test, and a test kept in a variable, found the values compared with themselves and the `\|\|`s always true - since 2026-12-26 said where the test is written, as one true for every value its names can have |
| `java-monster-1500k` | a 1,500,000-line Java file with 600 known mistakes, 25 of each of 24 kinds, kept compressed and unpacked for the run; run on 2026-12-26 | 350 found (58.3%), each on its line: all 25 of each of division by zero, a remainder by zero, an index past the end of an array, an index past the end of a list, a null used, text read as a number when it is not one, a total replaced each time, strings compared with `==`, a branch that can never run, a whole-number division kept as a decimal, a binary search's bounds, a boundary test always true, a string's result thrown away, and a variable given its own value; none of the other 250, of 10 kinds - 3 of them kinds a check is named for: a substring past the end of its text, a missing whole number unboxed, and an array copied past its end; 311 findings to review - each of its 311 classes of 250 methods or more, which the answer key does not list - and no false positives; 75 came with a fix - the string comparisons, the divisions and the thrown-away results; read in 75 parts, 111 s and 3,009 MB at standard depth, with the Release build on v5.1 as of 3a173b1 (413 s and 2,651 MB as of 4b684ad the same hour, with the same report byte for byte; run twice more each from other clones the same evening, alternating, 113 and 107 s with at most 2,405 and 2,781 MB held, against 427 and 416 s with 2,879 and 2,933 MB, all four with the same 661 findings - so the most held moves by some hundreds of MB from run to run, either way; 999 s and 12,850 MB on 2026-12-23, before reading a file in parts stopped reading it whole again for each fix). The code before 3996fc4 found 225 (37.5%) in 189 s and 2,548 MB earlier that day. Reporting the findings - where each finding's fix is shown to compile before it is shown - took 302 seconds summed over parts read side by side as of 3a173b1, against 1,494 as of 4b684ad, which compiled a copy of the whole file for each; since 3a173b1 only the type a change is in is compiled, when that stands for the whole copy |
| `java-behemoth-1b` | a 1,000,000,000-line Java file of 31,223,997,057 bytes with 100,000 known mistakes, 5,000 of each of 20 kinds, all in its first 3,300,025 lines; too large for the repository, so it is read from the folder `--dataset-root` names | the whole file not run as a benchmark yet. Its first 100 MB - those 3,300,025 lines, with every one of the 100,000 - was run on 2026-12-25 with a manifest of its own: 45,000 found (45%), each on its line: all 5,000 of each of division by zero, a remainder by zero, an index past the end, a null used, text read as a number when it is not one, a total replaced each time, an always-true test, a branch that can never run, and strings compared with `==`; none of the other 55,000, of 11 kinds; 1 finding to review, a class too big, and no false positives; 5,000 came with a fix, the string comparisons; read in 165 parts, not built or run as it is over 64 MB, 133 s and 1,524 MB at standard depth, with the Release build |
| `quixbugs-python` | QuixBugs' 40 Python programs, wrong and corrected; needs `--dataset-root` | not run as a benchmark yet; the fix engine's QuixBugs results are under How a fix is checked |

The small datasets' gates - `seeded-multi-language` at least 58% recall and no false positives, `clean` and
`adversarial` no false positives - are also held by the test suite on every run of the tests. The 4 mistakes
`seeded-multi-language` misses are Python's `exam_marks[len(exam_marks)]` and `found.upper()` on a value that can be `None`,
JavaScript's numbers joined as text, and C's loop past the end.

Not measured: whether a finding names the same expression or symbol as the known mistake (pairing goes by file, line
and check), mistakes that cross from one language into another, and real-world programs beyond QuixBugs.

## Searching online

**Search online** on a finding looks the error up on GitHub Issues and Stack Overflow, and in the official documentation
of its language - the Python documentation, Microsoft Learn for C#, F#, Visual C++ and .NET, and Oracle's documentation
of Java SE 25. Only the error's text is sent - never your code - and to the documentation only its name: the exception
type or the compiler's code. Nothing is sent until you press it.

The documentation is looked up by that name, never by the message, and what it says is shown only from a page that was
fetched and names that very error, as the page wrote it, with its link:

- a Python exception is its entry on the page of built-in exceptions, or on its module's page - `json.JSONDecodeError`
  on `json`'s - found by the id the page gives the entry;
- a C#, F# or Visual C++ code is found by Learn's own search, of which only Microsoft's documentation of those tools is
  taken - never its questions and answers, which are people's - and of a page about many codes, as Learn keeps most of
  C#'s newer ones, only the section the page's list of codes links that code to;
- a .NET exception is its own page in the .NET API reference - its summary and its remarks - taken only when the page's
  title names the type and its namespace;
- a Java exception is its class's page, found by the module the documentation's index of packages puts its package in -
  the documentation's description of the class, which says when it is thrown.

An exception from a library outside the language's own - `requests`, JUnit - is not in this documentation, and nothing is
said of it. A page of documentation has no votes, answers or state, so the ranker counts its resolution and authority in
full - the makers' own reference, not a question waiting for an answer - and does not mark it down as unanswered; and it
is shown when it names the error, though it shares none of the message's words, as it is about the error wherever it
happens. The code examples it gives are shown to read, as the page wrote them, and never offered as the fix.

Results are ranked by a fixed formula, written out in `CandidateRanker`: whether it names the same error type (0.30),
how much of the message it shares (0.22), whether the query is in the title (0.10), whether it was resolved (0.10),
votes (0.08, capped so one famous answer cannot drown a precise one), age (0.06), language (0.06) and whether a patch is
attached (0.08). A patch from GitHub is shown as the code it should end up as, never as a diff to paste.

Only results about this very error are shown, as `RelevanceCheck` decides: one that does not name the error's type or
code, is tagged only with other languages, or shares less than a quarter of the error's own distinctive words - half,
for a compiler message with no type or code to be named by - is somebody else's problem, and is left out; the window
says how many were. Each result shown says why it is - what in it matches the error. **Copy the fix** is offered only
for Axiom's own fix, a command that installs what is missing, or a patch that applies to the program's own files:
code from somebody else's answer is written for their program, so it is shown to read, marked as theirs, and never
offered as the fix.

Without a key, Stack Overflow allows 300 requests a day and GitHub 10 searches a minute. A GitHub token with **no
permissions selected** raises those limits; Axiom only reads public data, so do not give it more. Tokens are stored
encrypted with Windows DPAPI under your account - on Linux and macOS none is kept - and responses are cached as plain JSON under
`%LOCALAPPDATA%\Axiom\cache` for 24 hours: each successful text response, and a server's word that a page does not
exist - 404 Not Found or 410 Gone, which HTTP lets be kept without being told to - so a documentation page Axiom looks
up by its address and does not find is not asked for again at every check. A refusal, a rate limit or a server's error
is never kept. Settings shows what is stored where, and which languages this computer can run.

## From your editor

`axiom` runs the same check from a terminal or from any editor's task, and prints each finding as one line in the
format compilers use - so the findings land in the editor's own list of problems, and a click goes to the line. Nothing
has to be installed into the editor.

```
dotnet FixFinder.Cli/bin/Debug/net10.0/axiom.dll marks.py
dotnet FixFinder.Cli/bin/Debug/net10.0/axiom.dll Grades.java --expect "Average: 68"
```

| | |
|---|---|
| `--format msbuild` | The default. The format Visual Studio and Rider use, and the one VS Code's built-in `$msCompile` reads - checked against that matcher's pattern, copied from VS Code's source, in `CommandLineTests`. |
| `--format gcc` | `file:line:column: error: message`, for tools that expect gcc's form, Eclipse among them. A suggestion is a `note`, since gcc's form has no word for it. |
| `--format json` | Everything each finding says, for another program to use - with `fixEngine`, every fix considered, its exact changes and each stage that checked it, as the saved JSON report has them. |
| `--expect` | What the program should print, so a program that runs but gives the wrong answer is caught too. |
| `--html` | A file to save the whole report in as a web page as well, as **Save report…** saves it. |
| `--time-limit` | How many seconds each run is given, from 1 to 3600 - your Settings choice otherwise. |
| `--restore` | `never`, `ask` or `auto`: whether the libraries the project names that are not here are restored first - your Settings choice otherwise. With nobody at the terminal to answer, `ask` downloads nothing. |
| `--depth` | `quick`, `standard` or `deep`: how far the analysis goes, as the window's depths - the one last chosen on the Analyse page otherwise. `quick` reads the code without building or running it, and restores nothing - so a program whose compiler or interpreter is not here, or TypeScript whose Node.js does not strip types, is still read. |
| `--progress` | Says what the check is doing as it goes, on standard error - for a file read in parts, how many parts and lines are done and about how long is left at the speed so far - each part of the check at most once every 5 seconds, with the time since the check started. Takes no value. |
| `--profile` | Says where the check's time and memory went, on standard error as `profile:` lines: the time each stage took in all (building and running, reading the code - and inside it the logic checks, following values, and for a file read in parts each of its stages, from planning the parts to Java's parser and reporting findings - trying fixes, precise fixes), how many times it ran and its longest run; then what the check waited on - each stage's time with no other stage beside it, leaving out the stages it runs inside, the longest first, for those of 1% of the check or more: the check's critical path, time no other stage being faster would have taken off; then the processor time Axiom's own process used and its share of the computer's, how many times one of its threads waited for a lock another held, how many compiles of fixes' copies kept from earlier checks it used and how many it kept, the most memory it held (sampled twice a second), what it allocated, its garbage collections and their pauses, and what it read from and wrote to disk. Stages that ran side by side are each counted in full. The programs Axiom started - compilers, Java's parser, the program itself - are processes of their own and are not counted. Takes no value. |
| `--trace <file>` | Writes each stage's every start and end to the file as the check runs - one line each, never held in memory - as trace-event JSON, which [Perfetto](https://ui.perfetto.dev) and Chrome's about:tracing open, each part of a file read in parts on the thread it ran on. Also prints the `--profile` lines. |
| `--cold` | Compiles every fix's copy afresh: no compile kept from an earlier check of the same program is used, and none from this check is kept - as a first check would, for timing a check from cold. Takes no value. |
| `--fix-rules` | On its own, with no program: lists how many of Axiom's rules read each language and each kind of mistake, and each of the fix engine's own rules with what it answers - see [How a fix is checked](#how-a-fix-is-checked). |
| `--languages` | On its own, with no program: lists what Axiom does for each language it reads - built and run or only read, and which of its deeper steps each gets - worked out from the code that does each step; see [What each language gets](#what-each-language-gets). `--languages --json` gives [the hundred languages](#the-hundred-languages-it-is-being-built-towards) as JSON. |

At `standard` or `deep` it compiles and runs the program, exactly as the window does, and only ever the one named on its command line. Only
findings go to standard output; what it says about the run goes to standard error, so an editor never mistakes it for a
problem - among it, for each fix the fix engine checked, `fix status:`, `fix check:` (a line a stage), `fix assumes:` and
`other fix:` lines. It exits with 0 when nothing is wrong, 1 when there is at least one error - so a build step can stop on it - and
2 when the program could not be checked at all.

Output sent to a file or a pipe is UTF-8, so the symbols in its messages - the × in a size such as `1920×1080`, the → in a
health gain such as `84 → 100` - reach the file intact: `axiom page.html > findings.txt 2> notes.txt`, then read the files
as UTF-8. In a console window the text is written as Unicode, so the same symbols show as they should whatever the window's
code page is, and axiom does not change that code page.

**VS Code:** copy `Editors/vscode-tasks.json` into your project's `.vscode/tasks.json` and change the path to
`axiom.dll`. *Terminal → Run Task → Axiom: check this file* checks whatever file is open.

**Eclipse, Visual Studio, and anything else with external tools:** add `dotnet` as an external tool with the path to
`axiom.dll` and the current file as its arguments, choosing `--format gcc` where the tool reads gcc's form.

## Layout

| Project | |
|---|---|
| `FixFinder.Core` | Everything but the window. It refers to no window and no one system, so its tests run without a screen. |
| `FixFinder.Presentation` | What the window shows, without a window: the session that analyses programs and keeps their reports (`Session`), the contents of each page (`Pages`) and the rows of its lists (`Rows`). |
| `FixFinder.App` | The window, drawn with Avalonia: a view for each page in `Views`, the controls it draws itself in `Controls`, and its colours, styles and icons in `Theme`. |
| `FixFinder.Cli` | `axiom`, the same check from a terminal or an editor. All of it is `Core/Engine/CommandLine.cs`; this only hands it the console. |
| `FixFinder.Tests` | xUnit tests, in folders that mirror `FixFinder.Core`. |
| `FixFinder.App.Tests` | Tests that open the real window, drawn in memory, press what a person presses and read what it shows. |
| `TestTargets` | Small programs that crash, hang or print the wrong thing, to point Axiom at. |

Inside `FixFinder.Core`:

| Folder | |
|---|---|
| `Checking` | The two checks, the finding model, compiler diagnostics, and the guides in `Checking/Guides`. |
| `Logic` | The logic checks, and the search for the change that fixes the output. |
| `Analysis` | Following the values: the shared form (`Ir`), each language's reader (`Frontends`), the graph of the ways through a function (`Flow`), the values tracked (`Abstract`), the constraint solver (`Solver`), path-by-path execution and loop bounds (`Symbolic`), backward slices (`Slicing`), running a prediction for real with a line tracer (`Dynamic`), comparing a fix with the original (`Diffing`) and the checks (`Checks`), including what each language does when a program goes wrong (`Checks/Failures.cs`). |
| `LocalFixes/Rules` | The fix rules: one folder per language, one file per kind of mistake (`SyntaxRules`, `NameRules`, `TypeRules`, `ClassRules`, `CrashRules`, ...), and one helper class per language (`PythonCode`, `JavaCode`, `CSharpCode`, ...). |
| `Execution` | Finding toolchains, building and running programs - and, in `Execution/Libraries`, the libraries a Java program is built with and the running of its JUnit tests. |
| `Parsing` | The stack-trace parsers. |
| `Fingerprinting`, `Sources`, `Ranking`, `Http`, `Security` | Online search: the query, GitHub, Stack Overflow and the official documentation (`Sources/OfficialDocumentation`), ranking, caching and token storage. |
| `Patching` | Reading diffs from search results and working out where they would land in your code. |
| `Reporting` | The report as a web page, a PDF and JSON, and the recommended actions made from its findings. |
| `Teaching` | The ideas behind mistakes (`Concepts`), which finding is which (`ConceptMap`) and the habit that stops each (`Habits`); a finding's steps, how to make it happen and what its message says (`FurtherExplanation`); the kinds of mistake that keep turning up (`RecurringMistakes`); and the runner the tests run a mistake and its change with (`SnippetRunner`). |
| `Display` | The arithmetic of fitting a window to a screen and of scrolling a page, apart from the window so it can be tested. |

To add a check: a logic check goes in `Logic`, with a guide in `Checking/Guides` and cases in
`CodeReviewPatternTests`, including correct code it must leave alone. A fix rule goes in its language's folder under
`LocalFixes/Rules`, is listed in `LocalFixEngine.Rules`, and gets a guide and a test.

Each check then meets the tests in `FixFinder.Tests/Robustness`. Every program the tests hold - the guides' examples,
the captured programs and the tests' own snippets - is read again with Windows line endings, a byte-order
mark, a comment line at the top, tabs and the like, and must give the same findings. Each change a check offers is made
and the file read again: it must leave one fewer of that check's mistakes, and no more of any other.

The NuGet dependencies are `System.Security.Cryptography.ProtectedData`, for the token, `Microsoft.CodeAnalysis.CSharp`
(Roslyn), to read C#, and Avalonia, which draws the window. Avalonia's build tools report each build to its makers unless
`AVALONIA_TELEMETRY_OPTOUT` is set to 1; Axiom itself reports nothing.

## Build and run

```
dotnet build FixFinder.App\FixFinder.App.csproj
dotnet test  FixFinder.Tests\FixFinder.Tests.csproj
dotnet test  FixFinder.App.Tests\FixFinder.App.Tests.csproj
```

Run the build with `run-fixfinder.cmd`, or `dotnet FixFinder.App\bin\Debug\net10.0\AxiomApp.dll`. Tests that
need a compiler or runtime that is not installed skip themselves.

To make a single executable with .NET included:

```
powershell -ExecutionPolicy Bypass -File publish-exe.ps1
```

That writes `publish\Axiom.exe`. Add `-FrameworkDependent` for a much smaller exe that needs the .NET 10
runtime installed, `-Compress` for one less than half the size, for sharing, that holds more memory as it opens, and
`-ReadyToRun` for one that opens sooner from a larger exe - *On an older computer* has what each measured. Add
`-Runtime win-x86` for a 32-bit exe, for a 32-bit Windows, written to `publish-win-x86\Axiom.exe`, or
`-Runtime win-arm64` for Windows on an Arm processor, written to `publish-win-arm64\Axiom.exe`. It can be
kept anywhere: Axiom writes its logs in the `Logs` folder of its data folder, not beside itself.

On a machine with Windows Smart App Control, a newly built exe or DLL can be refused until Windows has seen it before,
even when it is signed. `run-fixfinder.cmd` starts the DLL through `dotnet.exe`, which Windows already trusts, and is the
dependable way in. Each project signs its Debug build - its DLL, and the launcher exe beside it - with `sign-for-wdac.ps1`
when a code-signing certificate is present, and does nothing when there is not one, as on CI.

On Linux or macOS, `./publish-unix.sh` makes the packages for the computer it runs on, or for the other processor of the
same system when it is named - `linux-x64`, `linux-arm64`, `osx-x64` or `osx-arm64` - with .NET included, in
`publish-<runtime>`.

### On Linux and macOS

| Package | For | Size | To open it |
|---|---|---:|---|
| `Axiom-linux-x64.deb`, `Axiom-linux-arm64.deb` | Debian, Ubuntu and what is made from them | 49 MB, 47 MB | `sudo apt install ./Axiom-linux-x64.deb`, then Axiom in the applications' menu |
| `Axiom-linux-x64.tar.gz`, `Axiom-linux-arm64.tar.gz` | any other Linux with a desktop and the GNU C library | 60 MB, 58 MB | unpack it anywhere and run `Axiom` inside it |
| `Axiom-osx-arm64.zip`, `Axiom-osx-x64.zip` | macOS, on Apple silicon and on Intel | 61 MB, 65 MB | unpack it and move `Axiom.app` to Applications |

macOS asks about `Axiom.app` the first time, as it is signed only by the computer that made it and not by an Apple
developer's account: open it once, then choose **Open Anyway** in System Settings, under Privacy & Security.

The `Packages` job of `tests.yml` makes each of these, and the exe for Windows on Arm, on a computer of the system and processor it
is for and opens what it made there, three times. On 2027-01-02 (run 53328507300) all five opened every time, as each system counts
memory:

| Package | Its window was there after: first time, then | It held |
|---|---:|---:|
| Windows on Arm | 2.2 s, 1.3 s | 150 to 151 MB |
| Linux, 64-bit Intel and AMD | 3.2 s, 1.5 s | 212 to 225 MB |
| Linux, Arm | 3.6 s, 1.3 s | 217 to 227 MB |
| macOS, Apple silicon | 6.5 s, 2.2 to 2.7 s | 189 to 194 MB |
| macOS, Intel | 11.9 s, 3.9 to 8.8 s | 105 to 106 MB |

The checks are the same, found and run with each system's own programs: gcc or clang, `python3`, the JDKs in
`/usr/lib/jvm` or `/Library/Java`, and what pyenv, uv, nvm and SDKMAN keep. What is different:

- A **PowerShell** script is not run, only read by a check of the code alone. Axiom reads the errors of Windows PowerShell 5.1, which only Windows has;
  PowerShell 7 words them differently.
- A **C or C++** program that crashes is built again with AddressSanitizer to say where, in place of Axiom's own crash report,
  which asks Windows.
- An **SQL** script runs in the SQLite the system has, so what it can use depends on that SQLite's version.
- On macOS, `bash` is Apple's own 3.2 unless a newer one is installed, and the changes Axiom offers for a script keep to what
  the Bash that ran it has.
- A **Swift** program that stops on macOS says what stopped it and not where, so the line comes from Axiom's own reading of the
  code, when that finds the mistake.
- On an Arm processor, as in a newer Mac, a **C or C++** program that divides a whole number by zero gets 0 and carries on.
- Searching online is done without a key: Axiom keeps one only where Windows can encrypt it.
- Changes to **C#** and **Go** programs are checked with `dotnet build` and `go build`, which takes longer than the way
  straight to the compiler used on Windows.
- When Axiom is closed in the middle of a run, a program it started is not always ended with it, as a Windows job does.

The logo is the picture in `FixFinder.App\Assets\logo-given.png`. `FixFinder.App\Assets\make-icon.py` sets it on a black
rounded tile at every icon size, shrinking it from that picture at each size's own scale - larger at the small sizes, so
they can still be made out - and the tile fills its whole square at every size, so on the desktop it is as big as the
icons beside it.

## Licence

MIT. See [LICENSE](LICENSE).
