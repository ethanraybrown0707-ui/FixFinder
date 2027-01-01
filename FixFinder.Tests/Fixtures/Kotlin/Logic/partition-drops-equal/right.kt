fun quickSort(items: List<Int>): List<Int> {
    if (items.isEmpty()) return items
    val pivot = items.first()
    val rest = items.drop(1)
    val below = rest.filter { it < pivot }
    val above = rest.filter { it >= pivot }
    return quickSort(below) + pivot + quickSort(above)
}

fun main() {
    println(quickSort(listOf(3, 1, 2, 3, 1)))
}
