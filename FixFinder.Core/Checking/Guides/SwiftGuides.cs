using System.Text.RegularExpressions;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// Swift's compile errors and warnings, and what stops a Swift program as it runs, each explained for someone new to programming.
/// </summary>
/// <remarks>
/// Every message matched here is one Swift 6.4.4, or a program it built, was seen to give. Every example is a whole program, and
/// SwiftLiveTests builds each one, fails on any warning, and runs it.
/// </remarks>
internal static class SwiftGuides
{
    private const string NothingRuns = "Swift refuses to build the program while this is wrong, so no part of it runs - not even the lines before this one.";

    private const string Crashes = "The program stops at this line, and nothing after it runs. do and catch cannot stop that: it is not an error a program can catch.";

    private static GuideEntry Compile(string pattern, string explanation, string fix, string example) => Entry("compile error", pattern, explanation, NothingRuns, fix, example);

    private static GuideEntry Warned(string pattern, string explanation, string why, string fix, string example) => Entry("compile warning", pattern, explanation, why, fix, example);

    private static GuideEntry Stopped(string type, string? pattern, string explanation, string fix, string example, string why = Crashes) => Entry(type, pattern, explanation, why, fix, example);

    private static GuideEntry Entry(string type, string? pattern, string explanation, string why, string fix, string example) => new()
    {
        ExceptionTypes = [type],
        Message = pattern is null ? null : new Regex(pattern, RegexOptions.IgnoreCase),
        Guide = new MistakeGuide(explanation, why, fix, example),
    };

    private const string Counted = """
        let marks = [60, 72]
        var total = 0
        for mark in marks {
            total += mark
        }
        print("total: \(total)")
        """;

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        // Names Swift does not know.
        Compile(@"^cannot find '(?:null|None|NULL|undefined)' in scope",
            "Other languages have a word of their own for no value at all. Swift's is nil, and only a value whose type ends in ? can be it.",
            "Write nil, and give what holds it a type with a ? after it.",
            """
            var name: String? = nil
            print(name ?? "nobody")
            name = "Ada"
            print(name ?? "nobody")
            """),

        Compile(@"^cannot find '(?:True|False|TRUE|FALSE)' in scope",
            "Swift's true and false are written in small letters. With a capital they are names it does not know.",
            "Write them in small letters.",
            """
            let passed = true
            if passed {
                print("well done")
            }
            """),

        Compile(@"^cannot find 'this' in scope",
            "Inside a type, other languages call the object itself this. Swift's word is self, and it can mostly be left out.",
            "Write self.",
            """
            class Counter {
                var count = 0

                func add() {
                    self.count += 1
                }
            }

            let counter = Counter()
            counter.add()
            print(counter.count)
            """),

        Compile(@"^cannot find '(?:println|printf|puts|echo|console|System|fmt)' in scope",
            "Showing something on the screen is done with print in Swift. This is another language's word for it.",
            "Write print, with what to show in brackets. \\( ) inside the quotes puts a value into the text.",
            """
            let name = "Ada"
            print("Hello, \(name)")
            """),

        Compile(@"^cannot find '(?:len|strlen|count)' in scope",
            "How many there are is not worked out by a function in Swift. A list, a text and a dictionary each know it themselves, as their count.",
            "Write .count after the list or the text.",
            """
            let marks = [60, 72]
            print(marks.count)
            print("Ada".count)
            """),

        Compile(@"^cannot find 'Math' in scope",
            "Java and JavaScript keep max, sqrt and the rest in something called Math. In Swift max, min and abs stand by themselves, and sqrt, pow, floor, ceil and round come with Foundation.",
            "Leave Math. out, and write import Foundation at the top for the ones that need it.",
            """
            import Foundation

            print(max(3, 7))
            print(sqrt(16.0))
            """),

        Compile(@"^cannot find (?:type )?'(?:sqrt|pow|floor|ceil|round|sin|cos|tan|log|log2|log10|exp|hypot|atan2|Date|DateFormatter|Calendar|TimeInterval|UUID|URL|Data|Thread|FileManager|NumberFormatter|JSONEncoder|JSONDecoder|ProcessInfo|Timer|Decimal)' in scope",
            "This name is in Foundation, the library that comes with Swift. Swift does not bring it in until the file asks for it.",
            "Write import Foundation at the top of the file.",
            """
            import Foundation

            print(sqrt(16.0))
            print(pow(2.0, 10.0))
            """),

        Compile(@"^cannot find 'range' in scope",
            "Python counts with range. Swift writes the two ends of the count with dots between them: 0..<3 is 0, 1 and 2, and 1...3 is 1, 2 and 3.",
            "Write the count with ..< or with ... between its two ends.",
            """
            for i in 0..<3 {
                print(i)
            }
            """),

        Compile(@"^cannot find type '(?:string|int|integer|long|boolean|bool|double|float|char|str|void)' in scope",
            "Swift's types all start with a capital letter: Int, Double, String, Bool, Character.",
            "Write the type with its capital.",
            """
            let name: String = "Ada"
            let passed: Bool = true
            print(name, passed)
            """),

        Compile(@"^cannot find type '",
            "This is written where a type goes, and nothing in the program or in Swift is a type of that name. It may be spelt another way, or never have been made.",
            "Check how the type is spelt, capitals too - or make it, with struct or class.",
            """
            struct Point {
                var x: Int
                var y: Int
            }

            let start: Point = Point(x: 1, y: 2)
            print(start.x + start.y)
            """),

        Compile(@"^cannot find '[^']+' in scope",
            "Nothing of this name can be seen from this line. It is spelt another way where it is made, it was never made, or it was made inside another function, loop or if and ended with it.",
            "Check how it is spelt, capitals too. A variable needed after a loop has to be made before the loop.",
            Counted),

        Compile(@"has no member '",
            "What is written after the dot is not something this kind of value has. It may be spelt another way, or be another language's word: Swift has count for how many, append to add to a list, and uppercased() for capitals.",
            "Check how it is spelt, and what this type calls it.",
            """
            var names = ["Ada", "Bob"]
            names.append("Cy")
            print(names.count)
            print(names[0].uppercased())
            """),

        // How a line is written.
        Compile(@"^consecutive statements on a line must be separated",
            "Swift came to the end of one thing and found another on the same line. Two things on a line is one cause. More often the line starts with another language's word, or a sign has a space on one side only.",
            "Put one thing on each line. A value is made with let, or var if it changes, and a function with func; - + ? and : have a space on each side.",
            """
            let count = 3
            var total = 10
            total = total - count
            print(total > 5 ? "many" : "few")
            """),

        Compile(@"^expected '\{' (?:after|or)",
            "What an if, an else or a loop does goes between { and }, even when it is one line. Swift came to the end of the test and found no {.",
            "Put { after the test and } after the last line that belongs to it. Two tests are joined with && or ||, and not with and or or.",
            """
            let count = 3
            if count > 2 && count < 5 {
                print("a few")
            } else {
                print("some other number")
            }
            """),

        Compile(@"^expected '\}'",
            "A { was opened and the file ended before its } came. Swift names the place where it gave up, which is usually the end of the file, and its note names the { that is still open.",
            "Put the } back where the block should end. Lining each } up with the line that opened it shows which one is missing.",
            """
            func greet() {
                for name in ["Ada", "Bob"] {
                    print("Hello, \(name)")
                }
            }

            greet()
            """),

        Compile(@"^extraneous '\}'",
            "There is a } here with no { left for it to close. Either it is one too many, or a { above it is missing.",
            "Take it out, or put back the { it was meant to close.",
            """
            func greet() {
                print("Hello")
            }

            greet()
            """),

        Compile(@"^expected (?:',' separator|'\)'|'\]')",
            "Inside brackets Swift expects a comma or the bracket that closes them, and found neither. Most often the closing bracket was left out.",
            "Count the brackets on the line: each ( needs its ) and each [ its ]. Items in a list have a comma between them.",
            """
            let marks = [60, 72, 90]
            print(max(marks[0], marks[1]))
            """),

        Compile(@"^unterminated string literal",
            "A text starts with a quote and has to end with one on the same line. This one does not.",
            "Put the closing quote where the text ends. A text of several lines starts and ends with three quotes.",
            """
            let name = "Ada"
            print("Hello, " + name)
            """),

        Compile(@"^single-quoted string literal",
            "Swift writes text, and a single letter too, between double quotes.",
            "Change each ' round the text to \".",
            """
            let name = "Ada"
            let first: Character = "A"
            print(name, first)
            """),

        Compile(@"^C-style for statement",
            "Swift has no for with a start, a test and a step between semicolons. Its for goes through a range, or a list.",
            "Write the numbers it should count through as a range: 0..<3 is 0, 1 and 2. stride counts down, or in steps.",
            """
            for i in 0..<3 {
                print(i)
            }
            for left in stride(from: 3, to: 0, by: -1) {
                print(left)
            }
            """),

        Compile(@"^expected 'in' after for-each pattern|^found an unexpected second identifier",
            "A Swift for loop says a name, then the word in, then what to go through.",
            "Write in between the name and the list.",
            Counted),

        Compile(@"^cannot find operator '(?:\+\+|--)' in scope",
            "Swift has no ++ and no --.",
            "Write += 1 or -= 1.",
            """
            var count = 0
            count += 1
            print(count)
            """),

        Compile(@"^cannot find operator '(?:=>|=<|<>|\.\.)' in scope",
            "This sign is not one of Swift's. At least is >=, at most is <=, not equal is !=, and a range is ... or ..<.",
            "Write the sign the way Swift has it.",
            """
            let mark = 40
            if mark >= 40 && mark != 100 {
                print("pass")
            }
            """),

        Compile(@"^use of '=' in a boolean context",
            "One = gives a name a value. Whether two things are the same is asked with two.",
            "Write == in the test.",
            """
            let count = 3
            if count == 3 {
                print("three")
            }
            """),

        Compile(@"^expected '->' after function parameter tuple",
            "What a function gives back is written after an arrow, and not after a colon.",
            "Write -> before the type.",
            """
            func double(_ number: Int) -> Int {
                return number * 2
            }

            print(double(4))
            """),

        Compile(@"^unnamed parameters must be written|^parameter requires an explicit type",
            "Swift has to be told what kind of value each parameter takes.",
            "Write a colon and the type after the parameter's name.",
            """
            func greet(name: String) {
                print("Hello, \(name)")
            }

            greet(name: "Ada")
            """),

        Compile(@"^'case' label in a 'switch' must have",
            "Each case of a switch has to do something. In C and Java an empty case goes on into the next one; in Swift it does not.",
            "Write values that share what they do in one case, with commas. Where nothing should happen, write break.",
            """
            for day in 5...7 {
                switch day {
                case 6, 7:
                    print("weekend")
                default:
                    print("weekday")
                }
            }
            """),

        Compile(@"^switch must be exhaustive",
            "A switch has to say what to do for every value there can be, and this one leaves some out.",
            "Add a case for each that is missing, or a default for all the rest.",
            """
            enum Light { case red, amber, green }

            func meaning(of light: Light) -> String {
                switch light {
                case .red: return "stop"
                case .amber: return "wait"
                case .green: return "go"
                }
            }

            print(meaning(of: .amber))
            """),

        Compile(@"^unlabeled 'break' is only allowed|^'(?:break|continue)' is only allowed",
            "break leaves a loop or a switch, and there is none round this line.",
            "Put it inside the loop it should leave. To leave a function, write return.",
            """
            for mark in [60, 20, 90] {
                if mark < 40 {
                    break
                }
                print(mark)
            }
            """),

        Compile(@"^return invalid outside of a func",
            "return gives a value back from a function, and this line is not inside one.",
            "Put it in the function, or use print to show the value.",
            """
            func double(_ number: Int) -> Int {
                return number * 2
            }

            print(double(4))
            """),

        // let, var, and what may change.
        Compile(@"'self' is immutable",
            "A method of a struct cannot change the struct's own values unless it says it will.",
            "Write mutating before func.",
            """
            struct Counter {
                var count = 0

                mutating func add() {
                    count += 1
                }
            }

            var counter = Counter()
            counter.add()
            print(counter.count)
            """),

        Compile(@"is a 'let' constant|^immutable value '",
            "let gives a name its value once, for good. A function's parameters are the same: the function cannot give them new values. This line tries to.",
            "Make the name with var if it has to change. For a parameter, make a var of your own from it first.",
            """
            var total = 0
            total += 5
            print(total)

            func countdown(from start: Int) {
                var left = start
                while left > 0 {
                    print(left)
                    left -= 1
                }
            }

            countdown(from: 2)
            """),

        Compile(@"before being initialized",
            "The name was made with a type and no value, and this line reads it or adds to it before it has been given one.",
            "Give it a value where it is made: 0 for a total, [] for a list.",
            Counted),

        Compile(@"^invalid redeclaration of",
            "let and var make a new name. This one is made already in the same place.",
            "Leave out let or var to give the old name a new value, or call the new one something else.",
            """
            var total = 5
            total = 10
            print(total)
            """),

        // Values of the wrong type.
        Compile(@"^binary operator '\+' cannot be applied to operands of type '(?:String' and '(?:Int|Double)|(?:Int|Double)' and 'String)'",
            "+ joins two texts or adds two numbers. It does not do one of each.",
            "Put the number into the text with \\( ), or make text of it with String( ).",
            """
            let age = 36
            print("age: \(age)")
            print("age: " + String(age))
            """),

        Compile(@"^binary operator '[^']+' cannot be applied to operands of type '(?:Int' and 'Double|Double' and 'Int)'",
            "Swift never mixes whole numbers with ones that have a fraction by itself.",
            "Make a Double of the whole number with Double( ).",
            """
            let count = 3
            let price = 2.5
            print(Double(count) * price)
            """),

        Compile(@"^binary operator '(?:==|!=)' cannot be applied",
            "These two values are of different types, and Swift compares a value only with one of its own type. The text \"42\" and the number 42 are not the same thing.",
            "Turn one into the type of the other: Int( ) makes a number of text, or nil when it says none.",
            """
            let typed = "42"
            if Int(typed) == 42 {
                print("yes")
            }
            """),

        Compile(@"^binary operator '",
            "The sign on this line does not work on values of these two types.",
            "Check what type each side is, and turn one into the other's: Int( ), Double( ) and String( ) do it.",
            """
            print(String(repeating: "-", count: 10))
            print(Double(7) / 2.0)
            """),

        Compile(@"^'nil' (?:cannot be assigned to type|cannot initialize specified type|is incompatible with return type|is not compatible)",
            "nil means there is no value, and this type always has one. Only a type with a ? after it can be nil.",
            "Write a ? after the type, and then say what to do when there is nothing, with if let or ??.",
            """
            func find(_ name: String) -> Int? {
                return name == "Ada" ? 36 : nil
            }

            print(find("Bob") ?? "no age")
            """),

        Compile(@"^value of optional type '[^']+' must be unwrapped",
            "This value may be nil, which is no value at all, so Swift does not let it be used as if it were there. What a dictionary gives, what Int( ) makes of text and what readLine() reads are all like this.",
            "Open it with if let, which runs only when there is a value, or say with ?? what to use when there is none.",
            """
            let ages = ["Ada": 36]
            if let age = ages["Ada"] {
                print(age + 1)
            }
            print((ages["Bob"] ?? 0) + 1)
            """),

        Compile(@"^optional type '[^']+' cannot be used as a boolean",
            "A test needs something that is true or false. A value that may be missing is neither.",
            "Ask whether it is there, with != nil - or open it with if let.",
            """
            let name: String? = "Ada"
            if name != nil {
                print("there is a name")
            }
            if let name {
                print(name)
            }
            """),

        Compile(@"cannot be used as a boolean",
            "A test needs something that is true or false. In C and Python a number will do, with 0 for false. In Swift it will not.",
            "Write the comparison out, with != 0 or > 0 after the number.",
            """
            let count = 3
            if count != 0 {
                print("some")
            }
            """),

        Compile(@"^initializer for conditional binding must have Optional type",
            "if let asks whether there is a value, and this one is always there, so there is nothing to ask.",
            "Use the value as it is. if let is for a type with a ? after it.",
            """
            let count = 3
            print(count)
            if let number = Int("42") {
                print(number)
            }
            """),

        Compile(@"^cannot convert value of type '\(\)'",
            "The function called here gives nothing back, so there is no value to keep.",
            "Have the function give its answer back with return, and say its type after ->.",
            """
            func double(_ number: Int) -> Int {
                return number * 2
            }

            let doubled = double(4)
            print(doubled)
            """),

        Compile(@"^cannot convert (?:value|return expression) of type|^cannot assign value of type",
            "The value is of one type and what it is given to takes another. Text with digits in it is not a number, and a whole number is not a Double.",
            "Give a value of the type that is asked for, or turn this one into it: Int( ), Double( ) and String( ) do that. Int( ) of a text gives nil when it is no number.",
            """
            let typed = "20"
            let age: Int = Int(typed) ?? 0
            let price: Double = Double(age) * 1.5
            print("price: " + String(price))
            """),

        Compile(@"^heterogeneous collection literal",
            "The items written here are of different types. A list in Swift holds items of one.",
            "Keep values of different types in a struct, with a name for each. [Any] holds them all, and then each has to be turned back before it can be used.",
            """
            struct Student {
                let name: String
                let mark: Int
            }

            let ada = Student(name: "Ada", mark: 72)
            print(ada.name, ada.mark)
            """),

        Compile(@"^empty collection literal requires an explicit type",
            "An empty list says nothing about what it will hold, so Swift cannot tell its type.",
            "Write the type: [Int] for a list of whole numbers, [String: Int] for a dictionary.",
            """
            var marks: [Int] = []
            marks.append(60)
            var ages: [String: Int] = [:]
            ages["Ada"] = 36
            print(marks.count, ages.count)
            """),

        Compile(@"^dictionary of type '[^']+' cannot be",
            "A dictionary is written with a key, a colon and a value for each thing in it. This is written as a list.",
            "Write each as key: value. An empty dictionary is [:].",
            """
            let ages: [String: Int] = ["Ada": 36, "Bob": 41]
            print(ages["Ada"] ?? 0)
            """),

        Compile(@"'subscript\(_:\)' is unavailable: cannot subscript String",
            "The letters of a text take up different amounts of room, so Swift does not give the third one for [2]. A place in a text is counted out from its start.",
            "Use first, prefix or dropFirst where they do, or make a list of the letters with Array( ).",
            """
            let name = "Grace"
            print(name.first ?? "-")
            print(name.prefix(3))
            let letters = Array(name)
            print(letters[2])
            """),

        Compile(@"^'%' is unavailable",
            "% gives what is left over when one whole number is divided by another. Numbers with a fraction have a method for it.",
            "Write truncatingRemainder(dividingBy:).",
            """
            let length = 7.5
            print(length.truncatingRemainder(dividingBy: 2))
            print(7 % 2)
            """),

        // Calls.
        Compile(@"^missing argument for parameter",
            "The function takes a value this call does not give it.",
            "Give every value the function asks for, in its order. A parameter with = and a value where it is made may be left out.",
            """
            func area(width: Int, height: Int = 1) -> Int {
                return width * height
            }

            print(area(width: 3, height: 4))
            print(area(width: 3))
            """),

        Compile(@"^extra(?:neous)? arguments? (?:in call|at position)",
            "This call gives the function more than it takes.",
            "Take out what the function does not ask for, or add a parameter for it.",
            """
            func double(_ number: Int) -> Int {
                return number * 2
            }

            print(double(4))
            """),

        Compile(@"argument labels?|^argument '[^']+' must precede",
            "In a call Swift writes each parameter's name before its value, in the order the function has them. A parameter made with _ before it has no name in the call.",
            "Write the names as the function has them, each with a colon.",
            """
            func area(width: Int, height: Int) -> Int {
                return width * height
            }

            func double(_ number: Int) -> Int {
                return number * 2
            }

            print(area(width: 3, height: 4))
            print(double(5))
            """),

        Compile(@"to an inout parameter requires explicit '&'",
            "This function changes the variable it is given. Swift wants the call to say so too.",
            "Write & before the variable.",
            """
            func addOne(to number: inout Int) {
                number += 1
            }

            var count = 1
            addOne(to: &count)
            print(count)
            """),

        // Functions that give something back.
        Compile(@"^missing return in",
            "The function says it gives a value back, and there is a way through it that reaches the end without doing so.",
            "Put a return at the end, or an else for the case the others leave out.",
            """
            func sign(_ number: Int) -> String {
                if number > 0 {
                    return "positive"
                } else if number < 0 {
                    return "negative"
                }
                return "zero"
            }

            print(sign(0))
            """),

        Compile(@"^unexpected non-void return value in void function",
            "The function gives a value back and its heading does not say so.",
            "Write -> and the type of the value after the function's brackets.",
            """
            func double(_ number: Int) -> Int {
                return number * 2
            }

            print(double(4))
            """),

        Compile(@"^'guard' body must not fall through",
            "guard is for leaving early: when its test fails, what is in its else has to leave the function or the loop. This one goes on.",
            "End the else with return, throw, break or continue.",
            """
            func half(_ number: Int) -> Int? {
                guard number % 2 == 0 else {
                    return nil
                }
                return number / 2
            }

            print(half(8) ?? "odd")
            """),

        // Errors.
        Compile(@"^call can throw but is not marked with 'try'",
            "This function can throw an error, and Swift wants every call of it to say so.",
            "Write try before the call, inside a do with a catch for when it fails.",
            """
            enum BankError: Error { case tooLittle }

            func take(_ amount: Int) throws -> Int {
                if amount > 100 { throw BankError.tooLittle }
                return 100 - amount
            }

            do {
                print(try take(30))
            } catch {
                print("not enough")
            }
            """),

        Compile(@"^errors thrown from here are not handled|^error is not handled because",
            "An error thrown here has nowhere to go: no catch is round it, and the function does not say that it throws.",
            "Put it in a do with a catch. Or write throws after the function's brackets, and then its callers deal with it.",
            """
            enum BankError: Error { case tooLittle }

            func take(_ amount: Int) throws -> Int {
                if amount > 100 { throw BankError.tooLittle }
                return 100 - amount
            }

            func show() {
                do {
                    print(try take(300))
                } catch {
                    print("not enough")
                }
            }

            show()
            """),

        Compile(@"'async' call in a function that does not support concurrency|^expression is 'async' but is not marked with 'await'",
            "An async function may have to wait, and only code that may wait too can call it.",
            "Write await before the call, and async after the brackets of the function it is in.",
            """
            func load() async -> Int {
                return 42
            }

            func show() async {
                print(await load())
            }

            await show()
            """),

        // Types of your own.
        Compile(@"^class '[^']+' has no initializers",
            "A class with values that have nothing to start from needs an init that gives them one. Swift writes that for a struct and not for a class.",
            "Write an init that gives each of them its value, or give them one where they are made.",
            """
            class Student {
                let name: String
                var mark = 0

                init(name: String) {
                    self.name = name
                }
            }

            print(Student(name: "Ada").name)
            """),

        Compile(@"without initializing all stored properties",
            "An init has to give every value of the object something, and this one ends with one left out.",
            "Give it its value in the init: self.name = name.",
            """
            struct Point {
                let x: Int
                let y: Int

                init(both: Int) {
                    x = both
                    y = both
                }
            }

            print(Point(both: 3).y)
            """),

        Compile(@"not initialized at super\.init call",
            "A class gives its own values first and then calls super.init, which sets up the rest. Here super.init comes before one of them has its value.",
            "Move super.init below the lines that give this class's own values.",
            """
            class Animal {
                let name: String
                init(name: String) { self.name = name }
            }

            class Dog: Animal {
                let breed: String

                init(name: String, breed: String) {
                    self.breed = breed
                    super.init(name: name)
                }
            }

            print(Dog(name: "Rex", breed: "Collie").breed)
            """),

        Compile(@"within property initializer",
            "A value written beside a property is worked out before the object is there, so it cannot use the object's other values.",
            "Make it a value worked out when it is asked for, with { } after its type - or set it in init.",
            """
            struct Weather {
                let celsius = 20
                var fahrenheit: Int { celsius * 9 / 5 + 32 }
            }

            print(Weather().fahrenheit)
            """),

        Compile(@"^overriding declaration requires an 'override' keyword",
            "The class above this one has a method of the same name. Swift wants it said that this one takes its place.",
            "Write override before func.",
            """
            class Animal {
                func sound() -> String { return "..." }
            }

            class Dog: Animal {
                override func sound() -> String { return "Woof" }
            }

            print(Dog().sound())
            """),

        Compile(@"does not conform to protocol '(?:Equatable|Hashable|Comparable)'|requires that '[^']+' conform to '(?:Equatable|Hashable|Comparable)'",
            "Values of a type can be compared with ==, kept in a Set or put in order only when the type says so.",
            "Write : Equatable, : Hashable or : Comparable after the type's name. For a struct whose parts can all be compared, Swift writes the rest of the first two. " +
            "A function for any type T says it as <T: Comparable>.",
            """
            struct Point: Hashable {
                let x: Int
                let y: Int
            }

            func larger<T: Comparable>(_ a: T, _ b: T) -> T {
                return a > b ? a : b
            }

            print(Point(x: 1, y: 2) == Point(x: 1, y: 2))
            print(larger(3, 7))
            """),

        Compile(@"does not conform to protocol",
            "The type says it does everything the protocol asks for, and one of those things is missing or is written differently.",
            "Write each function and value the protocol names, with the same name and the same types.",
            """
            protocol Shape {
                func area() -> Double
            }

            struct Square: Shape {
                let side: Double
                func area() -> Double { return side * side }
            }

            print(Square(side: 2).area())
            """),

        Compile(@"is inaccessible due to '",
            "This part of the type is marked private, so only the type's own code can use it.",
            "Use one of the type's functions that gives the value. private(set) lets everyone read it and only the type change it.",
            """
            class Account {
                private(set) var balance = 0
                func add(_ amount: Int) { balance += amount }
            }

            let account = Account()
            account.add(50)
            print(account.balance)
            """),

        Compile(@"^static member '[^']+' cannot be used on instance",
            "A static part belongs to the type itself, and not to each object made from it.",
            "Write the type's name before the dot.",
            """
            struct Maths {
                static let pi = 3.14
            }

            print(Maths.pi)
            """),

        Compile(@"^extensions must not contain stored properties",
            "An extension adds functions and worked-out values to a type, and cannot add something for each object to keep.",
            "Put the value in the type itself, or make it one that is worked out, with { }.",
            """
            struct Square {
                var side = 2
            }

            extension Square {
                var area: Int { side * side }
            }

            print(Square().area)
            """),

        Compile(@"expected to be an instance of a class",
            "=== asks whether two names hold the very same object, which only objects of a class can be asked.",
            "Write == to compare two values.",
            """
            let name = "Ada"
            if name == "Ada" {
                print("hello")
            }
            """),

        // Numbers written down that do not fit, and sums that are known to go wrong.
        Compile(@"results in an overflow|overflows when stored into",
            "This number is larger, or smaller, than its type holds. Int8 holds -128 to 127, a UInt holds nothing below 0, and the largest Int is Int.max.",
            "Use a type that holds it: Int for whole numbers, Double for very large ones.",
            """
            let small: Int = 200
            print(small)
            print(Int.max)
            print(Double(Int.max) + 1)
            """),

        Compile(@"^division by zero",
            "Nothing can be split into 0 parts, so this has no answer. Swift worked the line out while building it.",
            "Divide by something else, and check that it is not 0 when it is not known in advance.",
            """
            let people = 4
            if people != 0 {
                print(12 / people)
            }
            """),

        Compile(@"^entry point must be defined",
            "A Swift program made of several files starts at the top of the one called main.swift, or at a type marked @main. None of these files is either.",
            "Put the lines that start the program in a file called main.swift.",
            """
            func greet() {
                print("Hello")
            }

            greet()
            """),

        // Warnings.
        Warned(@"was never mutated",
            "This was made with var, which is for a value that changes, and nothing changes it.",
            "The program runs the same. let says to whoever reads it, and to Swift, that it stays as it is.",
            "Write let in place of var - or change it where it should have been changed.",
            """
            let price = 10
            print(price)
            """),

        Warned(@"was never used|was written to, but never read|was defined but never used",
            "A name is given a value here and nothing in the program looks at it.",
            "Often another name was meant, or the line that should use this one is missing.",
            "Use it where it was meant to be used, or take it out. _ stands for something not needed.",
            Counted),

        Warned(@"^result of|is unused$",
            "Something is worked out here, and nothing is done with the answer.",
            "The line changes nothing. sorted() gives a new list and leaves the old one as it was, for one.",
            "Keep the answer in a name or use it where it is worked out.",
            """
            let marks = [72, 60]
            let inOrder = marks.sorted()
            print(inOrder)
            """),

        Warned(@"^comparing non-optional value|^'is' test is always|^checking a value with optional type",
            "This asks something whose answer is already certain from the types alone.",
            "The test decides nothing, so one of its two ways is never taken.",
            "Take the test out, or ask about the value it was meant for.",
            """
            let name: String? = nil
            if name == nil {
                print("no name")
            }
            """),

        Warned(@"debug description for an optional|implicitly coerced from",
            "This value may be nil, and is shown as it is kept: Optional(\"Ada\") and not Ada.",
            "What is printed is not what was meant.",
            "Open it with if let first, or say with ?? what to show when there is nothing.",
            """
            let name: String? = "Ada"
            print("Hello, \(name ?? "nobody")")
            """),

        Warned(@"^left side of nil coalescing",
            "?? gives its right side when its left side is nil, and the left side here never is.",
            "What is written after ?? is never used.",
            "Take out ?? and what comes after it.",
            """
            let count = 3
            print(count)
            """),

        Warned(@"^(?:forced )?cast from .* always fails",
            "A value of this type can never be turned into that one with as. as only says what something already is.",
            "as! stops the program here, and as? gives nil every time.",
            "Make a new value of the other type: Int( ) makes a number of text.",
            """
            let typed = "42"
            if let number = Int(typed) {
                print(number + 1)
            }
            """),

        Warned(@"^conditional (?:cast|downcast) from .* always succeeds|^conditional downcast",
            "The value is of this type already, so as? has nothing to ask.",
            "The program runs the same, and the nil it gives back is never there.",
            "Take out as? and the type after it.",
            """
            let count: Int = 3
            print(count)
            """),

        Warned(@"^(?:case|literal value) is already handled",
            "An earlier case takes this value already.",
            "What this case does never happens.",
            "Take one of the two out, or give this one the value it was meant for.",
            """
            for day in 1...3 {
                switch day {
                case 1: print("Monday")
                case 2: print("Tuesday")
                default: print("another day")
                }
            }
            """),

        Warned(@"^will never be executed|^switch condition evaluates to a constant",
            "Swift worked out that the program can never get to this code: what stands above it always leaves first, or its test always goes the other way.",
            "Whatever it was meant to do does not happen.",
            "Move it above the line that leaves, or check the test that leads to it.",
            """
            func half(_ number: Int) -> Int {
                print("halving \(number)")
                return number / 2
            }

            print(half(8))
            """),

        Warned(@"'catch' block is unreachable|^no calls to throwing functions",
            "Nothing in here can throw an error, so there is none to catch.",
            "The program runs the same. It may be that the call that can fail was left out.",
            "Take out try, do and catch, or put in the call that can throw.",
            """
            func double(_ number: Int) -> Int {
                return number * 2
            }

            print(double(4))
            """),

        Warned(@"will be immediately deallocated",
            "A weak name does not keep its object. Nothing else holds this one, so it is gone as soon as it is made.",
            "The name is nil on the very next line.",
            "Keep the object in an ordinary let or var first.",
            """
            class Window {
                var title = "main"
            }

            let window = Window()
            weak var shown = window
            print(shown?.title ?? "gone")
            """),

        Warned(@"has duplicate entries",
            "A dictionary holds one value for each key, and this key is written twice.",
            "Swift stops the program here with \"Dictionary literal contains duplicate keys\".",
            "Take one of the two out, or give it the key it was meant for.",
            """
            let ages = ["Ada": 36, "Bob": 41]
            print(ages.count)
            """),

        // What stops a program as it runs.
        Stopped("Fatal error", @"^Division by zero",
            "A whole number was divided by 0, or the rest of such a division was asked for. Neither has an answer.",
            "Check the number on the bottom first, and decide what the answer should be when it is 0. The count of an empty list is the usual way it comes to be 0.",
            """
            let marks: [Int] = []
            let average = marks.isEmpty ? 0 : marks.reduce(0, +) / marks.count
            print(average)
            """),

        Stopped("Fatal error", @"^(?:Index|Array index|Negative Array index) (?:is )?out of range",
            "The program asked a list for a position it does not have. Positions start at 0, so the last one is one less than the count, and an empty list has none at all.",
            "Keep the position below the count: a range written with ..< stops before it, and one written with ... goes one too far. A list that has lost an item has one position fewer.",
            """
            var marks = [30, 60, 20, 90]
            marks.removeAll { $0 < 50 }
            for i in 0..<marks.count {
                print(marks[i])
            }
            """),

        Stopped("Fatal error", @"^String index is out of bounds",
            "The program counted past the end of a text.",
            "Check the text's count first, or use prefix, which stops at the end by itself.",
            """
            let name = "Ada"
            print(name.prefix(5))
            """),

        Stopped("Fatal error", @"^Unexpectedly found nil while (?:implicitly )?unwrapping",
            "! says that a value is there, and this one was nil. Int( ) gives nil for text that is no number, a dictionary for a key it does not have, and readLine() at the end of the input. " +
            "A type written with ! after it does the same wherever it is used.",
            "Open the value with if let or guard let, or say with ?? what to use when there is nothing.",
            """
            let typed = "abc"
            if let number = Int(typed) {
                print(number + 1)
            } else {
                print("that is not a number")
            }
            """),

        Stopped("Fatal error", @"^Range requires lowerBound",
            "A range was made whose end is smaller than its start. 1...count does that when count is 0.",
            "Use 0..<count, which is empty for 0, or stride, which goes round no times when the end comes first.",
            """
            let count = 0
            for i in stride(from: 1, through: count, by: 1) {
                print(i)
            }
            print("done")
            """),

        Stopped("Fatal error", @"^Can't remove (?:first|last)",
            "The program took an item from a list with nothing in it.",
            "Check isEmpty first. popLast() gives nil when there is nothing.",
            """
            var waiting = ["Ada"]
            while let next = waiting.popLast() {
                print(next)
            }
            """),

        Stopped("Fatal error", @"^Can't construct Array with count < 0",
            "A list was asked for with fewer than 0 items.",
            "Check how the number was worked out. max(0, n) never goes below 0.",
            """
            let wanted = 2 - 5
            let gaps = Array(repeating: 0, count: max(0, wanted))
            print(gaps.count)
            """),

        Stopped("Fatal error", @"^(?:Negative value is not representable|Not enough bits to represent)",
            "A number was turned into a type that does not hold it. Int8 holds -128 to 127, and a UInt nothing below 0.",
            "Use Int. Where a smaller type is needed, Int8(exactly: ) gives nil for a number it does not hold.",
            """
            let size = 200
            print(Int8(exactly: size) ?? 0)
            """),

        Stopped("Fatal error", @"^Double value cannot be converted to Int",
            "A number with a fraction was made into a whole number, and it was not one: 0.0 / 0.0 gives nan, which is no number, and 5.0 / 0.0 gives inf.",
            "Check what it was divided by first, or ask isFinite before turning it into an Int.",
            """
            let marks: [Double] = []
            let mean = marks.reduce(0, +) / Double(marks.count)
            print(mean.isFinite ? Int(mean) : 0)
            """),

        Stopped("Fatal error", @"^D(?:uplicate values for key|ictionary literal contains duplicate keys)",
            "A dictionary was made from pairs, and two of them had the same key. It holds one value for each.",
            "Say which to keep, with uniquingKeysWith, or take the second one out.",
            """
            let pairs = [("a", 1), ("a", 2)]
            let totals = Dictionary(pairs, uniquingKeysWith: +)
            print(totals["a"] ?? 0)
            """),

        Stopped("Fatal error", @"^'try!' expression unexpectedly raised",
            "try! says that a call cannot fail, and it did: it threw an error.",
            "Use try inside a do, with a catch for when it fails.",
            """
            enum BankError: Error { case tooLittle }

            func take(_ amount: Int) throws -> Int {
                if amount > 100 { throw BankError.tooLittle }
                return 100 - amount
            }

            do {
                print(try take(300))
            } catch {
                print("not enough")
            }
            """),

        Stopped("Fatal error", @"^Error raised at top level",
            "A call threw an error and nothing caught it, so it reached the top of the program.",
            "Put the call in a do, with a catch that says what to do when it fails.",
            """
            enum BankError: Error { case tooLittle }

            func take(_ amount: Int) throws -> Int {
                if amount > 100 { throw BankError.tooLittle }
                return 100 - amount
            }

            do {
                print(try take(300))
            } catch {
                print("not enough")
            }
            """, "The program stops there, and nothing after it runs."),

        Stopped("Fatal error", @"^Attempted to (?:read|retain) an unowned reference",
            "An unowned name does not keep its object, and says the object will always be there. It was gone when the program looked.",
            "Use weak, which becomes nil when the object goes, and check it - or keep the object for as long as it is needed.",
            """
            class Owner {
                let name = "Ada"
            }

            var owner: Owner? = Owner()
            weak var seen = owner
            owner = nil
            print(seen?.name ?? "gone")
            """),

        Stopped("Fatal error", null,
            "The program stopped itself here, with a check of its own or with fatalError. The words after \"Fatal error\" say what was wrong.",
            "Read what it says, and follow the values back to where they came from.",
            """
            func day(_ number: Int) -> String {
                switch number {
                case 1: return "Monday"
                case 2: return "Tuesday"
                default: return "no such day"
                }
            }

            print(day(9))
            """),

        Stopped("Precondition failed", null,
            "The function checks what it is given with precondition, and what this call gave it did not pass.",
            "Give it a value it takes. The message after \"Precondition failed\" says what it wanted, when the program wrote one.",
            """
            func share(_ total: Int, among people: Int) -> Int {
                precondition(people > 0, "there has to be someone to share with")
                return total / people
            }

            print(share(12, among: 4))
            """),

        Stopped("Assertion failed", null,
            "An assert says what should be true at this line, and here it was not.",
            "Find out how the value came to be wrong. assert only checks in a program built for testing it, as Axiom builds it: one built to run fast leaves it out.",
            """
            func share(_ total: Int, among people: Int) -> Int {
                assert(people > 0, "there has to be someone to share with")
                return total / people
            }

            print(share(12, among: 4))
            """),

        Stopped("Swift runtime failure", @"arithmetic overflow",
            "The answer to a sum did not fit its type. The largest Int is a little over 9 million million million, and a UInt holds nothing below 0.",
            "Use Double for very large answers, and Int for ones that can go below 0. addingReportingOverflow says whether a sum fitted.",
            """
            var factorial = 1.0
            for n in 1...25 {
                factorial *= Double(n)
            }
            print(factorial)
            """),

        Stopped("Stack overflow", null,
            "Each call takes some room until it ends, and a function kept calling itself until there was none left.",
            "Give the function a case where it does not call itself, and have each call come nearer to it.",
            """
            func countdown(_ n: Int) {
                if n <= 0 { return }
                print(n)
                countdown(n - 1)
            }

            countdown(3)
            """, "The program stops, and nothing after it runs."),

        Stopped("Could not cast", null,
            "as! says what type a value is, and the value was of another.",
            "Use as? with if let, which goes on only when the value is of that type.",
            """
            let things: [Any] = [1, "two"]
            for thing in things {
                if let number = thing as? Int {
                    print(number + 1)
                }
            }
            """),

        Stopped("Fatal access conflict", null,
            "Something was read or changed while another part of the program was in the middle of changing it: a variable passed with & and used inside the function too, for one.",
            "Take a copy first and work on that, or use only the parameter inside the function.",
            """
            var step = 1

            func add(_ number: inout Int, by amount: Int) {
                number += amount
            }

            let amount = step
            add(&step, by: amount)
            print(step)
            """),
    ];
}
