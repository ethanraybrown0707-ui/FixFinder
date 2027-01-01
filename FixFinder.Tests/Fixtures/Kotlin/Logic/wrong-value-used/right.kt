fun average(marks: List<Int>): Int {
    val total = marks.sum()
    val average = total / marks.size
    return average
}

fun main() {
    println(average(listOf(70, 80, 90)))
}
