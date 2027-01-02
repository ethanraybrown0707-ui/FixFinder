namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// Swift's examples for the checks shared by every language. Each is a whole program, built with Swift 6.4.4 with no error and no warning,
/// and run.
/// </summary>
internal static partial class EveryLanguagePatternGuides
{
    public static IReadOnlyList<GuideEntry> Swift { get; } =
    [
        MirrorIndex("logic-swift-mirror-index",
            """
            func backwards(_ word: [String]) -> String {
                var turned = ""
                for i in 0..<word.count {
                    turned += word[word.count - 1 - i]
                }
                return turned
            }

            print(backwards(["a", "b", "c"]))
            """),

        ResetInLoop("logic-swift-reset-in-loop",
            """
            let marks = [70, 80, 90]
            var total = 0
            for mark in marks {
                total += mark
            }
            print(total)
            """),

        BestStartsAtZero("logic-swift-best-starts-at-zero", "an array",
            """
            func warmest(_ temperatures: [Int]) -> Int {
                var best = temperatures[0]
                for temperature in temperatures {
                    if temperature > best {
                        best = temperature
                    }
                }
                return best
            }

            print(warmest([-7, -3, -9]))
            """),

        CopiedLine("logic-swift-copied-line",
            """
            struct Box {
                let width: Int
                let height: Int
            }

            let box = Box(width: 3, height: 8)
            var width = 0
            var height = 0
            width = box.width
            height = box.height
            print(width * height)
            """),

        WrongValueUsed("logic-swift-wrong-value-used",
            """
            func average(_ marks: [Int]) -> Int {
                let total = marks.reduce(0, +)
                let average = total / marks.count
                return average
            }

            print(average([70, 80, 90]))
            """),

        BinarySearch("logic-swift-binary-search",
            """
            func find(_ items: [Int], _ wanted: Int) -> Int {
                var low = 0
                var high = items.count - 1
                while low <= high {
                    let middle = (low + high) / 2
                    if items[middle] == wanted {
                        return middle
                    } else if items[middle] < wanted {
                        low = middle + 1
                    } else {
                        high = middle - 1
                    }
                }
                return -1
            }

            print(find([1, 3, 5, 7], 7))
            """),

        WrongList("logic-swift-wrong-list",
            """
            func bucketSort(_ items: [Int], _ largest: Int) -> [Int] {
                var counts = Array(repeating: 0, count: largest)
                for item in items {
                    counts[item] += 1
                }
                var sorted: [Int] = []
                for (i, count) in counts.enumerated() {
                    for _ in 0..<count { sorted.append(i) }
                }
                return sorted
            }

            print(bucketSort([3, 1, 2, 1], 5))
            """),

        SwapLosesValue("logic-swift-swap-loses-value",
            """
            var first = 1
            var second = 2
            let held = first
            first = second
            second = held
            print(first, second)
            """),

        RecursionNeverStops("logic-swift-recursion-never-stops",
            """
            func factorial(_ n: Int) -> Int {
                if n <= 1 {
                    return 1
                }
                return n * factorial(n - 1)
            }

            print(factorial(5))
            """),

        NewNodeLost("logic-swift-new-node-lost",
            """
            final class Node {
                let value: Int
                var left: Node?
                var right: Node?

                init(_ value: Int) {
                    self.value = value
                }
            }

            @discardableResult
            func insert(_ node: Node?, _ value: Int) -> Node {
                guard let node = node else { return Node(value) }
                if value < node.value {
                    node.left = insert(node.left, value)
                } else {
                    node.right = insert(node.right, value)
                }
                return node
            }

            let root = insert(nil, 5)
            insert(root, 3)
            insert(root, 8)
            print(root.left?.value ?? 0)
            """),

        MemoNeverKept("logic-swift-memo-never-kept",
            """
            var known: [Int: Int] = [:]

            func fib(_ n: Int) -> Int {
                if n < 2 {
                    return n
                }
                if let answer = known[n] {
                    return answer
                }
                let answer = fib(n - 1) + fib(n - 2)
                known[n] = answer
                return answer
            }

            print(fib(20))
            """),

        VisitedNeverAdded("logic-swift-visited-never-added",
            """
            let graph = [[1], [2], [0, 3], []]
            var visited = Set<Int>()

            func reach(_ node: Int) -> Int {
                if visited.contains(node) {
                    return 0
                }
                visited.insert(node)
                var count = 1
                for next in graph[node] {
                    count += reach(next)
                }
                return count
            }

            print(reach(0))
            """),

        HalvingNeverStops("logic-swift-halving-never-stops",
            """
            func merge(_ left: [Int], _ right: [Int]) -> [Int] {
                var merged: [Int] = []
                var i = 0
                var j = 0
                while i < left.count && j < right.count {
                    if left[i] <= right[j] {
                        merged.append(left[i])
                        i += 1
                    } else {
                        merged.append(right[j])
                        j += 1
                    }
                }
                return merged + left[i...] + right[j...]
            }

            func mergeSort(_ items: [Int]) -> [Int] {
                if items.count <= 1 {
                    return items
                }
                let middle = items.count / 2
                return merge(mergeSort(Array(items[..<middle])), mergeSort(Array(items[middle...])))
            }

            print(mergeSort([5, 2, 4, 1, 3]))
            """),

        PartitionDropsEqual("logic-swift-partition-drops-equal",
            """
            func quickSort(_ items: [Int]) -> [Int] {
                if items.isEmpty {
                    return items
                }
                let pivot = items[0]
                let rest = items.dropFirst()
                let below = rest.filter { $0 < pivot }
                let above = rest.filter { $0 >= pivot }
                return quickSort(below) + [pivot] + quickSort(above)
            }

            print(quickSort([3, 1, 2, 3, 1]))
            """),

        PathFromWrongEnd("logic-swift-path-from-wrong-end",
            """
            let far = 1_000_000_000
            let graph = [[(1, 4), (2, 1)], [(3, 1)], [(1, 2), (3, 5)], []]
            var distances = [0, far, far, far]
            var done = [false, false, false, false]
            for _ in 0..<4 {
                var node = -1
                for each in 0..<4 where !done[each] && (node == -1 || distances[each] < distances[node]) {
                    node = each
                }
                done[node] = true
                for (next, length) in graph[node] {
                    distances[next] = min(distances[next], distances[node] + length)
                }
            }
            print(distances)
            """),

        PathPartsDontMeet("logic-swift-path-parts-dont-meet",
            """
            let far = 1_000_000_000
            let n = 4
            var distances = [[0, 4, 1, far], [far, 0, far, 1], [far, 2, 0, 5], [far, far, far, 0]]
            for k in 0..<n {
                for i in 0..<n {
                    for j in 0..<n {
                        distances[i][j] = min(distances[i][j], distances[i][k] + distances[k][j])
                    }
                }
            }
            print(distances[0])
            """),

        PathLengthNotKept("logic-swift-path-length-not-kept",
            """
            let far = 1_000_000_000
            var edges = [[0, 1, 4], [0, 2, 1], [2, 1, 2], [1, 3, 1], [2, 3, 5]]
            var distances = [0, far, far, far]
            for _ in 0..<3 {
                for e in edges.indices {
                    let (from, to, length) = (edges[e][0], edges[e][1], edges[e][2])
                    distances[to] = min(distances[from] + length, distances[to])
                }
            }
            print(distances)
            """),

        MatchMovesOne("logic-swift-match-moves-one",
            """
            func commonLength(_ first: String, _ second: String) -> Int {
                let (a, b) = (Array(first), Array(second))
                var table = Array(repeating: Array(repeating: 0, count: b.count + 1), count: a.count + 1)
                for i in 1...a.count {
                    for j in 1...b.count {
                        if a[i - 1] == b[j - 1] {
                            table[i][j] = table[i - 1][j - 1] + 1
                        } else {
                            table[i][j] = max(table[i - 1][j], table[i][j - 1])
                        }
                    }
                }
                return table[a.count][b.count]
            }

            print(commonLength("AGGTAB", "GTTCCAA"))
            """),

        ExactFitLeftOut("logic-swift-exact-fit-left-out",
            """
            func knapsack(_ capacity: Int, _ weights: [Int], _ values: [Int]) -> Int {
                var table = Array(repeating: Array(repeating: 0, count: capacity + 1), count: weights.count + 1)
                for i in 1...weights.count {
                    let weight = weights[i - 1]
                    let value = values[i - 1]
                    for j in 1...capacity {
                        if weight <= j {
                            table[i][j] = max(table[i - 1][j], value + table[i - 1][j - weight])
                        } else {
                            table[i][j] = table[i - 1][j]
                        }
                    }
                }
                return table[weights.count][capacity]
            }

            print(knapsack(7, [5, 4, 6, 3], [10, 40, 30, 50]))
            """),

        MatchCharged("logic-swift-match-charged",
            """
            func distance(_ first: String, _ second: String) -> Int {
                let (a, b) = (Array(first), Array(second))
                var table = Array(repeating: Array(repeating: 0, count: b.count + 1), count: a.count + 1)
                for i in 0...a.count { table[i][0] = i }
                for j in 0...b.count { table[0][j] = j }
                for i in 1...a.count {
                    for j in 1...b.count {
                        if a[i - 1] == b[j - 1] {
                            table[i][j] = table[i - 1][j - 1]
                        } else {
                            table[i][j] = 1 + min(table[i - 1][j], table[i][j - 1], table[i - 1][j - 1])
                        }
                    }
                }
                return table[a.count][b.count]
            }

            print(distance("kitten", "sitting"))
            """),

        NoStopWhenEmpty("logic-swift-no-stop-when-empty",
            """
            func waysToPay(_ coins: [Int], _ total: Int) -> Int {
                if total == 0 {
                    return 1
                }
                if total < 0 || coins.isEmpty {
                    return 0
                }
                return waysToPay(coins, total - coins[0]) + waysToPay(Array(coins.dropFirst()), total)
            }

            print(waysToPay([1, 5, 10, 25], 11))
            """),

        BestOverwritten("logic-swift-best-overwritten",
            """
            func longestRising(_ items: [Int]) -> Int {
                var ends = Array(repeating: 0, count: items.count + 1)
                var longest = 0
                for i in items.indices {
                    var length = 0
                    for j in stride(from: 1, through: longest, by: 1) {
                        if items[ends[j]] < items[i] {
                            length = j
                        }
                    }
                    if length == longest || items[i] < items[ends[length + 1]] {
                        ends[length + 1] = i
                        longest = max(longest, length + 1)
                    }
                }
                return longest
            }

            print(longestRising([4, 1, 5, 3, 7, 6, 2]))
            """),

        NotFoundAsPosition("logic-swift-not-found-as-position",
            """
            func find(_ items: [String], _ wanted: String) -> Int {
                for i in items.indices {
                    if items[i] == wanted {
                        return i
                    }
                }
                return -1
            }

            let names = ["Ada", "Alan"]
            let place = find(names, "Grace")
            if place >= 0 { print(names[place]) }
            """),

        SearchUnsorted("logic-swift-search-unsorted",
            """
            func find(_ items: [Int], _ wanted: Int) -> Int {
                var low = 0
                var high = items.count - 1
                while low <= high {
                    let middle = low + (high - low) / 2
                    if items[middle] == wanted {
                        return middle
                    } else if items[middle] < wanted {
                        low = middle + 1
                    } else {
                        high = middle - 1
                    }
                }
                return -1
            }

            let marks = [10, 40, 70, 90]
            print(find(marks, 10))
            """),

        BoundaryOddOneOut("logic-swift-boundary-odd-one-out",
            """
            func grade(_ mark: Int) -> String {
                if mark >= 70 {
                    return "A"
                } else if mark >= 60 {
                    return "B"
                } else if mark >= 50 {
                    return "C"
                } else if mark >= 40 {
                    return "D"
                }
                return "F"
            }

            print(grade(60))
            """),

        FilledNeverRead("logic-swift-built-never-read",
            """
            func evens(_ items: [Int]) -> [Int] {
                var found: [Int] = []
                for item in items {
                    if item % 2 == 0 {
                        found.append(item)
                    }
                }
                return found
            }

            print(evens([1, 2, 3, 4]))
            """),

        TakenFromEmpty("logic-swift-taken-from-empty",
            """
            func reachable(_ graph: [[Int]], _ start: Int, _ goal: Int) -> Bool {
                var waiting = [start]
                var seen: Set<Int> = [start]
                while !waiting.isEmpty {
                    let node = waiting.removeFirst()
                    if node == goal {
                        return true
                    }
                    for next in graph[node] where !seen.contains(next) {
                        seen.insert(next)
                        waiting.append(next)
                    }
                }
                return false
            }

            print(reachable([[1, 2], [3], [3], [], [0]], 0, 4))
            """),

        PreviousNeverMoved("logic-swift-previous-never-moved",
            """
            final class Node {
                let value: Int
                var next: Node?

                init(_ value: Int, _ next: Node?) {
                    self.value = value
                    self.next = next
                }
            }

            func reversed(_ first: Node?) -> Node? {
                var previous: Node? = nil
                var node = first
                while node != nil {
                    let following = node!.next
                    node!.next = previous
                    previous = node
                    node = following
                }
                return previous
            }

            print(reversed(Node(1, Node(2, nil)))?.value ?? 0)
            """),

        TwoStepsOneAsked("logic-swift-two-steps-one-asked",
            """
            final class Node {
                var next: Node?

                init(_ next: Node?) {
                    self.next = next
                }
            }

            func hasCycle(_ start: Node?) -> Bool {
                var hare = start
                var tortoise = start
                while true {
                    if hare == nil || hare!.next == nil {
                        return false
                    }
                    tortoise = tortoise!.next
                    hare = hare!.next!.next
                    if hare === tortoise {
                        return true
                    }
                }
            }

            print(hasCycle(Node(Node(nil))))
            """),

        PlaceNotTakenAway("logic-swift-place-not-taken-away",
            """
            func kth(_ items: [Int], _ k: Int) -> Int {
                let pivot = items[0]
                let below = items.filter { $0 < pivot }
                let above = items.filter { $0 > pivot }
                let lessOrEqual = items.count - above.count
                if k < below.count {
                    return kth(below, k)
                }
                if k >= lessOrEqual {
                    return kth(above, k - lessOrEqual)
                }
                return pivot
            }

            print(kth([3, 1, 4, 5], 2))
            """),

        SumNeverStartedAgain("logic-swift-sum-never-started-again",
            """
            func maxSubarray(_ items: [Int]) -> Int {
                var current = 0
                var best = 0
                for item in items {
                    current = max(0, current + item)
                    best = max(best, current)
                }
                return best
            }

            print(maxSubarray([4, -5, 2, 1, -1, 3]))
            """),

        AnyInsteadOfAll("logic-swift-any-instead-of-all",
            """
            func primesUpTo(_ max: Int) -> [Int] {
                var primes: [Int] = []
                for n in 2...max {
                    if primes.allSatisfy({ n % $0 != 0 }) {
                        primes.append(n)
                    }
                }
                return primes
            }

            print(primesUpTo(30))
            """),

        XorInsteadOfAnd("logic-swift-xor-instead-of-and",
            """
            func ones(_ start: Int) -> Int {
                var n = start
                var count = 0
                while n != 0 {
                    n = n & (n - 1)
                    count += 1
                }
                return count
            }

            print(ones(127))
            """),

        EuclidPairNotMoved("logic-swift-euclid-pair-not-moved",
            """
            func gcd(_ a: Int, _ b: Int) -> Int {
                if b == 0 {
                    return a
                }
                return gcd(b, a % b)
            }

            print(gcd(35, 21))
            """),

        BracketsLeftOpen("logic-swift-brackets-left-open",
            """
            func balanced(_ text: String) -> Bool {
                var depth = 0
                for bracket in text {
                    if bracket == "(" {
                        depth += 1
                    } else {
                        depth -= 1
                        if depth < 0 {
                            return false
                        }
                    }
                }
                return depth == 0
            }

            print(balanced("(("))
            """),

        DigitsWrittenBackwards("logic-swift-digits-written-backwards",
            """
            func toBase(_ start: Int, _ base: Int) -> String {
                let digits = Array("0123456789ABCDEF").map { String($0) }
                var number = start
                var result = ""
                while number > 0 {
                    result = digits[number % base] + result
                    number /= base
                }
                return result
            }

            print(toBase(3005, 16))
            """),

        OperandsTakenBackwards("logic-swift-operands-taken-backwards",
            """
            func evaluate(_ tokens: [String]) -> Int {
                var stack: [Int] = []
                for token in tokens {
                    if ["+", "-", "*"].contains(token) {
                        let b = stack.removeLast()
                        let a = stack.removeLast()
                        switch token {
                        case "+": stack.append(a + b)
                        case "-": stack.append(a - b)
                        default: stack.append(a * b)
                        }
                    } else {
                        stack.append(Int(token) ?? 0)
                    }
                }
                return stack.removeLast()
            }

            print(evaluate(["10", "2", "-", "3", "*"]))
            """),

        LoopOneShort("logic-swift-loop-one-short",
            """
            func pascal(_ n: Int) -> [[Int]] {
                var rows = [[1]]
                for r in 1..<n {
                    var row: [Int] = []
                    for c in 0..<r + 1 {
                        let upleft = c > 0 ? rows[r - 1][c - 1] : 0
                        let upright = c < r ? rows[r - 1][c] : 0
                        row.append(upleft + upright)
                    }
                    rows.append(row)
                }
                return rows
            }

            print(pascal(5))
            """),

        LastFactorDropped("logic-swift-last-factor-dropped",
            """
            func factors(_ n: Int) -> [Int] {
                if n == 1 {
                    return [Int]()
                }
                var i = 2
                while i * i <= n {
                    if n % i == 0 {
                        return [i] + factors(n / i)
                    }
                    i += 1
                }
                return [n]
            }

            print(factors(60))
            """),

        EmptyChoiceMissing("logic-swift-empty-choice-missing",
            """
            func choices(_ first: Int, _ last: Int, _ count: Int) -> [[Int]] {
                if count == 0 {
                    return [[]]
                }
                var found: [[Int]] = []
                for start in stride(from: first, through: last, by: 1) {
                    for rest in choices(start + 1, last, count - 1) {
                        found.append([start] + rest)
                    }
                }
                return found
            }

            print(choices(1, 4, 2))
            """),

        LeafFlattenedAgain("logic-swift-leaf-flattened-again",
            """
            func flatten(_ items: [Any]) -> [Any] {
                var flat: [Any] = []
                for item in items {
                    if let inner = item as? [Any] {
                        flat += flatten(inner)
                    } else {
                        flat.append(item)
                    }
                }
                return flat
            }

            print(flatten([1, [2, 3]]))
            """),

        SubsetsWithoutFirstDropped("logic-swift-subsets-without-first-dropped",
            """
            func subsets(_ items: [Int]) -> [[Int]] {
                if items.isEmpty {
                    return [[]]
                }
                let first = items[0]
                let rest = subsets(Array(items.dropFirst()))
                return rest + rest.map { [first] + $0 }
            }

            print(subsets([1, 2, 3]))
            """),

        RootGuessNotSquared("logic-swift-root-guess-not-squared",
            """
            func squareRoot(_ x: Double, _ closeness: Double) -> Double {
                var guess = x / 2
                while abs(x - guess * guess) > closeness {
                    guess = (guess + x / guess) / 2
                }
                return guess
            }

            print(squareRoot(16.0, 0.001))
            """),
    ];
}
