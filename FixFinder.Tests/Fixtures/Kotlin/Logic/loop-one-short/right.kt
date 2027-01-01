fun pascal(n: Int): List<List<Int>> {
    val rows = mutableListOf(listOf(1))
    for (r in 1 until n) {
        val row = mutableListOf<Int>()
        for (c in 0 until r + 1) {
            val upleft = if (c > 0) rows[r - 1][c - 1] else 0
            val upright = if (c < r) rows[r - 1][c] else 0
            row.add(upleft + upright)
        }
        rows.add(row)
    }
    return rows
}

fun main() {
    println(pascal(5))
}
