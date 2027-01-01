namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// Kotlin written the way another language is, or with a word, a type or a pair of brackets left out: what the compiler says of each is
/// about the place its reading stopped, so each explanation here says what is written there instead.
/// </summary>
/// <remarks>Read before <see cref="KotlinGuides"/>, whose explanations of the same messages are for every other case.</remarks>
internal static class KotlinFormGuides
{
    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        KotlinGuides.Compile(@"^unresolved reference '(?:True|False|TRUE|FALSE)'",
            "Kotlin writes its two answers to a yes-or-no question in small letters: true and false. With a capital this is taken for the name of something, and nothing here has that name.",
            "Write true or false.",
            """
            fun main() {
                val done = true
                if (done) println("finished")
            }
            """),

        KotlinGuides.Compile(@"^unresolved reference '(?:None|nil|NULL|undefined)'",
            "Kotlin's word for nothing at all is null, in small letters. This is the word another language uses, and Kotlin takes it for a name it does not know.",
            "Write null - and give the variable a type that ends in ?, which says that it can hold null.",
            """
            fun main() {
                val nickname: String? = null
                println(nickname ?: "no nickname")
            }
            """),

        KotlinGuides.Compile(@"^unresolved reference '(?:let|const)'",
            "A variable is made with val or var in Kotlin. val is for one that keeps the value it is given, and var for one that changes.",
            "Start the line with val, or with var if the value changes later.",
            """
            fun main() {
                val total = 5
                println(total)
            }
            """),

        KotlinGuides.Compile(@"^unresolved reference 'not'",
            "Kotlin turns a test round with a ! straight before it: !done is true when done is false. The word not is taken for a name here.",
            "Write ! in place of not.",
            """
            fun main() {
                val done = false
                if (!done) println("still going")
            }
            """),

        KotlinGuides.Compile(@"^unresolved reference 'it'",
            "it is the name of the value a lambda is handed, and a lambda is written between { and }. Between ( and ) there is no lambda, so there is no it.",
            "Write the lambda in curly brackets, straight after the function's name.",
            """
            fun main() {
                val marks = listOf(35, 62)
                println(marks.filter { it >= 40 })
            }
            """),

        KotlinGuides.Compile(@"^unresolved reference '(?:Scanner|LocalDate|LocalTime|LocalDateTime|Duration|File|IOException|UUID|BigDecimal|BigInteger|Random|sqrt|abs|pow|floor|ceil|round|PI|min|max)'",
            "This name comes from a library, and a file only sees a library's names once it imports them. Kotlin knows a few by itself, such as println and listOf; the rest are named in an import at the top.",
            "Add the import that brings the name in, above everything else in the file.",
            """
            import kotlin.math.sqrt

            fun main() {
                println(sqrt(16.0))
            }
            """),

        KotlinGuides.Compile(@"^unresolved reference '(?:length|len|count)' on receiver of type '(?:Mutable)?(?:List|Map|Set)<|^unresolved reference '(?:length|len|count)' on receiver of type '(?:Array|\w+Array)",
            "How many things a list, a set, a map or an array holds is its size. length is asked of text.",
            "Write size.",
            """
            fun main() {
                val marks = listOf(35, 62)
                println(marks.size)
            }
            """),

        KotlinGuides.Compile(@"^unresolved reference '(?:size|len|count)' on receiver of type 'String'",
            "How many characters a piece of text has is its length. size is asked of a list, a set, a map or an array.",
            "Write length.",
            """
            fun main() {
                val word = "marks"
                println(word.length)
            }
            """),

        KotlinGuides.Compile(@"^unresolved reference '(?:add|remove|removeAt|clear)' on receiver of type '(?:Array|\w+Array)",
            "An array keeps the number of places it was made with, so nothing can be added to it or taken out. A list made with mutableListOf can grow and shrink.",
            "Make a mutable list in place of the array.",
            """
            fun main() {
                val marks = mutableListOf(35, 62)
                marks.add(71)
                println(marks)
            }
            """),

        KotlinGuides.Compile(@"^unresolved reference '(?:minus|times|div|rem|unaryMinus)' for operator '.+' on receiver of type 'String'",
            "This does arithmetic with a piece of text. Text is never a number to Kotlin, even when every character in it is a digit: only + works on it, and that joins.",
            "Turn the text into a number first, with toInt() or toDouble().",
            """
            fun main() {
                val typed = "5"
                println(typed.toInt() * 2)
            }
            """),

        KotlinGuides.Compile(@"^none of the following candidates is applicable:\s+fun plus\(other: Byte\)",
            "+ is asked of what stands on its left, and here that is a number. A number can only have another number added to it, so text after it is refused - though text with a number after it is joined.",
            "Put the number into the text: a $ and its name, inside the quotes, writes it there.",
            """
            fun main() {
                val count = 5
                println("$count marks")
            }
            """),

        KotlinGuides.Compile(@"^method 'iterator\(\)' is ambiguous",
            "A for loop goes through a range or a collection, one item at a time, and this is not one Kotlin can go through. A number by itself is the usual case: 3 is one value, and 1..3 is three.",
            "Give the loop a range - 1..3, or 0 until 3 for 0, 1 and 2 - or a collection.",
            """
            fun main() {
                for (turn in 1..3) {
                    println(turn)
                }
            }
            """),

        KotlinGuides.Compile(@"^syntax error: Expecting 'in'",
            "A for loop in Kotlin names a variable, then the word in, then what to go through. It has no loop with a start, a test and a step between semicolons, and no colon.",
            "Write for (item in items), or for (i in 0 until 3) to count.",
            """
            fun main() {
                for (count in 0 until 3) {
                    println(count)
                }
            }
            """),

        KotlinGuides.Compile(@"^syntax error: Expecting (?:a condition in parentheses|'\(' to open a loop range)",
            "What an if or a while tests, and what a for goes through, always stands in ( ) in Kotlin.",
            "Put ( ) round it.",
            """
            fun main() {
                val mark = 62
                if (mark >= 40) {
                    println("pass")
                }
            }
            """),

        KotlinGuides.Compile(@"^syntax error: Expecting '\('",
            "A function has ( ) after its name, even when it takes nothing. They are missing here, or a word Kotlin keeps for itself - fun - is used as a name.",
            "Write ( ) after the function's name.",
            """
            fun main() {
                println("hello")
            }
            """),

        KotlinGuides.Compile(@"^syntax error: Expecting '->'",
            "Each branch of a when is a value, an arrow and what to do for it. Here something else stands where the arrow goes: a colon or an = is how other languages write it.",
            "Write -> between the value and what to do.",
            """
            fun main() {
                val day = 1
                when (day) {
                    1 -> println("Monday")
                    else -> println("another day")
                }
            }
            """),

        KotlinGuides.Compile(@"^syntax error: Expecting 'catch' or 'finally'",
            "A try says what to do when something goes wrong in it, or what to do at the end whatever happened. This one has neither a catch nor a finally after it.",
            "Add a catch with the exception it deals with.",
            """
            fun main() {
                try {
                    println("five".toInt())
                } catch (error: NumberFormatException) {
                    println("that is not a number")
                }
            }
            """),

        KotlinGuides.Compile(@"^syntax error: Expecting member declaration",
            "Inside a class stand its val, var and fun, and this line does not start as one of those. static is the usual cause: Kotlin has no such word. What belongs to the class itself and not " +
            "to each object made from it goes in a companion object.",
            "Put it in a companion object, or start the line with val, var or fun.",
            """
            class Till {
                companion object {
                    fun opening() = 9
                }
            }

            fun main() {
                println(Till.opening())
            }
            """),

        KotlinGuides.Compile(@"^syntax error: (?:Expecting property name or receiver type|Name expected)",
            "A name was expected here, and what stands there cannot be one. Kotlin keeps some words for itself - class, object, fun, in, is, when, val and others - so nothing of the program's own can be called that.",
            "Choose another name.",
            """
            fun main() {
                val group = "A1"
                println(group)
            }
            """),

        KotlinGuides.Compile(@"^an explicit type is required on a value parameter",
            "Kotlin has to know what type of value each parameter takes, and it is written after the name: name, colon, type. It is not worked out from the calls, and it does not go before the name as in Java.",
            "Write a colon and the type after the parameter's name.",
            """
            fun twice(number: Int): Int {
                return number * 2
            }

            fun main() {
                println(twice(3))
            }
            """),

        KotlinGuides.Compile(@"^function '\w+' without a body must be abstract",
            "This function has a heading and nothing for it to do. Only an abstract class or an interface can leave that to the classes built on it.",
            "Give the function a body - or mark both it and its class abstract, for another class to fill in.",
            """
            abstract class Shape {
                abstract fun area(): Double
            }

            class Square(val side: Double) : Shape() {
                override fun area() = side * side
            }

            fun main() {
                println(Square(3.0).area())
            }
            """),

        KotlinGuides.Compile(@"^function '\w+' must have a body",
            "After its heading a function needs what it does: a block in { }, or = and one value. What this one gives back stands after a colon in Kotlin and not after an arrow.",
            "Write a colon before the type it gives back, and the { of its body on the same line.",
            """
            fun twice(number: Int): Int {
                return number * 2
            }

            fun main() {
                println(twice(3))
            }
            """),

        KotlinGuides.Compile(@"^type inference failed\. The value of the type parameter 'K'",
            "A map is asked for a value by one of its keys, and this asks with something that is not of the keys' type. A map from text to numbers is asked with text: it has no first, second or third place.",
            "Ask with a key of the map's own type.",
            """
            fun main() {
                val ages = mapOf("Ada" to 36)
                println(ages["Ada"])
            }
            """),

        KotlinGuides.Compile(@"^array literals outside of annotations are unsupported|^the feature ""collection literals""",
            "Square brackets with values in them make a list in Python and JavaScript. In Kotlin a function makes it: listOf, or mutableListOf for one that can change.",
            "Write listOf(...) with the same values.",
            """
            fun main() {
                val marks = listOf(35, 62)
                println(marks)
            }
            """),

        KotlinGuides.Compile(@"^variable expected",
            "What stands on the left of an = has to be somewhere a value can be kept, such as a variable or a place in a list. This is a value by itself, or what a call gives back, so there is nowhere to put anything.",
            "Put the variable on the left and its new value on the right - or use == if this is meant to compare the two.",
            """
            fun main() {
                val marks = mutableListOf(35, 62)
                marks[0] = 40
                println(marks)
            }
            """),

        KotlinGuides.Compile(@"^this variable must either have an explicit type or be initialized",
            "Kotlin works out a variable's type from the value it is given. This one is given none here, and no type is written either, so there is nothing to tell what it will hold.",
            "Give it a value on the same line, or write its type after its name.",
            """
            fun main() {
                val total: Int
                total = 5
                println(total)
            }
            """),

        KotlinGuides.Compile(@"^modifier 'const' is not applicable to 'local variable'",
            "const is for a value fixed when the program is built, outside every function. Inside a function a plain val already keeps the value it is given.",
            "Take const out, or move the line outside the function.",
            """
            const val RATE = 3

            fun main() {
                val hours = 2
                println(hours * RATE)
            }
            """),

        KotlinGuides.Compile(@"^'this' is not defined in this context|^no supertypes are accessible in this context",
            "this is the object a class's own function was called on, and super the part of it that comes from the class above. Outside a class there is no such object.",
            "Name the value that is meant - or move the function into the class.",
            """
            class Till(val opening: Int) {
                fun show() = println(this.opening)
            }

            fun main() {
                Till(9).show()
            }
            """),

        KotlinGuides.Compile(@"^type mismatch: inferred type is '\w+', but 'Throwable' was expected",
            "throw stops a function with an exception, and only an exception can be thrown. Text by itself is not one: it goes in the brackets of the exception, as its message.",
            "Throw an exception that holds the text.",
            """
            fun half(number: Int): Int {
                if (number < 0) throw IllegalArgumentException("the number must not be negative")
                return number / 2
            }

            fun main() {
                println(half(8))
            }
            """),

        KotlinGuides.Compile(@"^destructuring of type '.+' requires operator function 'component\d+\(\)'",
            "val (a, b) = ... takes a value apart, one name for each of its parts in turn. There are more names here than the value has parts: a Pair has two and a Triple has three.",
            "Write as many names as there are parts.",
            """
            fun main() {
                val (name, age) = Pair("Ada", 36)
                println(name + " is " + age)
            }
            """),
    ];
}
