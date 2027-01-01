fun bucketSort(items: List<Int>, largest: Int): List<Int> {
    val counts = IntArray(largest)
    for (item in items) {
        counts[item] += 1
    }
    val sorted = mutableListOf<Int>()
    for ((i, count) in counts.withIndex()) {
        repeat(count) { sorted.add(i) }
    }
    return sorted
}

fun main() {
    println(bucketSort(listOf(3, 1, 2, 1), 5))
}
