fun merge(left: List<Int>, right: List<Int>): List<Int> {
    val merged = mutableListOf<Int>()
    var i = 0
    var j = 0
    while (i < left.size && j < right.size) {
        if (left[i] <= right[j]) merged.add(left[i++]) else merged.add(right[j++])
    }
    return merged + left.drop(i) + right.drop(j)
}

fun mergeSort(items: List<Int>): List<Int> {
    if (items.size <= 1) {
        return items
    }
    val middle = items.size / 2
    return merge(mergeSort(items.subList(0, middle)), mergeSort(items.subList(middle, items.size)))
}

fun main() {
    println(mergeSort(listOf(5, 2, 4, 1, 3)))
}
