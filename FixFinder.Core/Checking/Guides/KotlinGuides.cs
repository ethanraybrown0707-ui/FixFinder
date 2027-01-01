using System.Text.RegularExpressions;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// Kotlin's compile errors and warnings, and what stops a Kotlin program as it runs, each explained for someone new to programming.
/// </summary>
/// <remarks>
/// Every message matched here is one Kotlin 2.5.0, or a program it built run by Java 21, was seen to give. Every example is a whole
/// program, and KotlinLiveTests builds each one, fails on any warning, and runs it.
/// </remarks>
internal static class KotlinGuides
{
    private const string NothingRuns = "Kotlin refuses to build the program while this is wrong, so no part of it runs - not even the lines before this one.";

    private const string Crashes = "The program stops at this line, and nothing after it runs.";

    internal static GuideEntry Compile(string pattern, string explanation, string fix, string example, string? why = null) => new()
    {
        ExceptionTypes = ["compile error"],
        Message = new Regex(pattern, RegexOptions.IgnoreCase),
        Guide = new MistakeGuide(explanation, why ?? NothingRuns, fix, example),
    };

    private static GuideEntry Warned(string pattern, string explanation, string why, string fix, string example) => new()
    {
        ExceptionTypes = ["compile warning"],
        Message = new Regex(pattern, RegexOptions.IgnoreCase),
        Guide = new MistakeGuide(explanation, why, fix, example),
    };

    private static GuideEntry Thrown(string type, string explanation, string fix, string example, string? pattern = null, string? why = null) => new()
    {
        ExceptionTypes = [type],
        Message = pattern is null ? null : new Regex(pattern, RegexOptions.IgnoreCase),
        Guide = new MistakeGuide(explanation, why ?? Crashes, fix, example),
    };

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        // Words of other languages, which Kotlin takes for names it does not know.
        Compile(@"^unresolved reference '(?:int|double|float|long|boolean|char|bool|string)'",
            "This line gives a variable its type the way Java and C do, with the type first. Kotlin starts with val or var, and puts the type after the name: " +
            "val total: Int = 0. Its types begin with a capital - Int, Double, Boolean, String - and can usually be left out, as Kotlin works them out from the value.",
            "Start the line with val, for a value that is given once, or var, for one that changes.",
            """
            fun main() {
                val total = 0
                var count: Int = 5
                count += 1
                println(total + count)
            }
            """),

        Compile(@"^unresolved reference 'new'",
            "Java makes an object with the word new. Kotlin has no such word: the name of the class, with its values in brackets, makes the object.",
            "Take new out: the name of the class and its brackets are enough to make one.",
            """
            class Point(val x: Int)

            fun main() {
                val point = Point(3)
                println(point.x)
            }
            """),

        Compile(@"^unresolved reference '(?:switch|case)'",
            "Kotlin has no switch or case. Its when does that work: each line holds a value, an arrow and what to do for it, and else is for everything the lines before " +
            "it did not match. There is no break to write, as only the matching line runs.",
            "Write it with when.",
            """
            fun main() {
                val day = 1
                when (day) {
                    1 -> println("Monday")
                    2 -> println("Tuesday")
                    else -> println("another day")
                }
            }
            """),

        Compile(@"^unresolved reference '(?:elif|elsif|elseif)'",
            "Kotlin has no word for \"else if\" of its own: it is written as the two words, else if.",
            "Write else if.",
            """
            fun main() {
                val n = 3
                if (n > 5) {
                    println("big")
                } else if (n > 1) {
                    println("middling")
                } else {
                    println("small")
                }
            }
            """),

        Compile(@"^unresolved reference '(?:None|nil|undefined|NULL)'",
            "The word for nothing in Kotlin is null, in small letters.",
            "Write null.",
            """
            fun main() {
                val found: String? = null
                println(found ?: "nothing")
            }
            """),

        Compile(@"^unresolved reference '(?<name>\w+)' on receiver of type '(?:List|Map|Set)<",
            "listOf, mapOf and setOf make collections that are only for reading, so a List has no add or remove. mutableListOf, mutableMapOf and mutableSetOf " +
            "make ones that can change. This line asks a collection for something its type does not have - one of those, or a name spelt another way.",
            "Make the collection with mutableListOf, mutableMapOf or mutableSetOf if it has to change - or check the spelling of the name.",
            """
            fun main() {
                val marks = mutableListOf(1, 2)
                marks.add(5)
                println(marks)
            }
            """),

        Compile(@"^unresolved reference '(?<name>\w+)' on receiver of type",
            "A value can only be asked for what its type has: a String has a length, but nothing called lenght. The message gives the type of the value and the name it " +
            "was asked for - usually a misspelt one, or one that belongs to another type.",
            "Check the spelling against what the value's type has, or turn the value into the type that has it first.",
            """
            fun main() {
                val name = "Ada"
                println(name.length)
            }
            """),

        Compile(@"^unresolved reference",
            "Every name - a variable, a function, a class - has to be there before it can be used: defined in the program, part of Kotlin itself, or brought in with an " +
            "import. Kotlin cannot find this one from here. Capitals count, so total and Total are two names. A variable made inside { } is gone after the }. An " +
            "import of a library that is not beside the program is not found either.",
            "Check the spelling and the capitals against where the name is defined, or define it where this line can see it.",
            """
            fun average(marks: List<Int>): Int {
                return marks.sum() / marks.size
            }

            fun main() {
                val marks = listOf(4, 5)
                println(average(marks))
            }
            """),

        Compile(@"^cannot infer type for",
            "A list, a set or a map made empty holds nothing Kotlin could tell its type from, so it cannot know what will go in it.",
            "Say it between < and >: mutableListOf<Int>() is an empty list of whole numbers.",
            """
            fun main() {
                val marks = mutableListOf<Int>()
                marks.add(70)
                println(marks)
            }
            """),

        // Null.
        Compile(@"^unsafe call on receiver of nullable type",
            "A type that ends in ?, such as String?, can hold null - nothing at all - and nothing has no length to ask for. Kotlin will not let a value that may be null be " +
            "used as if it were there. readlnOrNull(), a map asked for a key, and find all give back a value of such a type.",
            "Test it for null first - where the test has shown it is not null, Kotlin knows it is there - or use ?. which gives null when the value is null, with ?: to say what to use then.",
            """
            fun main() {
                val name: String? = readlnOrNull()
                if (name != null) {
                    println(name.length)
                }
                println(name?.length ?: 0)
            }
            """),

        Compile(@"^unsafe operator call on receiver of nullable type",
            "One side of this sum can be null - nothing at all - and there is no adding to or comparing with nothing. Asking a map for a key gives such a value, as the key may " +
            "not be there: ages[\"Ada\"] is an Int? and not an Int.",
            "Say with ?: what to use when it is null, with brackets around it and what stands in for it, or test it for null first.",
            """
            fun main() {
                val ages = mapOf("Ada" to 36)
                println((ages["Ada"] ?: 0) + 1)
            }
            """),

        Compile(@"^null cannot be a value of a non-null type",
            "A type written as String always holds text: null, which is nothing at all, is not allowed there. A type that may hold nothing ends in a question mark: String?.",
            "Give it a value that is there, such as \"\" - or, when it really can be missing, add ? to its type.",
            """
            fun main() {
                var name: String? = null
                println(name ?: "nobody yet")
                name = "Ada"
                println(name)
            }
            """),

        Compile(@"^argument type mismatch: actual type is '(?<type>[^']+)\?', but '\k<type>' was expected",
            "The function needs a value that is there, and this one can be null - its type ends in ?. Kotlin does not hand over a value that may be missing to a function that " +
            "cannot take one.",
            "Say with ?: what to give it when the value is null, or call it only inside an if that has tested the value for null.",
            """
            fun shout(text: String): String {
                return text.uppercase()
            }

            fun main() {
                println(shout(readlnOrNull() ?: "nothing typed"))
            }
            """),

        Compile(@"^smart cast to '[^']+' is impossible",
            "Inside if (x != null) Kotlin normally knows x is there. Here x is a var that belongs to an object, and other code could change it between the test and this line, so " +
            "Kotlin does not rely on the test.",
            "Keep the value in a val of its own first, and test and use that.",
            """
            class Box(var item: String?)

            fun main() {
                val box = Box("a")
                val item = box.item
                if (item != null) {
                    println(item.length)
                }
            }
            """),

        // Values that are given once.
        Compile(@"^'val' cannot be reassigned",
            "A val is given its value once and keeps it. This line gives it another - with =, += or ++, which all do. A value that changes is a var. A function's own " +
            "parameters are vals too, and so is the variable a for loop goes round with.",
            "Make it a var where it is made - or, for a parameter, make a var of your own from it. The size of a list and the length of a text are not set at all: they " +
            "follow from what is in them.",
            """
            fun half(n: Int): Int {
                var left = n
                left = left / 2
                return left
            }

            fun main() {
                var total = 0
                for (mark in listOf(4, 6)) {
                    total += mark
                }
                println(half(total))
            }
            """),

        Compile(@"^variable '(?<name>\w+)' must be initialized",
            "A variable has to be given a value before it is read. On at least one way to this line it has not been given one.",
            "Give it a value where it is made, or on every way that leads here.",
            """
            fun main() {
                val total = 0
                println(total)
            }
            """),

        Compile(@"^property must be initialized or be abstract",
            "What a class holds has to start with a value. Kotlin, unlike Java, does not fill it with 0 or null by itself.",
            "Give it a value here, or take it in when the object is made, in the brackets after the class's name.",
            """
            class Account(var balance: Int) {
                var visits: Int = 0
            }

            fun main() {
                val account = Account(50)
                println(account.balance + account.visits)
            }
            """),

        Compile(@"^conflicting declarations",
            "Two things in the same place are given the same name, so there would be no telling which of them the name means. val and var each make a new variable: to change " +
            "one that is there, write its name and = with no val or var before it.",
            "Give one of them another name - or take the val or var off the second, and make the first a var, if it was meant to change.",
            """
            fun main() {
                var total = "1".toInt()
                total = total * 2
                println(total)
            }
            """),

        Compile(@"^conflicting overloads",
            "Two functions here have the same name and take the same types, so Kotlin could not tell which of them a call means. What they give back does not count.",
            "Rename one of them, or take out the one that is not needed.",
            """
            fun twice(n: Int): Int = n * 2

            fun squared(n: Int): Int = n * n

            fun main() {
                println(twice(4) + squared(4))
            }
            """),

        // Conditions.
        Compile(@"^only expressions are allowed in this context|^only expressions are allowed here",
            "What stands between these brackets has to be a value, and this is not one. In an if, a single = is the usual cause: = gives a variable a value, and == asks " +
            "whether two are the same. A for loop's brackets hold a name, the word in, and what to go through: for (i in 0..<3) counts 0, 1 and 2, where Java writes " +
            "for (int i = 0; i < 3; i++). And Java's while ((line = read()) != null) cannot be written in Kotlin, as = is no value there.",
            "Write == to compare, and write a counting loop with in and a range. To read until there is nothing more, read inside a while (true) with ?: break.",
            """
            fun main() {
                val mark = 40
                if (mark == 40) {
                    println("just a pass")
                }
                for (i in 0..<3) {
                    println(i)
                }
            }
            """),

        Compile(@"^condition type mismatch",
            "What an if or a while tests has to be true or false. Kotlin does not take a number for one - 0 is not false and 1 is not true - nor text, nor a list.",
            "Write the question out: count > 0, name != \"\", or marks.isNotEmpty().",
            """
            fun main() {
                val count = 3
                if (count > 0) {
                    println("some")
                }
            }
            """),

        Compile(@"^operator '[!=]==?' cannot be applied to",
            "The two sides are of types that can never be equal, so the answer would always be the same, and Kotlin refuses to ask. What readln() gives is always text, even when " +
            "a number was typed.",
            "Turn one side into the other's type first - toInt() makes a whole number of text.",
            """
            fun main() {
                val typed = "5"
                if (typed.toInt() == 5) {
                    println("five")
                }
            }
            """),

        Compile(@"^'if' must have both main and 'else' branches",
            "An if used for its value has to give one whichever way it goes. With no else there would be nothing to give when the test is false.",
            "Add an else with the value for that case.",
            """
            fun main() {
                val mark = 50
                val result = if (mark >= 40) "pass" else "fail"
                println(result)
            }
            """),

        Compile(@"^'when' expression must be exhaustive",
            "A when used for its value has to give one for everything it could be handed. Something it does not deal with is left, and the message says what to add.",
            "Add a branch for what is missing, or an else for all the rest.",
            """
            enum class Light { RED, AMBER, GREEN }

            fun action(light: Light): String {
                return when (light) {
                    Light.RED -> "stop"
                    Light.AMBER -> "get ready"
                    Light.GREEN -> "go"
                }
            }

            fun main() {
                println(action(Light.AMBER))
            }
            """),

        // Types.
        Compile(@"^(?:argument|initializer|return|assignment) type mismatch.*(?:'Int'|'Long'|'Double'|'Float').*(?:'String'|'String\?')|^(?:argument|initializer|return|assignment) type mismatch: actual type is 'String'",
            "Text and numbers are different things to Kotlin, even when the text looks like a number: \"20\" is two letters, and readln() always gives text. One is here where the other is needed.",
            "Turn text into a number with toInt() or toDouble(), and a number into text with toString() or \"$number\".",
            """
            fun doubled(n: Int): Int {
                return n * 2
            }

            fun main() {
                val typed = "20"
                println(doubled(typed.toInt()))
            }
            """),

        Compile(@"^\w+ type mismatch.*'\([^']*\) -> |^unresolved reference '\w+'(?: for operator '.+')? on receiver of type '\([^']*\) -> ",
            "What is here is a function that has not been run, and not the value it would give. A function written fun twice(n: Int) = { n * 2 } gives back such a function: " +
            "after an = the braces do not hold its work, they make a lambda.",
            "Take the braces away and keep the =, or take the = away and write return in the braces.",
            """
            fun twice(n: Int) = n * 2

            fun half(n: Int): Int {
                return n / 2
            }

            fun main() {
                println(twice(3) + half(8))
            }
            """),

        Compile(@"^\w+ type mismatch.*'(?:Int|Long|Double|Float|Short|Byte)'.*'(?:Int|Long|Double|Float|Short|Byte)'",
            "Kotlin never turns one kind of number into another by itself. An Int is not taken where a Double is needed, nor a Long where an Int is, and what was a Double " +
            "would lose what is after its point as an Int.",
            "Convert it yourself: toDouble(), toLong() or toInt(), which drops what is after the point - or write the number as the type that is needed, 5.0 for a Double.",
            """
            fun main() {
                val count = 5
                val price: Double = count.toDouble()
                val whole: Int = 7.9.toInt()
                println("$price $whole")
            }
            """),

        Compile(@"^return type mismatch: expected 'Unit'",
            "This function says nothing about what it gives back, which means it gives back nothing: Kotlin calls that Unit. So it cannot return a value.",
            "Write what it gives back after its brackets: a colon, and then the type.",
            """
            fun doubled(n: Int): Int {
                return n * 2
            }

            fun main() {
                println(doubled(4))
            }
            """),

        Compile(@"type mismatch.*actual (?:type is )?'Unit'",
            "The call on this line gives nothing back - Kotlin calls that Unit - because its function has no type after its brackets. So there is no value to keep.",
            "Have the function return the value, and say its type after its brackets: a colon, and then the type.",
            """
            fun total(n: Int): Int {
                return n + 1
            }

            fun main() {
                val sum: Int = total(3)
                println(sum)
            }
            """),

        Compile(@"^return type mismatch",
            "The function says what type it gives back, and the value on this line is of another.",
            "Return a value of the type the function says, or change what it says after its brackets.",
            """
            fun doubled(n: Int): Int {
                return n * 2
            }

            fun main() {
                println(doubled(4))
            }
            """),

        Compile(@"^argument type mismatch|^initializer type mismatch|^assignment type mismatch",
            "Every value has a type, and the place it goes to says which it takes. The message gives both: the type that was wanted, and the type of what is here.",
            "Give it a value of the type it wants, turn this one into that type, or change the type the place is made with.",
            """
            fun size(words: List<String>): Int {
                return words.size
            }

            fun main() {
                println(size(listOf("a", "b")))
            }
            """),

        Compile(@"^none of the following candidates is applicable:\s*fun plus\(",
            "A number can only have a number added to it. The other side of this + is not one. Starting with the text works - \"3\" + 5 is \"35\" - as adding to text joins on " +
            "whatever follows.",
            "To add, turn the text into a number with toInt(). To join, put the values in one text: \"$five$three\".",
            """
            fun main() {
                val typed = "3"
                val total = 5 + typed.toInt()
                println(total)
                println("$total marks")
            }
            """),

        Compile(@"^none of the following candidates is applicable:[\s\S]*fun compareTo\(|^none of the following candidates is applicable:[\s\S]*compareTo",
            "The two sides of this < or > are of types that cannot be put in order together: text and a number, most often. What readln() gives is always text.",
            "Turn the text into a number first, with toInt() or toDouble().",
            """
            fun main() {
                val typed = "7"
                if (typed.toInt() > 5) {
                    println("big")
                }
            }
            """),

        Compile(@"^none of the following candidates is applicable:[\s\S]*contains\(",
            "in asks whether a value is among others: in a list, a set, or a range. What stands after in here is none of those. A range is written with two dots, 1..10, and holds " +
            "both of its ends.",
            "Write a range with two dots, or put a collection after in.",
            """
            fun main() {
                val x = 5
                if (x in 1..10) {
                    println("in")
                }
            }
            """),

        Compile(@"^none of the following candidates is applicable",
            "There are several functions of this name, and none of them takes what is given here. The message lists each, and says what of it did not fit.",
            "Compare the values in the brackets with the versions the message lists, and give one of them what it takes.",
            """
            fun main() {
                println(maxOf(3, 5))
                println("cat".indexOf('t'))
            }
            """),

        // Calls.
        Compile(@"^no value passed for parameter '",
            "The function takes a value for each name in its brackets, and this call leaves one out. The message names it.",
            "Pass a value for it - or give the parameter a value of its own where the function is defined, as in height: Int = 1, for calls that leave it out.",
            """
            fun area(width: Int, height: Int = 1): Int {
                return width * height
            }

            fun main() {
                println(area(4, 5))
                println(area(4))
            }
            """),

        Compile(@"^too many arguments for '",
            "This call gives the function more values than it takes.",
            "Take out the ones it has no place for, or add a parameter to the function for them.",
            """
            fun area(width: Int, height: Int): Int {
                return width * height
            }

            fun main() {
                println(area(4, 5))
            }
            """),

        Compile(@"^no parameter with name '",
            "A value can be passed by the name of its parameter, as in area(width = 4). The function has no parameter of the name used here.",
            "Use the name as the function's own brackets spell it.",
            """
            fun area(width: Int, height: Int): Int {
                return width * height
            }

            fun main() {
                println(area(width = 4, height = 5))
            }
            """),

        Compile(@"^function invocation '\w+\(\)' expected",
            "This is a function, and a function has to be called to do its work: with brackets after its name, even when there is nothing to put in them.",
            "Add ( ) after the name.",
            """
            fun main() {
                val name = "ada"
                println(name.uppercase())
            }
            """),

        Compile(@"cannot be invoked as a function",
            "The brackets after this name ask for it to be run, and it is a value and not a function. size and length are values in Kotlin, though Java calls length() as one.",
            "Take the brackets off.",
            """
            fun main() {
                val marks = listOf(1, 2)
                println(marks.size)
                println("cat".length)
            }
            """),

        Compile(@"^no 'set' operator method providing array access",
            "The [ ] = on this line puts a value into something that cannot be changed: a list from listOf, a map from mapOf, or a piece of text.",
            "Make the collection with mutableListOf or mutableMapOf. Text never changes: make a new one from it instead, with replace, or by joining what is kept of it to what is new.",
            """
            fun main() {
                val marks = mutableListOf(1, 2)
                marks[0] = 5
                val word = "cat"
                println(marks)
                println("b" + word.drop(1))
            }
            """),

        Compile(@"^suspend function '.*' can only be called from a coroutine",
            "A function marked suspend can wait without holding the program up, so it can only be called from another suspend function or from a coroutine, which know how to wait.",
            "Mark the function this is in suspend too, which the one a program starts with can be as well, or start a coroutine with runBlocking, from the kotlinx.coroutines library.",
            """
            suspend fun load(): Int = 5

            suspend fun main() {
                println(load())
            }
            """),

        Compile(@"^missing return statement",
            "The function says it gives back a value, and there is a way through it that comes to the } with none returned: when no if on the way was true, for one.",
            "Return a value on every way through - often one more return, after the last if.",
            """
            fun larger(a: Int, b: Int): Int {
                if (a > b) {
                    return a
                }
                return b
            }

            fun main() {
                println(larger(4, 5))
            }
            """),

        Compile(@"^'return' is prohibited here",
            "Inside a function written as { ... -> ... }, a lambda, return is not used: its value is that of its last line.",
            "Leave the word return out.",
            """
            fun main() {
                val twice = { n: Int -> n * 2 }
                println(twice(3))
            }
            """),

        Compile(@"^'break' and 'continue' are only allowed inside loops",
            "break leaves a loop and continue goes on to its next time round, so each needs a loop around it. An if is not one.",
            "Put it inside the loop it is for, or use return to leave the function.",
            """
            fun main() {
                for (n in 1..5) {
                    if (n == 3) {
                        break
                    }
                    println(n)
                }
            }
            """),

        // Classes.
        Compile(@"^cannot create an instance of an abstract class|^cannot create an instance of an interface|^interface '.*' does not have constructors",
            "An abstract class or an interface is an outline: part of it is left for other classes to fill in, so there can be no object of it alone.",
            "Make a class that fills in what is missing, and make an object of that.",
            """
            abstract class Shape {
                abstract fun area(): Double
            }

            class Square(private val side: Double) : Shape() {
                override fun area(): Double = side * side
            }

            fun main() {
                println(Square(2.0).area())
            }
            """),

        Compile(@"is not abstract and does not implement abstract member",
            "The class says it is one of another kind, which promises that certain functions are there. The message gives the one that is missing.",
            "Write it in the class, with override before fun, and with the same name, parameters and type.",
            """
            interface Shape {
                fun area(): Double
            }

            class Square(private val side: Double) : Shape {
                override fun area(): Double = side * side
            }

            fun main() {
                println(Square(2.0).area())
            }
            """),

        Compile(@"hides member of supertype '.*' and needs an 'override' modifier",
            "The class or interface above has a function of this name already. Kotlin wants the word override where one takes its place, so that it is never done by accident.",
            "Put override before fun.",
            """
            interface Shape {
                fun area(): Double
            }

            class Square(private val side: Double) : Shape {
                override fun area(): Double {
                    return side * side
                }
            }

            fun main() {
                println(Square(2.0).area())
            }
            """),

        Compile(@"^'\w+' overrides nothing",
            "override says that this takes the place of something in the class above, and that class has nothing with this name and these parameters. The spelling differs, or a type does.",
            "Make its name, parameters and type those of the one above - or take override off, if it is something new.",
            """
            open class Animal {
                open fun sound(): String = "..."
            }

            class Dog : Animal() {
                override fun sound(): String = "Woof"
            }

            fun main() {
                println(Dog().sound())
            }
            """),

        Compile(@"is final and cannot be overridden",
            "A function in a Kotlin class can only be replaced by a class below it when it says so, with the word open.",
            "Put open before fun in the class above.",
            """
            open class Animal {
                open fun sound(): String = "..."
            }

            class Dog : Animal() {
                override fun sound(): String = "Woof"
            }

            fun main() {
                println(Dog().sound())
            }
            """),

        Compile(@"^this type is final, so it cannot be extended",
            "A Kotlin class can only be built on when it says so, with the word open. Without it, no other class can come after its colon.",
            "Put open before class where the class above is defined.",
            """
            open class Animal(val name: String)

            class Dog(name: String) : Animal(name)

            fun main() {
                println(Dog("Rex").name)
            }
            """),

        Compile(@"^this type has a constructor, so it must be initialized here",
            "Making a Dog makes the Animal part of it too, and that needs its brackets, with whatever the class above takes in them.",
            "Add ( ) after the name of the class above.",
            """
            open class Animal {
                val legs = 4
            }

            class Dog : Animal()

            fun main() {
                println(Dog().legs)
            }
            """),

        Compile(@"^cannot access '.*': it is private in '",
            "private keeps a thing for the class it is in: code outside cannot read it - or, where only its setter is private, cannot change it.",
            "Use a function the class offers for this, or add one. Take private off only if anybody may change it.",
            """
            class Account {
                private var balance = 5

                fun shown(): String = "$balance pounds"
            }

            fun main() {
                println(Account().shown())
            }
            """),

        Compile(@"^data class must have at least one primary constructor parameter",
            "A data class is made to hold values, and Kotlin writes its printing and comparing from the ones in its brackets. This one has none there.",
            "Put the values it holds in the brackets, each with val - or take the word data off.",
            """
            data class Point(val x: Int, val y: Int)

            fun main() {
                println(Point(3, 4))
            }
            """),

        Compile(@"^const 'val' has type",
            "const val is worked out as the program is built, so it can only hold a number, true or false, a character or text. A list is made as the program runs.",
            "Take the word const off: a plain val outside every function is made once, as the program starts.",
            """
            const val MOST_TRIES = 3
            val LIMITS = listOf(1, 2)

            fun main() {
                println(MOST_TRIES + LIMITS.size)
            }
            """),

        // The way it is written.
        Compile(@"^syntax error: Expecting '""'",
            "A piece of text starts at a \" and has to end at another before its line does. This one never ends, so Kotlin reads the rest of the line as part of it.",
            "Add the closing \" where the text ends. Text over several lines goes between three quotes, \"\"\", at each end.",
            """
            fun main() {
                println("hello")
            }
            """),

        Compile(@"^syntax error: Expecting '}'",
            "A { was opened and the file ended before a } closed it. Kotlin only notices at the end, so the place it names is not where the } is missing.",
            "Go up through the blocks and add the } where the one left open ends: indenting each block shows which.",
            """
            fun main() {
                val marks = listOf(4, 5)
                for (mark in marks) {
                    println(mark)
                }
            }
            """),

        Compile(@"^syntax error: Expecting '\)'",
            "A ( was opened and not closed before the line went on to something else.",
            "Add the ) where what is in the brackets ends.",
            """
            fun main() {
                println("hello".uppercase())
            }
            """),

        Compile(@"^syntax error: Expecting a top level declaration",
            "Outside every { }, a file holds only definitions: fun, class, val and the like. Something here is not one: a } more than there are {, a statement that belongs inside " +
            "a function, or a word such as function or def, where Kotlin's is fun.",
            "Take out the } that has no partner, or move the line into a function.",
            """
            fun main() {
                println("hello")
            }
            """),

        Compile(@"^syntax error: Unexpected tokens",
            "Kotlin read a whole statement, and then found more on the same line that does not join on to it. Two statements on one line need a ; between them. Java's test ? a : b " +
            "does this too, as Kotlin has no such form.",
            "Put each statement on a line of its own. In place of ? and :, write if (test) a else b.",
            """
            fun main() {
                val mark = 50
                val result = if (mark >= 40) "pass" else "fail"
                println(result)
            }
            """),

        Compile(@"^syntax error: Expecting an (?:element|argument|expression)",
            "Kotlin was waiting for a value here and found something it cannot be: a sign with nothing after it, or a character that is not one of its own, such as the curly quotes a " +
            "word processor puts in place of \".",
            "Look at the exact character the message points to: finish the sum, or type the quotes again in the editor.",
            """
            fun main() {
                println("hello")
            }
            """),

        Compile(@"^syntax error",
            "The way this is written is not Kotlin. Its message says what Kotlin expected next, and the mark shows the place where it gave up - the mistake is there or just before it.",
            "Look at that place and at the end of the line above, for a bracket, a quote or a word that is missing.",
            """
            fun main() {
                val marks = listOf(4, 5)
                println(marks.sum())
            }
            """),

        Compile(@"^too many characters in a character literal",
            "Single quotes hold one character, 'a'. Text, even a word of one letter that is to be used as text, goes between double quotes.",
            "Use double quotes.",
            """
            fun main() {
                println("hello")
                println('a')
            }
            """),

        Compile(@"' is deprecated\.",
            "This was part of Kotlin once and is no longer to be used. The message says what has taken its place.",
            "Use what the message names.",
            """
            fun main() {
                println("ada".uppercase())
                println('A'.code)
            }
            """),

        // What the compiler warns of.
        Warned(@"^condition is always '|^check for instance is always '",
            "Kotlin knows how this test turns out before the program runs, from the types on its two sides. A type with no ? is never null, for one, so testing it for null " +
            "always gives the same answer.",
            "The program runs, but one side of this if can never be reached, and what it was there to deal with is not dealt with.",
            "Work out what the test was meant to ask. If the value really can be missing, its type needs a ? - and if not, the test can go.",
            """
            fun greet(name: String?) {
                if (name != null) {
                    println("Hello, $name")
                } else {
                    println("Hello, whoever you are")
                }
            }

            fun main() {
                greet("Ada")
                greet(null)
            }
            """),

        Warned(@"^unused return value|^expression is unused",
            "This line works something out and nothing keeps the answer. sorted(), plus and == all leave what they are given as it was and hand back something new.",
            "The program runs as if the line were not there: the list is still not sorted, and the text is still the same.",
            "Keep the answer in a val or use it where it is needed. To change a list itself, make it a mutable one and use sort().",
            """
            fun main() {
                val names = mutableListOf("Bob", "Ada")
                names.sort()
                println(names)
                val word = "cat"
                println(word + "s")
            }
            """),

        Warned(@"^unreachable code",
            "Nothing can get to this line. A return, throw, break or continue before it leaves first, every way, or the loop before it never ends.",
            "The line never runs, and nothing it was meant to do is done.",
            "Move it to before the line that leaves, put that line inside the if it belongs to, or take the line out.",
            """
            fun total(marks: List<Int>): Int {
                val sum = marks.sum()
                println("adding up")
                return sum
            }

            fun main() {
                println(total(listOf(70, 80)))
            }
            """),

        Warned(@"^assigned value is never read|^initializer is redundant|^variable is never read",
            "A value is put in this name and then never looked at: another value takes its place first, or the function ends without reading it.",
            "Working it out changes nothing. Often the name was meant to be added to, with +=, or the line that reads it is missing or reads another name.",
            "Use the value where it was meant to be used, or take the line out.",
            """
            fun main() {
                var total = 5
                total += 6
                println(total)
            }
            """),

        Warned(@"^variable is unused|^parameter '.+' is never used",
            "This name is given a value and nothing reads it.",
            "The program runs the same without it. It can be a sign that a line below uses a different name from the one that was meant.",
            "Use it where it was meant to be used, or take it out.",
            """
            fun main() {
                val name = "Ada"
                println("Hello $name")
            }
            """),

        Warned(@"^duplicate branch condition in 'when'",
            "Two branches of this when are for the same value. A when goes to the first that matches, and no further.",
            "The second branch can never run.",
            "Change its value to the one it was meant for, or take it out.",
            """
            fun named(n: Int): String = when (n) {
                1 -> "one"
                2 -> "two"
                else -> "many"
            }

            fun main() {
                println(named(2))
            }
            """),

        Warned(@"^elvis operator \(\?:\) always returns the left",
            "a ?: b gives b only when a is null. The type of a has no ?, so it is never null.",
            "What is after ?: is never used.",
            "Take ?: and what follows it out - or, to put something in place of empty text, use ifEmpty { }.",
            """
            fun shown(name: String): String = name.ifEmpty { "nobody" }

            fun main() {
                println(shown(""))
            }
            """),

        Warned(@"^unnecessary safe call|^unnecessary non-null assertion",
            "?. and !! are for values that can be null. The type of this one has no ?, so it is always there.",
            "The program does the same without it. It makes a reader think the value can be missing.",
            "Use a plain . here.",
            """
            fun size(name: String): Int {
                return name.length
            }

            fun main() {
                println(size("Ada"))
            }
            """),

        Warned(@"^this cast can never succeed",
            "as says that a value is of another type; it does not turn it into one. No value of this type is ever of the other.",
            "The program stops with a ClassCastException when it comes to this line.",
            "Turn it into the other type instead: toInt() for text that holds a number, toString() for the other way.",
            """
            fun main() {
                val word = "12"
                println(word.toInt() + 1)
            }
            """),

        Warned(@"^unchecked cast of",
            "A list does not know, as the program runs, what type its items were said to be, so this cast cannot be checked: Kotlin can see that it is a list, and no more.",
            "If the items are of another type, nothing goes wrong here, and the program stops later, on the line that uses one.",
            "Keep the type from the start, or pick out the items that are of the type with filterIsInstance.",
            """
            fun main() {
                val things: List<Any> = listOf("a", 1, "b")
                val words = things.filterIsInstance<String>()
                println(words)
            }
            """),

        Warned(@"^cast is redundant",
            "The value is of this type already, so as changes nothing.",
            "The program does the same without it.",
            "Take as and the type out.",
            """
            fun same(word: String): String {
                return word
            }

            fun main() {
                println(same("cat"))
            }
            """),

        Warned(@"^division by zero",
            "The number on the bottom of this division is written as 0, and a whole number divided by 0 has no answer.",
            "The program stops with an ArithmeticException when it comes to this line.",
            "Divide by the number that was meant.",
            """
            fun main() {
                val marks = listOf(4, 6)
                println(marks.sum() / marks.size)
            }
            """),

        Warned(@"^identity equality for arguments of types",
            "=== asks whether two are the very same object, and == whether they are equal. For numbers only the second means anything.",
            "The program runs, and the warning says this way of asking is on its way out.",
            "Use ==.",
            """
            fun same(a: Int, b: Int): Boolean = a == b

            fun main() {
                println(same(500, 500))
            }
            """),

        Warned(@"^lambda expression is never invoked",
            "{ } by itself on a line is a function with no name, not a block, and nothing here runs it.",
            "What is inside never happens.",
            "Take the braces off, or write run { } to have it run.",
            """
            fun main() {
                run {
                    println("this is printed")
                }
            }
            """),

        Warned(@"^a function is marked as tail-recursive but|^recursive call is not a tail call",
            "tailrec lets a function call itself any number of times with no extra room, but only when the call is the very last thing it does. Here something is still done with what " +
            "the call gives back, such as adding 1 to it.",
            "Every call still takes room, so a long enough run stops with a StackOverflowError.",
            "Pass what has been worked out so far along as a parameter, so that nothing is left to do after the call.",
            """
            tailrec fun sumTo(n: Int, soFar: Int = 0): Int = if (n == 0) soFar else sumTo(n - 1, soFar + n)

            fun main() {
                println(sumTo(4))
            }
            """),

        Warned(@"^'when' is exhaustive so 'else' is redundant",
            "The branches above already deal with every value there is, so nothing is left for else.",
            "The program does the same without it. With it, Kotlin can no longer say which branch is missing when a new value is added.",
            "Take the else out.",
            """
            enum class Lamp { ON, OFF }

            fun shown(lamp: Lamp): String = when (lamp) {
                Lamp.ON -> "lit"
                Lamp.OFF -> "dark"
            }

            fun main() {
                println(shown(Lamp.ON))
            }
            """),

        Warned(@"^this extension is shadowed by a member",
            "The class has a function of this name of its own, and that is always the one called.",
            "This one never runs, whoever calls it.",
            "Give it another name.",
            """
            class Cup {
                fun fill() = "full"
            }

            fun Cup.empty() = "empty"

            fun main() {
                println(Cup().fill() + " " + Cup().empty())
            }
            """),

        // What stops a program as it runs.
        Thrown("ArithmeticException",
            "A whole number was divided by 0, or the rest of such a division was asked for with %, and that has no answer. The size of an empty list is 0, which is the usual way it " +
            "happens. Dividing Doubles by 0 does not stop: it gives Infinity, or NaN for 0.0 / 0.0.",
            "Check the number on the bottom first, and decide what the answer should be when it is 0.",
            """
            fun average(marks: List<Int>): Int? {
                if (marks.isEmpty()) return null
                return marks.sum() / marks.size
            }

            fun main() {
                println(average(emptyList()))
                println(average(listOf(4, 6)))
            }
            """, @"/ by zero"),

        Thrown("ArrayIndexOutOfBoundsException",
            "Positions start at 0, so 2 items have positions 0 and 1, and the last is always one less than the size. The message gives the position that was asked for and how many there " +
            "are. 0..marks.size goes one too far, as .. holds both its ends.",
            "Go through the items themselves, or through the collection's own indices for their positions. getOrNull gives null for a position that is not there.",
            """
            fun main() {
                val marks = listOf(4, 5)
                for (i in marks.indices) {
                    println(marks[i])
                }
                println(marks.getOrNull(2))
            }
            """),

        Thrown("IndexOutOfBoundsException",
            "Positions start at 0, so 2 items have positions 0 and 1, and the last is always one less than the size. The message gives the position that was asked for and how many there " +
            "are. 0..marks.size goes one too far, as .. holds both its ends.",
            "Go through the items themselves, or through the collection's own indices for their positions. getOrNull gives null for a position that is not there.",
            """
            fun main() {
                val marks = mutableListOf(4, 5)
                for (i in marks.indices) {
                    println(marks[i])
                }
                println(marks.getOrNull(2))
            }
            """),

        Thrown("StringIndexOutOfBoundsException",
            "A character or a part of the text was asked for that is not in it. Positions start at 0, so \"cat\" has 0, 1 and 2, and its length is 3. substring(2, 9) needs 9 characters.",
            "Keep the positions within the length. take(9) and drop(2) stop at the end by themselves, and getOrNull gives null for a position that is not there.",
            """
            fun main() {
                val word = "cat"
                println(word.take(9))
                println(word.getOrNull(3))
                println(word.last())
            }
            """),

        Thrown("NullPointerException",
            "!! says that a value is certainly there, and it was null - nothing at all. A map asked for a key it does not have gives null, and so does find when nothing matches.",
            "Do not promise it: test for null, or say with ?: what to use when there is nothing.",
            """
            fun main() {
                val ages = mapOf("Ada" to 36)
                val age = ages["Bob"]
                if (age == null) {
                    println("no age for Bob")
                } else {
                    println(age + 1)
                }
            }
            """),

        Thrown("ClassCastException",
            "as says that a value is of a type, and it was not. The message gives the type it really was, and the one it was said to be.",
            "Ask with is before using it as that type - inside the if Kotlin then knows - or use as?, which gives null when it is something else.",
            """
            fun main() {
                val things: List<Any> = listOf(1, "two")
                for (thing in things) {
                    if (thing is Int) {
                        println(thing + 1)
                    } else {
                        println("$thing is not a number")
                    }
                }
            }
            """),

        Thrown("NumberFormatException",
            "Text can only be turned into a number when all of it is one. The message gives the text it could not read: toInt() takes no point, no space and no letters, and not " +
            "empty text either.",
            "Use toIntOrNull(), or toDoubleOrNull() for numbers with a point, which give null for text that is no number, and deal with that.",
            """
            fun main() {
                val typed = "4.5"
                println(typed.toIntOrNull() ?: "not a whole number")
                println(typed.toDouble())
            }
            """),

        Thrown("NoSuchElementException",
            "The map has no such key, and getValue stops when there is none. The message gives the key.",
            "Ask with [ ] and say with ?: what to use when it is missing - or put it in the map first.",
            """
            fun main() {
                val ages = mapOf("Ada" to 36)
                println(ages["Bob"] ?: "no age for Bob")
            }
            """, @"is missing in the map"),

        Thrown("NoSuchElementException",
            "first, last, single and their like take what matches a test, and nothing here did.",
            "Use firstOrNull, or find, which give null when nothing matches, and deal with that.",
            """
            fun main() {
                val names = listOf("Ada", "Bob")
                println(names.firstOrNull { it.startsWith("C") } ?: "nobody")
            }
            """, @"matching the predicate"),

        Thrown("NoSuchElementException",
            "first(), last(), max(), min(), random() and the ones that take an item off a list all need something to be in it. It was empty.",
            "Check isEmpty() first, or use the one that gives null instead: firstOrNull(), lastOrNull(), maxOrNull().",
            """
            fun main() {
                val marks = listOf<Int>()
                println(marks.firstOrNull() ?: "no marks yet")
                println(marks.maxOrNull() ?: "no marks yet")
            }
            """),

        Thrown("ConcurrentModificationException",
            "A for loop was going through a list, a set or a map, and something was added to it or taken from it on the way. The loop cannot go on through a collection that is not the one it " +
            "started with.",
            "Take items out with removeAll { }, which does it in one go, or go through a copy of the list, which toList makes.",
            """
            fun main() {
                val marks = mutableListOf(1, 2, 3, 4)
                marks.removeAll { it == 2 }
                println(marks)
            }
            """),

        Thrown("UnsupportedOperationException",
            "reduce starts from the first item, and there was none.",
            "Use fold, which is given what to start from, or sum() - or reduceOrNull, which gives null for an empty list.",
            """
            fun main() {
                val marks = listOf<Int>()
                println(marks.fold(0) { soFar, mark -> soFar + mark })
            }
            """, @"can't be reduced"),

        Thrown("UnsupportedOperationException",
            "The list is one that cannot be changed. listOf makes such a list, and as MutableList does not turn it into another: it only stops Kotlin from saying so before the program runs.",
            "Make a list that can change, with mutableListOf, or copy this one into one with toMutableList().",
            """
            fun main() {
                val marks = listOf(1, 2).toMutableList()
                marks.add(3)
                println(marks)
            }
            """),

        Thrown("UninitializedPropertyAccessException",
            "lateinit is a promise that a value will be given before it is read. It was read first.",
            "Give it its value before this line runs - or take it in when the object is made, so that it is always there.",
            """
            class Player(val name: String)

            fun main() {
                val player = Player("Ada")
                println(player.name)
            }
            """),

        Thrown("NotImplementedError",
            "The program came to a TODO(), which marks something still to be written and stops there.",
            "Write what belongs in its place.",
            """
            fun area(width: Int, height: Int): Int {
                return width * height
            }

            fun main() {
                println(area(3, 4))
            }
            """),

        Thrown("ReadAfterEOFException",
            "readln() waits for a line, and there was none left to read: nothing was typed, or what was typed had fewer lines than the program asks for.",
            "Use readlnOrNull(), which gives null when there is no line, and deal with that.",
            """
            fun main() {
                println("Name?")
                val name = readlnOrNull() ?: "nobody"
                println(name)
            }
            """),

        Thrown("StackOverflowError",
            "A function called itself, and that call did the same, until there was no room left for the calls. A function that calls itself needs a case where it does not, and every call " +
            "has to come nearer to it.",
            "Put an if at the top that returns for the smallest case, and make sure each call is given something smaller.",
            """
            fun countdown(n: Int): Int {
                if (n <= 0) return 0
                return countdown(n - 1)
            }

            fun main() {
                println(countdown(5))
            }
            """),

        Thrown("FileNotFoundException",
            "The file is not where the program looked. A name such as marks.txt is looked for in the folder the program was started from, which need not be the one the code is in.",
            "Check the name and the folder. exists() says whether it is there before it is opened.",
            """
            import java.io.File

            fun main() {
                val file = File("no-such-marks.txt")
                if (file.exists()) {
                    println(file.readText())
                } else {
                    println("there are no marks yet")
                }
            }
            """),

        Thrown("IllegalArgumentException",
            "require(...) checks what a function was given, and the test in it was false. Written without words of its own it says only \"Failed requirement.\"",
            "Look at the test on this line, and at the call above it: pass something the function takes. Words of its own, require(n >= 0) { \"...\" }, make the message say what was wrong.",
            """
            fun half(n: Int): Int {
                require(n >= 0) { "n must not be negative, was $n" }
                return n / 2
            }

            fun main() {
                println(half(4))
            }
            """, @"^Failed requirement\.$"),

        Thrown("IllegalArgumentException",
            "valueOf finds the value of an enum by its exact name, capitals and all, and there is none of this name.",
            "Check the spelling - or look through entries with find, which gives null when there is no such value.",
            """
            enum class Light { RED, GREEN }

            fun main() {
                println(Light.entries.find { it.name == "BLUE" } ?: "no such light")
            }
            """, @"^No enum constant"),

        Thrown("IllegalArgumentException",
            "single() is for a list that holds exactly one item, and this one holds more.",
            "Use first() to take the first of several, or look at why there is more than one.",
            """
            fun main() {
                val names = listOf("Ada", "Bob")
                println(names.first())
            }
            """, @"has more than one element"),

        Thrown("IllegalArgumentException",
            "A function was called with a value it does not take, and its own check stopped the program. The message is in the words of whoever wrote the check.",
            "Read the message, then look at the call above this line: pass a value the function takes, or test it before calling.",
            """
            fun withdraw(balance: Int, amount: Int): Int {
                if (amount > balance) throw IllegalArgumentException("not enough money")
                return balance - amount
            }

            fun main() {
                println(withdraw(10, 5))
            }
            """),

        Thrown("IllegalStateException",
            "check(...), error(...) or a throw stopped the program because something was not as it has to be at this point. The message is in the words of whoever wrote it.",
            "Read the message, and find what should have happened before this line and did not.",
            """
            class Shop {
                private var open = false

                fun openUp() {
                    open = true
                }

                fun sell(): String {
                    check(open) { "the shop is shut" }
                    return "sold"
                }
            }

            fun main() {
                val shop = Shop()
                shop.openUp()
                println(shop.sell())
            }
            """),

        new()
        {
            ExceptionTypes = [Parsing.Parsers.JavaStackTraceParser.LauncherError],
            Message = new Regex(@"^Main method not found", RegexOptions.IgnoreCase),
            Guide = new MistakeGuide(
                "A Kotlin program starts at a function called main, outside every class, and this file has none.",
                "The program builds, but there is nothing in it to start, so it does nothing.",
                "Add a function called main, with what the program should do in it - or, if this file is only part of a program, run the one that has main.",
                """
                fun start() {
                    println("hello")
                }

                fun main() {
                    start()
                }
                """),
        },
    ];
}
