fun main() {
    val far = 1000000000
    val graph = listOf(listOf(1 to 4, 2 to 1), listOf(3 to 1), listOf(1 to 2, 3 to 5), listOf())
    val distances = intArrayOf(0, far, far, far)
    val done = BooleanArray(4)
    repeat(4) {
        val node = (0 until 4).filter { !done[it] }.minBy { distances[it] }
        done[node] = true
        for ((next, length) in graph[node]) {
            distances[next] = minOf(distances[next], distances[node] + length)
        }
    }
    println(distances.joinToString())
}
