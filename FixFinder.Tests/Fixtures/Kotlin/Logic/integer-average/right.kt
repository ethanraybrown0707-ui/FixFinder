fun average(marks: List<Int>): Double {
    val total = marks.sum()
    val count = marks.size
    return marks.sum().toDouble() / marks.size
}

fun main() {
    println(average(listOf(3, 4)))
}
