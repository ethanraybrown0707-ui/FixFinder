fun find(items: List<Int>, wanted: Int): Int {
    var low = 0
    var high = items.size - 1
    while (low <= high) {
        val middle = (low + high) / 2
        if (items[middle] == wanted) {
            return middle
        } else if (items[middle] < wanted) {
            low = middle + 1
        } else {
            high = middle - 1
        }
    }
    return -1
}

fun main() {
    println(find(listOf(1, 3, 5, 7), 7))
}
