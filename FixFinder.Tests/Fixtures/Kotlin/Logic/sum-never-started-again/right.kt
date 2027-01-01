fun maxSubarray(items: List<Int>): Int {
    var current = 0
    var best = 0
    for (item in items) {
        current = maxOf(0, current + item)
        best = maxOf(best, current)
    }
    return best
}

fun main() {
    println(maxSubarray(listOf(4, -5, 2, 1, -1, 3)))
}
