val graph = listOf(listOf(1), listOf(2), listOf(0, 3), listOf())
val visited = mutableSetOf<Int>()

fun reach(node: Int): Int {
    if (node in visited) {
        return 0
    }
    return 1 + graph[node].sumOf { reach(it) }
}

fun main() {
    println(reach(0))
}
