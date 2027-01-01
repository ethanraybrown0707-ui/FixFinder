fun commonLength(first: String, second: String): Int {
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
    return table[first.length][second.length]
}

fun main() {
    println(commonLength("AGGTAB", "GTTCCAA"))
}
