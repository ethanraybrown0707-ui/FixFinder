fun main() {
    val far = 1000000000
    val edges = listOf(intArrayOf(0, 1, 4), intArrayOf(0, 2, 1), intArrayOf(2, 1, 2), intArrayOf(1, 3, 1), intArrayOf(2, 3, 5))
    val distances = intArrayOf(0, far, far, far)
    repeat(3) {
        for (edge in edges) {
            val (from, to, length) = edge
            distances[to] = minOf(distances[from] + length, distances[to])
        }
    }
    println(distances.joinToString())
}
