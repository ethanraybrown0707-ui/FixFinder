fun main() {
    val far = 1000000000
    val n = 4
    val distances = arrayOf(intArrayOf(0, 4, 1, far), intArrayOf(far, 0, far, 1), intArrayOf(far, 2, 0, 5), intArrayOf(far, far, far, 0))
    for (k in 0 until n) {
        for (i in 0 until n) {
            for (j in 0 until n) {
                distances[i][j] = minOf(distances[i][j], distances[i][k] + distances[j][k])
            }
        }
    }
    println(distances[0].joinToString())
}
