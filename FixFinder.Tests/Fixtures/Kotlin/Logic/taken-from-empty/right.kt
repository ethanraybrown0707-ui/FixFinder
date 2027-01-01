fun reachable(graph: List<List<Int>>, start: Int, goal: Int): Boolean {
    val waiting = ArrayDeque(listOf(start))
    val seen = mutableSetOf(start)
    while (waiting.isNotEmpty()) {
        val node = waiting.removeFirst()
        if (node == goal) {
            return true
        }
        for (next in graph[node]) {
            if (seen.add(next)) waiting.addLast(next)
        }
    }
    return false
}

fun main() {
    println(reachable(listOf(listOf(1, 2), listOf(3), listOf(3), listOf(), listOf(0)), 0, 4))
}
