fun longestRising(items: IntArray): Int {
    val ends = IntArray(items.size + 1)
    var longest = 0
    for (i in items.indices) {
        var length = 0
        for (j in 1..longest) {
            if (items[ends[j]] < items[i]) {
                length = j
            }
        }
        if (length == longest || items[i] < items[ends[length + 1]]) {
            ends[length + 1] = i
            longest = maxOf(longest, length + 1)
        }
    }
    return longest
}

fun main() {
    println(longestRising(intArrayOf(4, 1, 5, 3, 7, 6, 2)))
}
