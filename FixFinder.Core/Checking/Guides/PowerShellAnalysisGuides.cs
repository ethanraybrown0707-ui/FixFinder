using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>What following every value through a PowerShell script finds, and what Windows PowerShell 5.1 was seen to do about each.</summary>
internal static class PowerShellAnalysisGuides
{
    /// <summary>What an error does to a script: it was seen to skip only the statement it is in, unless something stops the script there.</summary>
    private const string GoesOn =
        "PowerShell prints the error, skips the rest of that one statement and goes on with the next line - so the script carries on without what the line was " +
        "for. Inside a try, or after $ErrorActionPreference = 'Stop', it stops there instead.";

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        GuideFor(["analysis-null-used"], "Calling a method on something that is $null",
            "$null means there is nothing here - it is what a variable holds before it is given anything, and what a search that finds nothing gives back. " +
            "PowerShell lets a property of $null be read, and gives $null for it, but $null has no methods to call and no items to take. On one way through " +
            "the script the value is still $null when this line uses it.",
            "The error is \"You cannot call a method on a null-valued expression.\", or \"Cannot index into a null array.\" for an item. " + GoesOn,
            "Check for $null before using it - with $null on the left, as in if ($null -ne ...) - or make sure every way through the script gives it a value.",
            """
            $names = @{ 7 = 'Sam' }
            $found = $names[8]
            if ($null -ne $found) {
                Write-Output $found.ToUpper()
            }
            """),

        GuideFor(["analysis-division-by-zero"], "Dividing by something that can be zero",
            "Nothing can be split into zero parts, so PowerShell has no answer for a whole number divided by 0. $null counts as 0 here, and so does the Count of " +
            "something empty. Axiom followed the values along one way through the script and found the number on the bottom of the division can be 0 by this line.",
            "The error is \"Attempted to divide by zero.\" " + GoesOn + " When either number is a Double, such as 1.0, there is no error: the answer is infinity, or NaN.",
            "Check the divisor first, and decide what the answer should be when it is 0.",
            """
            $marks = @()
            $average = 0
            if ($marks.Count -gt 0) {
                $average = ($marks | Measure-Object -Sum).Sum / $marks.Count
            }
            Write-Output $average
            """),

        GuideFor(["analysis-fixed-size-array"], "Adding to an array, whose size cannot change",
            "@( ) makes an array, and an array keeps the number of places it was made with. It has the methods Add, Remove, RemoveAt and Insert, because every .NET " +
            "collection does, but on an array each of them only gives an error.",
            "The error is \"Collection was of a fixed size.\", and the array stays as it was. " + GoesOn,
            "Join an item on with +=, which makes a new array with one more place - or start with a list, whose size can change: [System.Collections.ArrayList]@() or " +
            "[System.Collections.Generic.List[object]]::new().",
            """
            $names = @('Ana')
            $names += 'Bo'
            Write-Output $names.Count
            """),

        GuideFor(["analysis-changed-while-looping"], "A collection changed while foreach goes through it",
            "foreach goes through a collection one item at a time, and a hashtable, a list, a queue or a stack notices when it has been changed since the loop " +
            "began. Giving a hashtable's own key a new value counts as a change, and so does changing it while going through its Keys or its Values.",
            "At the next item the error is \"Collection was modified; enumeration operation may not execute.\", and the loop ends there, with the items after it never reached.",
            "Loop over a copy, made by putting what is gone through in @( ), so the loop has its own list of what to visit.",
            """
            $stock = @{ apples = 3; pears = 0 }
            foreach ($fruit in @($stock.Keys)) {
                if ($stock[$fruit] -eq 0) {
                    $stock.Remove($fruit)
                }
            }
            Write-Output $stock.Count
            """),

        GuideFor(["analysis-index-out-of-range"], "Giving a value to a position that does not exist",
            "An array's positions start at 0, so one of 3 items has positions 0, 1 and 2. Reading a position past the end gives $null with no error, but giving " +
            "one a value fails: an array cannot grow, so there is nowhere to put it.",
            "The error is \"Index was outside the bounds of the array.\" - or, for a list, \"Index was out of range.\" - and nothing is stored. " + GoesOn,
            "Keep the position below the Count, or add a new item with += instead.",
            """
            $totals = @(0, 0, 0)
            for ($i = 0; $i -lt $totals.Count; $i++) {
                $totals[$i] = $i * 2
            }
            Write-Output $totals
            """),

        GuideFor(["analysis-empty-collection"], "Taking an item from something empty",
            "Dequeue takes the first item out of a queue and Pop the last out of a stack, and there has to be one there to take. On the way through the script named " +
            "here, there is nothing in it when the line runs.",
            "The error is \"Queue empty.\", or \"Stack empty.\", and nothing is given back. " + GoesOn,
            "Check that its Count is more than 0 first.",
            """
            $waiting = New-Object System.Collections.Queue
            $waiting.Enqueue('Ana')
            while ($waiting.Count -gt 0) {
                Write-Output $waiting.Dequeue()
            }
            """),

        GuideFor(["analysis-contract-broken"], "A call that breaks what the function checks for",
            "Some functions refuse what they cannot work with: with a throw at the start, or with [ValidateRange()] or [Parameter(Mandatory)] on a parameter, which " +
            "make PowerShell check the value before any of the function runs. This call gives the function something it refuses, so the error is certain.",
            "The function does none of its work. An argument PowerShell itself refuses is an error printed as the call is made, and a throw stops the script unless a try catches it.",
            "Give the function a value it accepts, or check the value before calling it.",
            """
            function Get-Root {
                param([ValidateRange(0, 100)][int]$Number)
                return [math]::Sqrt($Number)
            }
            Write-Output (Get-Root 9)
            """),

        GuideFor(["analysis-loop-never-ends"], "A loop that never ends",
            "A loop keeps going until its condition becomes false. Nothing inside this loop changes anything the condition checks, so if the condition is true once, it " +
            "stays true for ever.",
            "The script stops at this loop and never gets any further, until it is closed.",
            "Change what the condition checks inside the loop, or leave the loop with break.",
            """
            $tries = 0
            while ($tries -lt 3) {
                Write-Output $tries
                $tries++
            }
            """),

        GuideFor(["analysis-loop-never-runs"], "A loop that never runs",
            "A loop checks its condition before its first pass. Here the condition is already false the very first time, so everything in the loop is skipped.",
            "Whatever the loop was meant to do - count, add up, search - never happens, and PowerShell says nothing about it.",
            "Check the value the loop starts from and the comparison: often -lt was meant for -gt, or the variable should start somewhere else.",
            """
            $left = 3
            while ($left -gt 0) {
                $left--
            }
            Write-Output $left
            """),

        GuideFor(["analysis-loop-can-get-stuck"], "A loop that can come back round with nothing changed",
            "A loop ends when its variables move far enough - low and high meeting, say. Here there is a situation where going round once leaves them exactly where they " +
            "were, so every time round after it is the same. [int] is often why: it rounds to the nearest whole number rather than down, so half of 11 is 6.",
            "The script hangs, often only for some values, so it can work for a long time before it does.",
            "Make every way through the loop move its variables closer to the end, and halve with [math]::Floor(), which always rounds down.",
            """
            $low = 0
            $high = 9
            while ($low -lt $high) {
                $middle = [int][math]::Floor(($low + $high) / 2)
                if ($middle -lt 6) {
                    $low = $middle + 1
                } else {
                    $high = $middle
                }
            }
            Write-Output $low
            """),

        GuideFor(["analysis-always-true"], "A condition that is always true",
            "An if decides between two things. Axiom followed the values to this point and found that the condition is true every time the script gets here, so it decides nothing.",
            "The check does nothing, and an else beside it never runs. It usually means the comparison is not quite the one that was meant.",
            "Check the comparison and which variable it looks at - or take the check out, when what it says is already certain.",
            """
            $mark = Get-Random -Maximum 100
            if ($mark -ge 50) {
                Write-Output 'pass'
            } else {
                Write-Output 'fail'
            }
            """),

        GuideFor(["analysis-never-true"], "A condition that can never be true",
            "An if runs its block only when its condition is true. Axiom followed the values to this point and found that the condition is false however the script gets here, so a block that runs only when it is true never runs.",
            "Whatever such a block was meant to handle is not handled, and PowerShell says nothing about it.",
            "Check the comparison and which variable it looks at. A number cannot be above one value and below a smaller one at once: that is -or, not -and.",
            """
            $mark = Get-Random -Maximum 200
            if ($mark -gt 100 -or $mark -lt 0) {
                Write-Output 'out of range'
            }
            """),

        GuideFor(["analysis-used-after-close"], "Using a file after it is closed",
            "A file opened with a StreamReader or a StreamWriter can be read or written only until Close or Dispose. Every way to this line has already closed it.",
            "The error is \"Cannot read from a closed TextReader.\", or \"Cannot write to a closed TextWriter.\" " + GoesOn,
            "Do everything the file is needed for before closing it, or open it again.",
            """
            $path = [System.IO.Path]::GetTempFileName()
            Set-Content -Path $path -Value 'first'
            $reader = New-Object System.IO.StreamReader $path
            $line = $reader.ReadLine()
            $reader.Close()
            Remove-Item -Path $path
            Write-Output $line
            """),

        GuideFor(["analysis-resource-not-closed"], "A file that is never closed",
            "A StreamReader or a StreamWriter keeps its file open until something closes it. On this way out nothing does: a return, or an error, leaves before the line that closes it, or there is no such line.",
            "The file stays open, so other programs - and later lines of this script - may be refused it. A StreamWriter keeps what it is given in memory until it is closed or flushed, so the last of what was written may never reach the file.",
            "Close it in a finally block, which runs however the try is left.",
            """
            $path = [System.IO.Path]::GetTempFileName()
            $writer = New-Object System.IO.StreamWriter $path
            try {
                $writer.WriteLine('kept')
            } finally {
                $writer.Close()
            }
            Write-Output (Get-Content -Path $path)
            Remove-Item -Path $path
            """),

        GuideFor(["analysis-not-a-number"], "Converting text that is not a number",
            "[int] and [double] turn text into a number, and PowerShell is generous about it: '42', ' 42 ' and '1,000' all work, and '' becomes 0. The text here has no digits in it at all, so there is no number to make of it.",
            "The error is \"Cannot convert value\", with the text and the type it was to become. " + GoesOn,
            "Convert text that holds digits, and check what was typed or read before converting it: -match '^\\d+$' is true of text that is all digits.",
            """
            $typed = '42'
            if ($typed -match '^\d+$') {
                Write-Output ([int]$typed + 1)
            }
            """),

        GuideFor(["analysis-code-injection"], "Running what someone typed as PowerShell",
            "Invoke-Expression takes text and runs it as PowerShell. Here the text holds what the person at the keyboard typed, so a ; and a command after it runs as well, as if it were part of the script.",
            "Anything typed runs, with everything the person running the script is allowed to do: read files, change them or delete them.",
            "Call the command itself and give it the text as an argument: PowerShell passes an argument on as it is, and never runs it.",
            """
            $name = Read-Host 'Which file'
            if ($name) {
                Get-Item -LiteralPath $name
            }
            """),

        GuideFor(["analysis-recursion-never-ends"], "A function that never stops calling itself",
            "A function that calls itself - recursion - needs a stopping point: a way through it that returns without calling itself again, and calls that get closer to it. This one has no such way, so each call makes another.",
            "PowerShell stops it with \"The script failed due to call depth overflow.\", and everything the calls were working out is lost.",
            "Give it a stopping point before the call, where it gives back an answer without calling itself, and make each call get closer to it.",
            """
            function Start-Countdown($left) {
                if ($left -le 0) {
                    return 'go'
                }
                Write-Output $left
                Start-Countdown ($left - 1)
            }
            Start-Countdown 3
            """),

        GuideFor(["analysis-total-replaced-each-time"], "A total replaced each time round instead of added to",
            "A total starts at 0 and is meant to collect something from every time round a loop. Here the loop gives it a new value with = each time, without using the value it had, so each time round throws the last one away.",
            "After the loop it holds only what the last time round gave - for 3, 4 and 5 it is 5, not 12 - and 0 when the loop never runs.",
            "Add to it each time round with +=, so every time round counts.",
            """
            $prices = 3, 4, 5
            $total = 0
            foreach ($price in $prices) {
                $total += $price
            }
            Write-Output $total
            """),

        GuideFor(["analysis-flag-never-set"], "A flag a loop never sets",
            "A flag such as $found starts as $false, and a loop is meant to set it when it finds what it looks for. Here nothing in the loop, or after it, sets it, so it is still $false when the if after the loop tests it.",
            "The test after the loop decides nothing: the script says it did not find what is there.",
            "Set the flag to $true where the loop finds what it looks for - inside the loop's if - or test what the loop worked out instead.",
            """
            $marks = 60, 70, 80
            $found = $false
            foreach ($mark in $marks) {
                if ($mark -eq 70) {
                    $found = $true
                }
            }
            if ($found) {
                Write-Output 'present'
            }
            """),

        GuideFor(["analysis-count-out-of-step"], "A count left out of step",
            "A class keeps a list and a number saying how many it holds. One method changes both, but this one changes only one of them, so afterwards the number no longer says how many items there are.",
            "Whatever trusts the number - a size, a test for empty, a loop over that many items - is wrong after this method runs: three pushes and a pop say 3 items where there are 2.",
            "Change both in every method that changes either - or keep no number of its own, and ask the list for its Count.",
            """
            class Pile {
                [System.Collections.ArrayList]$Items = @()
                [int]$Size = 0
                [void] Push($item) {
                    [void]$this.Items.Add($item)
                    $this.Size++
                }
                [object] Pop() {
                    $last = $this.Items[-1]
                    $this.Items.RemoveAt($this.Items.Count - 1)
                    $this.Size--
                    return $last
                }
            }
            $pile = [Pile]::new()
            $pile.Push('a')
            Write-Output $pile.Size
            """),

        GuideFor(["analysis-inner-loop-shares-counter"], "An inner loop that counts with the outer loop's variable",
            "Two loops, one inside the other, are meant to count apart, but both use the same variable. The inner loop starts it again and leaves it wherever it stops, so the outer loop - or the lines after the inner loop - goes on from the inner loop's value, not its own.",
            "A counted outer loop runs too few times, or never ends. In a loop over items, the lines after the inner loop read the inner loop's last value in place of the item.",
            "Give the inner loop a variable of its own, and use it inside the inner loop.",
            """
            $pairs = 0
            for ($row = 0; $row -lt 3; $row++) {
                for ($seat = 0; $seat -lt 2; $seat++) {
                    $pairs++
                }
            }
            Write-Output $pairs
            """),

        GuideFor(["analysis-overwritten-before-read"], "A value worked out and then lost",
            "A variable holds one value at a time, so giving it a new value throws the old one away. Here the variable is given a value and then, before any line reads it, given another - so the first is never used. Most often the second line was meant for another variable.",
            "PowerShell says nothing: the script runs, but the work done for the first value is thrown away, and whatever was meant to happen with it does not.",
            "Use the first value before giving the variable another, give the second line a variable of its own, or take out the line whose value is never used.",
            """
            function Get-Area($width, $height) {
                $area = $width * $height
                return $area
            }
            Write-Output (Get-Area 3 4)
            """),

        GuideFor(["analysis-value-never-read"], "A value nothing reads",
            "A variable is only useful when something reads it. Here the variable is given a value, but no line after it reads it before the function ends, so the work done for it changes nothing the function gives back or does. Most often the line that should use it names another variable.",
            "PowerShell says nothing: the script runs, but whatever the value was worked out for does not happen - a reduced price is worked out, and the full one given back.",
            "Use the value where it was meant to be used - give it back, show it, or pass it on - or take out the line when it is not needed.",
            """
            function Get-Reduced($price) {
                $reduced = $price * 0.9
                return $reduced
            }
            Write-Output (Get-Reduced 10)
            """),

        GuideFor(["analysis-parameter-ignored"], "A value passed in and never used",
            "A parameter holds the value the caller passes. Here the function gives the parameter a new value before any line reads the one it was passed, so whatever the caller passes is thrown away.",
            "Every caller gets the same answer whatever it passes. Often the line is a value for testing left in, or was meant for another variable.",
            "Take the line out, so the value passed is used. To give a value only when the caller passes none, write it after the parameter's name in the param block, with = between them.",
            """
            function Get-TotalPrice {
                param([int]$Price, [int]$Quantity = 1)
                return $Price * $Quantity
            }
            Write-Output (Get-TotalPrice 4 3)
            """),

        GuideFor(["analysis-parameter-change-lost"], "A change to a parameter that the caller never sees",
            "A parameter is the function's own variable. Giving it a new value inside the function leaves the caller's variable as it was, so when nothing in the function reads it afterwards, the change is lost as soon as the function ends.",
            "PowerShell says nothing, and the caller goes on with the value it had: after $clicks = 4 and Reset-Count $clicks, $clicks is still 4.",
            "Give the new value back from the function and assign it where the function is called.",
            """
            function Reset-Count {
                return 0
            }
            $clicks = Reset-Count
            Write-Output $clicks
            """),

        GuideFor(["analysis-changed-before-refusing"], "Changing an object, then refusing the call",
            "This method changes one of the object's properties, and only afterwards checks whether the call was allowed, throwing an error if not. The error says the call was refused, but by then the property has already been changed, and nothing puts it back.",
            "A script that catches the error carries on with an object left half-changed - an amount already taken away - so what it does next works from a wrong value.",
            "Check first, then change: work the new value out in a variable, test it, and store it in the property only once the check has passed.",
            """
            class Account {
                [int]$Balance = 10
                [void] Withdraw([int]$amount) {
                    $remaining = $this.Balance - $amount
                    if ($remaining -lt 0) {
                        throw 'not enough money'
                    }
                    $this.Balance = $remaining
                }
            }
            $account = [Account]::new()
            $account.Withdraw(4)
            Write-Output $account.Balance
            """),

        GuideFor(["analysis-caller-unchecked"], "A result most places check for $null, not checked here",
            "Most places that call this function check whether it gave back $null before using what it gave. Axiom counted them - the finding says how many - and this place uses the result without that check.",
            "When the function does give back $null, a method called on it here is an error, and a property read from it gives $null in silence - in a case the rest of the script knew could happen.",
            "Check the result here too, as the other places that call it do, and decide what this place should do when there is nothing.",
            """
            function Find-Name($number) {
                if ($number -eq 7) {
                    return 'Sam'
                }
            }
            $name = Find-Name 8
            if ($null -eq $name) {
                Write-Output 'nobody'
            } else {
                Write-Output $name.ToUpper()
            }
            """),
    ];
}
