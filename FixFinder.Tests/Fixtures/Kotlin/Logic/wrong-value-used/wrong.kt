fun average(marks: List<Int>): Int {
    val total = marks.sum()
    val average = total / marks.size
    return total
}

fun main() {
    println(average(listOf(70, 80, 90)))
}
