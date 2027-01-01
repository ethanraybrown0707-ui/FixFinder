fun knapsack(capacity: Int, weights: List<Int>, values: List<Int>): Int {
    val table = Array(weights.size + 1) { IntArray(capacity + 1) }
    for (i in 1..weights.size) {
        val weight = weights[i - 1]
        val value = values[i - 1]
        for (j in 1..capacity) {
            if (weight <= j) {
                table[i][j] = maxOf(table[i - 1][j], value + table[i - 1][j - weight])
            } else {
                table[i][j] = table[i - 1][j]
            }
        }
    }
    return table[weights.size][capacity]
}

fun main() {
    println(knapsack(7, listOf(5, 4, 6, 3), listOf(10, 40, 30, 50)))
}
