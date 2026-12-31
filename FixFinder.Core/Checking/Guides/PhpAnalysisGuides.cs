using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// What following every value through a PHP program finds, and what PHP 8.4.29 was seen to do about each. Every example is a
/// whole program, and PhpLiveTests checks each one with php -l and runs it, and fails on anything PHP says.
/// </summary>
internal static class PhpAnalysisGuides
{
    private const string StopsThere = "Where nothing catches it, the program ends at this line, and nothing after it runs.";

    /// <summary>What PHP does past a warning: it was seen to go on with null as the value.</summary>
    private const string GoesOn = "PHP prints the warning and goes on, so nothing stops the wrong value from being used further down.";

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        GuideFor(["analysis-null-used"], "Using something that is null",
            "null is PHP's value for nothing here: what a function gives back when it finds nothing, and what a parameter written ?User may be given. On one way " +
            "through the code the value is still null when this line uses it.",
            "What happens depends on the use. Calling a method on null, or giving one of its properties a value, is an Error: \"Call to a member function name() on " +
            "null\". " + StopsThere + " Reading a property or an item of null only warns, and gives null in its place; foreach over null warns and goes round no times.",
            "Check for null before using it, with if ($user !== null) - or use ?-> to call or read only when there is something, and ?? to say what to use when there is not.",
            """
            <?php
            function find(array $names, string $wanted): ?string
            {
                foreach ($names as $name) {
                    if ($name === $wanted) {
                        return $name;
                    }
                }
                return null;
            }

            $found = find(["Ada", "Sam"], "Bob");
            echo $found === null ? "nobody" : strtoupper($found), "\n";
            """),

        GuideFor(["analysis-division-by-zero"], "Dividing by something that can be zero",
            "Nothing can be split into zero parts, so dividing by 0 has no answer, and neither does what is left over, which % gives. count() of an empty array is 0, " +
            "which is the usual way it happens. Axiom followed the values along one way through the code and found the number on the bottom of the division can be 0 by this line.",
            "PHP stops with the DivisionByZeroError \"Division by zero\", or for % \"Modulo by zero\" - for decimals as well as whole numbers. " + StopsThere,
            "Check the divisor first, and decide what the answer should be when it is 0 - null says plainly that there is none.",
            """
            <?php
            function average(array $marks): ?float
            {
                if (count($marks) === 0) {
                    return null;
                }
                return array_sum($marks) / count($marks);
            }

            var_dump(average([]));
            var_dump(average([70, 80]));
            """),

        GuideFor(["analysis-empty-collection"], "Asking for the largest of nothing",
            "max() and min() pick one of the values in an array, and array_rand() picks one of its keys, so there has to be at least one there to pick. On the way through the " +
            "code named here the array is empty.",
            "PHP stops with a ValueError, such as \"max(): Argument #1 ($value) must contain at least one element\". " + StopsThere,
            "Check that the array holds something first, and decide what the answer should be when it does not.",
            """
            <?php
            function best(array $marks): ?int
            {
                if ($marks === []) {
                    return null;
                }
                return max($marks);
            }

            echo best([]) ?? "no marks yet", "\n";
            echo best([70, 80]), "\n";
            """),

        GuideFor(["analysis-wrong-arguments"], "A call with too few arguments",
            "A function has to be given a value for each parameter it is written with, except those given a value to start from, as in $scale = 100. This call leaves out one it needs.",
            "PHP stops with an ArgumentCountError: \"Too few arguments to function ...\". The line it names is the function's own, not this call's. " + StopsThere,
            "Give the call a value for every parameter the function lists, in the same order - or give the parameter a value to start from, if it can be left out.",
            """
            <?php
            function area(int $width, int $height = 1): int
            {
                return $width * $height;
            }

            echo area(3, 4), "\n";
            echo area(3), "\n";
            """),

        GuideFor(["analysis-type-mismatch"], "A value of a type that is refused",
            "A type written before a parameter, or after the : of a function, is a promise PHP checks as the program runs. It turns a number into text, or text that is a number " +
            "into one, where it can; but an array, or null where the type has no ?, never becomes anything else.",
            "PHP stops with a TypeError that says which type was needed and which was given. " + StopsThere,
            "Give a value of the type that is asked for - or change the type, if this value should be allowed: ?int takes null as well.",
            """
            <?php
            function twice(?int $number): int
            {
                return ($number ?? 0) * 2;
            }

            echo twice(5), "\n";
            echo twice(null), "\n";
            """),

        GuideFor(["analysis-contract-broken"], "A call that breaks what the function checks for",
            "The function being called checks what it is given, and throws an exception for what it cannot work with. This call gives it a value that check turns away, every time.",
            "The function does none of its work, and the exception ends the program unless a try around the call catches it.",
            "Pass a value the function accepts - or, if this value should be allowed, change the check inside the function.",
            """
            <?php
            function share(int $total, int $people): float
            {
                if ($people <= 0) {
                    throw new InvalidArgumentException("there has to be someone to share with");
                }
                return $total / $people;
            }

            echo share(12, 4), "\n";
            """),

        GuideFor(["analysis-loop-never-ends"], "A loop that never ends",
            "A loop goes round until its condition is false. Nothing inside this one changes anything the condition checks, so if it is true once it stays true for ever.",
            "The program stays in this loop and never gets any further: run in a terminal, it looks frozen until it is closed with Ctrl+C.",
            "Change what the condition tests inside the loop, or leave the loop with break.",
            """
            <?php
            $left = 3;
            while ($left > 0) {
                echo $left, "\n";
                $left--;
            }
            """),

        GuideFor(["analysis-loop-can-get-stuck"], "A loop that can come back round with nothing changed",
            "A loop ends when its variables move far enough - $low and $high meeting, say. Here there is a situation where going round once leaves them exactly where they were, " +
            "so every time round after it is the same. Axiom made sure that situation fits everything the loop's own code always keeps true.",
            "The program hangs - often only for particular inputs, such as two items left in a binary search.",
            "Make every way through the loop move its variables closer to the end - one past the middle, rather than onto it.",
            """
            <?php
            function position(array $marks, int $wanted): ?int
            {
                $low = 0;
                $high = count($marks) - 1;
                while ($low <= $high) {
                    $middle = intdiv($low + $high, 2);
                    if ($marks[$middle] === $wanted) {
                        return $middle;
                    }
                    if ($marks[$middle] < $wanted) {
                        $low = $middle + 1;
                    } else {
                        $high = $middle - 1;
                    }
                }
                return null;
            }

            var_dump(position([60, 70, 80], 80));
            var_dump(position([60, 70, 80], 75));
            """),

        GuideFor(["analysis-loop-never-runs"], "A loop that never runs",
            "A loop checks its condition before its first pass. Here the condition is already false the very first time, so everything in the loop is skipped.",
            "Whatever the loop was meant to do - count, add up, search - never happens, and PHP says nothing about it.",
            "Check the value the loop starts from and the comparison: often < was meant for >, or the variable should start somewhere else.",
            """
            <?php
            for ($left = 3; $left > 0; $left--) {
                echo $left, "\n";
            }
            """),

        GuideFor(["analysis-recursion-never-ends"], "A function that never stops calling itself",
            "A function that calls itself - recursion - needs a stopping point: a way through it that returns without calling itself again. This one has none, so each call makes another.",
            "Each call takes some memory, and PHP stops the program when it has used all it is allowed, with the fatal error \"Allowed memory size of ... bytes exhausted\". Nothing can catch it.",
            "Give it a stopping point before the call, where it gives back an answer without calling itself, and make each call get closer to it.",
            """
            <?php
            function factorial(int $number): int
            {
                if ($number <= 1) {
                    return 1;
                }
                return $number * factorial($number - 1);
            }

            echo factorial(5), "\n";
            """),

        GuideFor(["analysis-always-true"], "A condition that is always true",
            "An if is meant to decide between two things. Axiom followed the values to this point and found the condition is true every time the program gets here, so it decides nothing.",
            "The check does nothing, and an else beside it never runs. It usually means the comparison is not quite the one that was meant.",
            "Check the comparison and which variable it tests - or take the check out, when what it says is already certain.",
            """
            <?php
            function result(int $mark): string
            {
                return $mark >= 50 ? "pass" : "fail";
            }

            echo result(40), "\n";
            """),

        GuideFor(["analysis-never-true"], "A condition that can never be true",
            "The code inside an if runs only when its condition is true, and a case only when its value is the one switched on. Axiom followed the values to this point and found that, however the " +
            "program gets here, this one is not.",
            "Whatever code that runs only when it is true was meant to handle is not handled, and PHP says nothing about it.",
            "Check the comparison and which variable it tests. A number cannot be above one value and below a smaller one at once: that is ||, not &&.",
            """
            <?php
            function inRange(int $mark): bool
            {
                if ($mark < 0 || $mark > 100) {
                    return false;
                }
                return true;
            }

            var_dump(inRange(120));
            """),

        GuideFor(["analysis-total-replaced-each-time"], "A total replaced each time round instead of added to",
            "A total starts at 0 and is meant to collect something from every time round a loop. Here the loop gives it a new value with = each time, without using the value it had, so each time " +
            "round throws the last one away.",
            "After the loop it holds only what the last time round gave - for 3, 4 and 5 it is 5, not 12 - and 0 when the loop never runs.",
            "Add to it each time round with +=, so every time round counts.",
            """
            <?php
            $total = 0;
            foreach ([3, 4, 5] as $price) {
                $total += $price;
            }
            echo $total, "\n";
            """),

        GuideFor(["analysis-flag-never-set"], "A flag a loop never sets",
            "A flag such as $found starts as false, and a loop is meant to set it when it finds what it looks for. Here nothing in the loop, or after it, sets it, so it is still false when the if " +
            "after the loop tests it.",
            "The test after the loop decides nothing: the program says it did not find what is there.",
            "Set the flag to true where the loop finds what it looks for - or ask in_array, which looks through the array itself.",
            """
            <?php
            $marks = [60, 70, 80];
            $found = false;
            foreach ($marks as $mark) {
                if ($mark === 70) {
                    $found = true;
                }
            }
            echo $found ? "present" : "missing", "\n";
            """),

        GuideFor(["analysis-count-out-of-step"], "A count left out of step",
            "A class keeps an array and a number saying how many it holds. One method changes both, but this one changes only one of them, so afterwards the number no longer says how many items there are.",
            "Whatever trusts the number - a size, a test for empty, a loop over that many items - is wrong after this method runs.",
            "Change both in every method that changes either - or keep no number of its own, and ask count() of the array.",
            """
            <?php
            class Pile
            {
                private array $items = [];

                public function push(string $item): void
                {
                    $this->items[] = $item;
                }

                public function size(): int
                {
                    return count($this->items);
                }
            }

            $pile = new Pile();
            $pile->push("a");
            echo $pile->size(), "\n";
            """),

        GuideFor(["analysis-inner-loop-shares-counter"], "An inner loop that counts with the outer loop's variable",
            "Two loops, one inside the other, are meant to count apart, but both use the same variable. The inner loop starts it again and leaves it wherever it stops, so the outer loop - or the lines " +
            "after the inner loop - goes on from the inner loop's value, not its own.",
            "The outer loop runs too few times, or never ends. In a loop over items, the lines after the inner loop read its last value in place of the item.",
            "Give the inner loop a variable of its own, and use it inside the inner loop.",
            """
            <?php
            $pairs = 0;
            for ($row = 0; $row < 3; $row++) {
                for ($seat = 0; $seat < 2; $seat++) {
                    $pairs++;
                }
            }
            echo $pairs, "\n";
            """),

        GuideFor(["analysis-overwritten-before-read"], "A value worked out and then lost",
            "A variable holds one value at a time, so giving it a new value throws the old one away. Here the variable is given a value and then, before any line reads it, given another - so the first is " +
            "never used. Most often the second line was meant for another variable.",
            "PHP says nothing: the program runs, but the work done for the first value is thrown away, and whatever was meant to happen with it does not.",
            "Use the first value before giving the variable another, give the second line a variable of its own, or take out the line whose value is never used.",
            """
            <?php
            function area(int $width, int $height): int
            {
                $area = $width * $height;
                return $area;
            }

            echo area(3, 4), "\n";
            """),

        GuideFor(["analysis-value-never-read"], "A value nothing reads",
            "A variable is only useful when something reads it. Here the variable is given a value, but no line after it reads it before the function ends, so the work done for it changes nothing the " +
            "function gives back or does. Most often the line that should use it names another variable.",
            "PHP says nothing: the program runs, but whatever the value was worked out for does not happen - a reduced price is worked out, and the full one given back.",
            "Use the value where it was meant to be used - give it back, show it, or pass it on - or take out the line when it is not needed.",
            """
            <?php
            function reduced(float $price): float
            {
                $reduced = $price * 0.9;
                return $reduced;
            }

            echo reduced(10.0), "\n";
            """),

        GuideFor(["analysis-parameter-ignored"], "A value passed in and never used",
            "A parameter holds the value the caller passes. Here the function gives the parameter a new value before any line reads the one it was passed, so whatever the caller passes is thrown away.",
            "Every caller gets the same answer whatever it passes. Often the line is a value for testing left in, or was meant for another variable.",
            "Take the line out, so the value passed is used. To give a value only when the caller passes none, write = and that value after the parameter's name in the function's first line.",
            """
            <?php
            function price(int $each, int $quantity = 1): int
            {
                return $each * $quantity;
            }

            echo price(4, 3), "\n";
            echo price(4), "\n";
            """),

        GuideFor(["analysis-parameter-change-lost"], "A change to a parameter that the caller never sees",
            "A parameter is the function's own variable, and holds a copy of what the caller passed - of an array too. Giving it a new value inside the function leaves the caller's variable as it was, so when " +
            "nothing in the function reads it afterwards, the change is lost as soon as the function ends.",
            "PHP says nothing, and the caller goes on with the value it had.",
            "Give the new value back from the function and assign it where the function is called - or write & before the parameter's name, which makes it the caller's own variable.",
            """
            <?php
            function withName(array $names, string $name): array
            {
                $names[] = $name;
                return $names;
            }

            $names = withName(["Ada"], "Sam");
            echo implode(", ", $names), "\n";
            """),

        GuideFor(["analysis-changed-before-refusing"], "Changing an object, then refusing the call",
            "This method changes one of the object's properties, and only afterwards checks whether the call was allowed, throwing an exception if not. The exception says the call was refused, but by then " +
            "the property has already been changed, and nothing puts it back.",
            "A program that catches the exception carries on with an object left half-changed - an amount already taken away - so what it does next works from a wrong value.",
            "Check first, then change: work the new value out in a variable, test it, and store it in the property only once the check has passed.",
            """
            <?php
            class Account
            {
                private int $balance = 10;

                public function withdraw(int $amount): int
                {
                    $remaining = $this->balance - $amount;
                    if ($remaining < 0) {
                        throw new InvalidArgumentException("not enough money");
                    }
                    $this->balance = $remaining;
                    return $this->balance;
                }
            }

            $account = new Account();
            echo $account->withdraw(4), "\n";
            """),

        GuideFor(["analysis-used-after-close"], "Using a file after it is closed",
            "A file opened with fopen can be read or written only until fclose. Every way to this line has already closed it.",
            "PHP stops with the TypeError \"supplied resource is not a valid stream resource\" - for fclose a second time too. " + StopsThere,
            "Do everything the file is needed for before closing it, or open it again.",
            """
            <?php
            $path = tempnam(sys_get_temp_dir(), "marks");
            file_put_contents($path, "70\n80\n");
            $file = fopen($path, "r");
            $first = fgets($file);
            $second = fgets($file);
            fclose($file);
            unlink($path);
            echo (int) $first + (int) $second, "\n";
            """),

        GuideFor(["analysis-sql-injection"], "SQL built from outside text",
            "A database reads the SQL it is given as instructions. Here text from outside the program is joined into those instructions, so if it holds SQL of its own, the database obeys that as well.",
            "With ' OR '1'='1 in it, a query for one person gives back every person. Other text can change or delete what the database holds, where the program is allowed to.",
            "Keep the SQL fixed: put a ? where the value goes, make the query with prepare, and give the value to execute. The database then never reads the value as SQL.",
            """
            <?php
            function peopleNamed(PDO $database, string $name): array
            {
                $statement = $database->prepare("SELECT * FROM people WHERE name = ?");
                $statement->execute([$name]);
                return $statement->fetchAll();
            }
            """),

        GuideFor(["analysis-command-injection"], "Running a command built from outside text",
            "exec, shell_exec, system, passthru, popen and backticks hand a line of text to the computer's shell, in which some characters - such as | - mean 'and now run another command'. Building the line " +
            "from text that comes from outside lets that text hold a command of its own.",
            "Whoever writes the text can run other programs, with everything this program is allowed to do.",
            "Put escapeshellarg() round the text, which puts it in quotes so the shell takes it as one argument - or use a function of PHP's own that does the work without a command.",
            """
            <?php
            $host = "localhost | more";
            $command = "ping " . escapeshellarg($host);
            echo $command, "\n";
            """),

        GuideFor(["analysis-code-injection"], "Running outside text as PHP",
            "eval takes text and runs it as PHP. Here the text comes from outside the program, so whatever PHP it holds runs as if it were part of the program.",
            "It can do anything the program can: read files, change them, delete them.",
            "Compare the text with the answers the program knows, as a match does, and never run the text itself.",
            """
            <?php
            function answer(string $sign, int $first, int $second): ?int
            {
                return match ($sign) {
                    "+" => $first + $second,
                    "-" => $first - $second,
                    default => null,
                };
            }

            var_dump(answer("+", 2, 3));
            """),

        GuideFor(["analysis-page-injection"], "Outside text printed into a page",
            "What a PHP page prints is HTML, and the browser reads it as that. Here text the page was sent - in its address, by a form or in a cookie - is printed as it came, so any HTML in it becomes part of the page.",
            "Someone can send another person a link with a <script> in it, and when that person opens it the script runs in their browser as if the page had written it: it can read the page and act as them on it.",
            "Put htmlspecialchars() round the text where it is printed: it writes < as &lt;, so the browser shows it and starts no tag.",
            """
            <?php
            $name = $_GET["name"] ?? "visitor";
            echo "<p>Hello ", htmlspecialchars($name), "</p>\n";
            """),

        GuideFor(["analysis-caller-unchecked"], "A result most places check for null, not checked here",
            "Most places that call this function check whether it gave back null before using what it gave. Axiom counted them - the finding says how many - and this place uses the result without that check.",
            "When the function does give back null, a method called on it here is an Error that stops the program, and a property read from it warns and gives null - in a case the rest of the program knew could happen. " + GoesOn,
            "Check the result here too, as the other places that call it do, and decide what this place should do when there is nothing.",
            """
            <?php
            function nameOf(int $number): ?string
            {
                return $number === 7 ? "Sam" : null;
            }

            $name = nameOf(8);
            if ($name === null) {
                echo "nobody\n";
            } else {
                echo strtoupper($name), "\n";
            }
            """),
    ];
}
