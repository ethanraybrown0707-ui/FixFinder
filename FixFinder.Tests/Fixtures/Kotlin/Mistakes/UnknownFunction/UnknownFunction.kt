fun main() {
    val marks = listOf(4, 5)
    println(averge(marks))
}

fun average(marks: List<Int>): Int {
    return marks.sum() / marks.size
}
