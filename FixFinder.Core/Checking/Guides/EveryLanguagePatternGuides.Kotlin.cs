namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// Kotlin's examples for the checks shared by every language. Each is a whole program, built with Kotlin 2.5.0 with no error and no
/// warning, and run with Java 21.
/// </summary>
internal static partial class EveryLanguagePatternGuides
{
    public static IReadOnlyList<GuideEntry> Kotlin { get; } =
    [
        MirrorIndex("logic-kotlin-mirror-index",
            """
            fun main() {
                val word = "level"
                var same = true
                for (i in word.indices) {
                    if (word[i] != word[word.length - 1 - i]) same = false
                }
                println(same)
            }
            """),

        ResetInLoop("logic-kotlin-reset-in-loop",
            """
            fun main() {
                val marks = listOf(70, 80, 90)
                var total = 0
                for (mark in marks) {
                    total += mark
                }
                println(total)
            }
            """),

        BestStartsAtZero("logic-kotlin-best-starts-at-zero", "a list",
            """
            fun main() {
                val temperatures = listOf(-8, -3, -5)
                var highest = temperatures[0]
                for (temperature in temperatures) {
                    if (temperature > highest) highest = temperature
                }
                println(highest)
            }
            """),

        CopiedLine("logic-kotlin-copied-line",
            """
            class Box(val width: Int, val height: Int)

            fun main() {
                val box = Box(3, 4)
                val width = box.width
                val height = box.height
                println(width * height)
            }
            """),

        WrongValueUsed("logic-kotlin-wrong-value-used",
            """
            fun average(marks: List<Int>): Int {
                val total = marks.sum()
                val average = total / marks.size
                return average
            }

            fun main() {
                println(average(listOf(70, 80, 90)))
            }
            """),

        BinarySearch("logic-kotlin-binary-search",
            """
            fun find(items: List<Int>, wanted: Int): Int {
                var low = 0
                var high = items.size - 1
                while (low <= high) {
                    val middle = low + (high - low) / 2
                    if (items[middle] == wanted) return middle
                    if (items[middle] < wanted) low = middle + 1 else high = middle - 1
                }
                return -1
            }

            fun main() {
                println(find(listOf(1, 4, 5, 9), 9))
            }
            """),

        WrongList("logic-kotlin-wrong-list",
            """
            fun main() {
                val widths = listOf(1, 2)
                val heights = listOf(3, 4)
                var totalWidth = 0
                var totalHeight = 0
                for (width in widths) {
                    totalWidth += width
                }
                for (height in heights) {
                    totalHeight += height
                }
                println("$totalWidth by $totalHeight")
            }
            """),

        SwapLosesValue("logic-kotlin-swap-loses-value",
            """
            fun main() {
                val marks = mutableListOf(70, 80)
                val held = marks[0]
                marks[0] = marks[1]
                marks[1] = held
                println(marks)
            }
            """),

        RecursionNeverStops("logic-kotlin-recursion-never-stops",
            """
            fun factorial(n: Int): Long {
                if (n <= 1) {
                    return 1
                }
                return n * factorial(n - 1)
            }

            fun main() {
                println(factorial(5))
            }
            """),

        NewNodeLost("logic-kotlin-new-node-lost",
            """
            class Node(val value: Int) {
                var left: Node? = null
                var right: Node? = null
            }

            fun insert(node: Node?, value: Int): Node {
                if (node == null) {
                    return Node(value)
                }
                if (value < node.value) {
                    node.left = insert(node.left, value)
                } else {
                    node.right = insert(node.right, value)
                }
                return node
            }

            fun main() {
                val root = insert(insert(null, 5), 3)
                println(root.left?.value)
            }
            """),

        MemoNeverKept("logic-kotlin-memo-never-kept",
            """
            val memo = mutableMapOf<Int, Long>()

            fun fib(n: Int): Long {
                if (n in memo) {
                    return memo.getValue(n)
                }
                if (n <= 1) {
                    return n.toLong()
                }
                val answer = fib(n - 1) + fib(n - 2)
                memo[n] = answer
                return answer
            }

            fun main() {
                println(fib(50))
            }
            """),

        VisitedNeverAdded("logic-kotlin-visited-never-added",
            """
            val graph = mapOf(1 to listOf(2), 2 to listOf(1, 3), 3 to listOf())
            val visited = mutableSetOf<Int>()

            fun reach(node: Int): Int {
                if (node in visited) {
                    return 0
                }
                visited.add(node)
                return 1 + graph.getValue(node).sumOf { reach(it) }
            }

            fun main() {
                println(reach(1))
            }
            """),

        HalvingNeverStops("logic-kotlin-halving-never-stops",
            """
            fun merge(left: List<Int>, right: List<Int>): List<Int> {
                if (left.isEmpty()) return right
                if (right.isEmpty()) return left
                if (left[0] <= right[0]) return listOf(left[0]) + merge(left.drop(1), right)
                return listOf(right[0]) + merge(left, right.drop(1))
            }

            fun mergeSort(items: List<Int>): List<Int> {
                if (items.size <= 1) return items
                val middle = items.size / 2
                return merge(mergeSort(items.take(middle)), mergeSort(items.drop(middle)))
            }

            fun main() {
                println(mergeSort(listOf(3, 1, 2)))
            }
            """),

        PartitionDropsEqual("logic-kotlin-partition-drops-equal",
            """
            fun quickSort(items: List<Int>): List<Int> {
                if (items.isEmpty()) return items
                val pivot = items[0]
                val rest = items.drop(1)
                val smaller = rest.filter { it < pivot }
                val larger = rest.filter { it >= pivot }
                return quickSort(smaller) + pivot + quickSort(larger)
            }

            fun main() {
                println(quickSort(listOf(3, 1, 3, 2)))
            }
            """),

        PathFromWrongEnd("logic-kotlin-path-from-wrong-end",
            """
            fun main() {
                val roads = listOf(Triple(0, 1, 4), Triple(1, 2, 3))
                val dist = intArrayOf(0, 100, 100)
                for ((node, next, length) in roads) {
                    dist[next] = minOf(dist[next], dist[node] + length)
                }
                println(dist.joinToString())
            }
            """),

        PathPartsDontMeet("logic-kotlin-path-parts-dont-meet",
            """
            fun main() {
                val dist = arrayOf(intArrayOf(0, 4, 100), intArrayOf(4, 0, 3), intArrayOf(100, 3, 0))
                for (k in dist.indices) {
                    for (i in dist.indices) {
                        for (j in dist.indices) {
                            dist[i][j] = minOf(dist[i][j], dist[i][k] + dist[k][j])
                        }
                    }
                }
                println(dist[0][2])
            }
            """),

        PathLengthNotKept("logic-kotlin-path-length-not-kept",
            """
            fun main() {
                val edges = listOf(Triple(0, 1, 4), Triple(1, 2, 3))
                val dist = intArrayOf(0, 100, 100)
                for (round in 1 until dist.size) {
                    for ((u, v, length) in edges) {
                        dist[v] = minOf(dist[u] + length, dist[v])
                    }
                }
                println(dist.joinToString())
            }
            """),

        MatchMovesOne("logic-kotlin-match-moves-one",
            """
            fun main() {
                val first = "stone"
                val second = "longest"
                val table = Array(first.length + 1) { IntArray(second.length + 1) }
                for (i in 1..first.length) {
                    for (j in 1..second.length) {
                        if (first[i - 1] == second[j - 1]) {
                            table[i][j] = table[i - 1][j - 1] + 1
                        } else {
                            table[i][j] = maxOf(table[i - 1][j], table[i][j - 1])
                        }
                    }
                }
                println(table[first.length][second.length])
            }
            """),

        ExactFitLeftOut("logic-kotlin-exact-fit-left-out",
            """
            fun main() {
                val weights = listOf(2, 3)
                val values = listOf(5, 6)
                val room = 5
                val table = Array(weights.size + 1) { IntArray(room + 1) }
                for (i in 1..weights.size) {
                    val weight = weights[i - 1]
                    for (j in 1..room) {
                        table[i][j] = table[i - 1][j]
                        if (weight <= j) {
                            table[i][j] = maxOf(table[i][j], values[i - 1] + table[i - 1][j - weight])
                        }
                    }
                }
                println(table[weights.size][room])
            }
            """),

        MatchCharged("logic-kotlin-match-charged",
            """
            fun main() {
                val first = "kitten"
                val second = "sitting"
                val table = Array(first.length + 1) { i -> IntArray(second.length + 1) { j -> if (i == 0) j else if (j == 0) i else 0 } }
                for (i in 1..first.length) {
                    for (j in 1..second.length) {
                        if (first[i - 1] == second[j - 1]) {
                            table[i][j] = table[i - 1][j - 1]
                        } else {
                            table[i][j] = 1 + minOf(table[i - 1][j], table[i][j - 1], table[i - 1][j - 1])
                        }
                    }
                }
                println(table[first.length][second.length])
            }
            """),

        NoStopWhenEmpty("logic-kotlin-no-stop-when-empty",
            """
            fun ways(coins: List<Int>, total: Int): Int {
                if (total == 0) {
                    return 1
                }
                if (total < 0 || coins.isEmpty()) {
                    return 0
                }
                return ways(coins, total - coins[0]) + ways(coins.drop(1), total)
            }

            fun main() {
                println(ways(listOf(1, 2, 5), 5))
            }
            """),

        BestOverwritten("logic-kotlin-best-overwritten",
            """
            fun main() {
                val lengths = listOf(2, 5, 3)
                var longest = 0
                for (length in lengths) {
                    longest = maxOf(longest, length)
                }
                println(longest)
            }
            """),

        NotFoundAsPosition("logic-kotlin-not-found-as-position",
            """
            fun find(names: List<String>, wanted: String): Int {
                for (i in names.indices) {
                    if (names[i] == wanted) return i
                }
                return -1
            }

            fun main() {
                val names = listOf("ada", "bo")
                val place = find(names, "dan")
                println(if (place >= 0) names[place] else "not found")
            }
            """),

        SearchUnsorted("logic-kotlin-search-unsorted",
            """
            fun main() {
                val marks = listOf(5, 1, 4, 9).sorted()
                println(marks.binarySearch(5) >= 0)
            }
            """),

        BoundaryOddOneOut("logic-kotlin-boundary-odd-one-out",
            """
            fun main() {
                val mark = "60".toInt()
                val grade = when {
                    mark >= 70 -> "A"
                    mark >= 60 -> "B"
                    mark >= 50 -> "C"
                    else -> "F"
                }
                println(grade)
            }
            """),

        FilledNeverRead("logic-kotlin-built-never-read",
            """
            fun doubled(marks: List<Int>): List<Int> {
                val result = mutableListOf<Int>()
                for (mark in marks) {
                    result.add(mark * 2)
                }
                return result
            }

            fun main() {
                println(doubled(listOf(1, 2)))
            }
            """),

        TakenFromEmpty("logic-kotlin-taken-from-empty",
            """
            fun canReach(graph: Map<Int, List<Int>>, start: Int, goal: Int): Boolean {
                val queue = ArrayDeque(listOf(start))
                val seen = mutableSetOf(start)
                while (queue.isNotEmpty()) {
                    val node = queue.removeFirst()
                    if (node == goal) {
                        return true
                    }
                    for (next in graph.getValue(node)) {
                        if (seen.add(next)) {
                            queue.addLast(next)
                        }
                    }
                }
                return false
            }

            fun main() {
                println(canReach(mapOf(1 to listOf(2), 2 to listOf(), 3 to listOf()), 1, 3))
            }
            """),

        PreviousNeverMoved("logic-kotlin-previous-never-moved",
            """
            class Node(val value: Int, var next: Node?)

            fun reversed(first: Node?): Node? {
                var previous: Node? = null
                var node = first
                while (node != null) {
                    val following = node.next
                    node.next = previous
                    previous = node
                    node = following
                }
                return previous
            }

            fun main() {
                println(reversed(Node(1, Node(2, null)))?.value)
            }
            """),

        TwoStepsOneAsked("logic-kotlin-two-steps-one-asked",
            """
            class Node(var next: Node?)

            fun goesRound(first: Node?): Boolean {
                var tortoise = first
                var hare = first
                while (hare != null && hare.next != null) {
                    tortoise = tortoise?.next
                    hare = hare.next?.next
                    if (hare != null && hare === tortoise) {
                        return true
                    }
                }
                return false
            }

            fun main() {
                val last = Node(null)
                println(goesRound(Node(last)))
                last.next = last
                println(goesRound(last))
            }
            """),

        PlaceNotTakenAway("logic-kotlin-place-not-taken-away",
            """
            fun kth(items: List<Int>, k: Int): Int {
                val pivot = items[0]
                val below = items.filter { it < pivot }
                val above = items.filter { it > pivot }
                val lessOrEqual = items.size - above.size
                if (k < below.size) {
                    return kth(below, k)
                }
                if (k >= lessOrEqual) {
                    return kth(above, k - lessOrEqual)
                }
                return pivot
            }

            fun main() {
                println(kth(listOf(3, 1, 4, 5), 3))
            }
            """),

        SumNeverStartedAgain("logic-kotlin-sum-never-started-again",
            """
            fun main() {
                val items = listOf(-5, 4, -1, 3)
                var current = 0
                var best = 0
                for (item in items) {
                    current = maxOf(0, current + item)
                    best = maxOf(best, current)
                }
                println(best)
            }
            """),

        AnyInsteadOfAll("logic-kotlin-any-instead-of-all",
            """
            fun main() {
                val primes = mutableListOf<Int>()
                for (n in 2..20) {
                    if (primes.all { n % it != 0 }) {
                        primes.add(n)
                    }
                }
                println(primes)
            }
            """),

        XorInsteadOfAnd("logic-kotlin-xor-instead-of-and",
            """
            fun main() {
                var n = 13
                var count = 0
                while (n != 0) {
                    n = n and (n - 1)
                    count++
                }
                println(count)
            }
            """),

        EuclidPairNotMoved("logic-kotlin-euclid-pair-not-moved",
            """
            fun gcd(a: Int, b: Int): Int {
                if (b == 0) return a
                return gcd(b, a % b)
            }

            fun main() {
                println(gcd(12, 18))
            }
            """),

        BracketsLeftOpen("logic-kotlin-brackets-left-open",
            """
            fun balanced(text: String): Boolean {
                var depth = 0
                for (bracket in text) {
                    if (bracket == '(') {
                        depth++
                    } else {
                        depth--
                        if (depth < 0) {
                            return false
                        }
                    }
                }
                return depth == 0
            }

            fun main() {
                println(balanced("(()"))
            }
            """),

        DigitsWrittenBackwards("logic-kotlin-digits-written-backwards",
            """
            fun toBase(start: Int, base: Int): String {
                val digits = "0123456789ABCDEF"
                var number = start
                var result = ""
                while (number > 0) {
                    result = digits[number % base] + result
                    number /= base
                }
                return result
            }

            fun main() {
                println(toBase(6, 2))
            }
            """),

        OperandsTakenBackwards("logic-kotlin-operands-taken-backwards",
            """
            fun main() {
                val stack = mutableListOf(7, 2)
                val b = stack.removeLast()
                val a = stack.removeLast()
                stack.add(a - b)
                println(stack)
            }
            """),

        LoopOneShort("logic-kotlin-loop-one-short",
            """
            fun main() {
                val rows = mutableListOf(listOf(1))
                for (r in 1..3) {
                    val row = mutableListOf<Int>()
                    for (c in 0..r) {
                        val left = if (c > 0) rows[r - 1][c - 1] else 0
                        val right = if (c < r) rows[r - 1][c] else 0
                        row.add(left + right)
                    }
                    rows.add(row)
                }
                println(rows)
            }
            """),

        LastFactorDropped("logic-kotlin-last-factor-dropped",
            """
            fun factors(n: Int): List<Int> {
                if (n == 1) return emptyList()
                var i = 2
                while (i * i <= n) {
                    if (n % i == 0) return listOf(i) + factors(n / i)
                    i++
                }
                return listOf(n)
            }

            fun main() {
                println(factors(12))
            }
            """),

        EmptyChoiceMissing("logic-kotlin-empty-choice-missing",
            """
            fun choices(from: Int, to: Int, count: Int): List<List<Int>> {
                if (count == 0) return listOf(emptyList())
                return (from..to).flatMap { first -> choices(first + 1, to, count - 1).map { rest -> listOf(first) + rest } }
            }

            fun main() {
                println(choices(1, 4, 2))
            }
            """),

        LeafFlattenedAgain("logic-kotlin-leaf-flattened-again",
            """
            fun flatten(item: Any): List<Any> {
                if (item is List<*>) return item.filterNotNull().flatMap { flatten(it) }
                return listOf(item)
            }

            fun main() {
                println(flatten(listOf(1, listOf(2, listOf(3)))))
            }
            """),

        SubsetsWithoutFirstDropped("logic-kotlin-subsets-without-first-dropped",
            """
            fun subsets(items: List<Int>): List<List<Int>> {
                if (items.isEmpty()) return listOf(emptyList())
                val rest = subsets(items.drop(1))
                return rest + rest.map { listOf(items[0]) + it }
            }

            fun main() {
                println(subsets(listOf(1, 2)))
            }
            """),

        RootGuessNotSquared("logic-kotlin-root-guess-not-squared",
            """
            import kotlin.math.abs

            fun squareRoot(x: Double, tolerance: Double): Double {
                var guess = x / 2
                while (abs(x - guess * guess) > tolerance) {
                    guess = (guess + x / guess) / 2
                }
                return guess
            }

            fun main() {
                println(squareRoot(9.0, 0.0001))
            }
            """),
    ];
}
