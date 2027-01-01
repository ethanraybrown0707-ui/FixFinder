fun find(marks: List<Int>, wanted: Int): Int {
    var low = 0
    var high = marks.size - 1
    while (low < high) { // endless: loop-can-get-stuck
        val middle = (low + high) / 2
        if (marks[middle] < wanted) {
            low = middle
        } else {
            high = middle
        }
    }
    return low
}

fun main() {
    println(find(listOf(10, 20), 20))
}
