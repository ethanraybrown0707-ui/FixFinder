fun kth(items: List<Int>, k: Int): Int {
    val pivot = items.first()
    val below = items.filter { it < pivot }
    val above = items.filter { it > pivot }
    val lessOrEqual = items.size - above.size
    if (k < below.size) {
        return kth(below, k)
    } else if (k >= lessOrEqual) {
        return kth(above, k - lessOrEqual)
    }
    return pivot
}

fun main() {
    println(kth(listOf(4, 9, 2, 7, 4, 1, 8), 5))
}
