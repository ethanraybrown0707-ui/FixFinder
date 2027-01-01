fun average(marks: List<Int>): Int = marks.sum() / marks.size // stops: division-by-zero

fun main() {
    println(average(listOf(70, 80)))
    println(average(emptyList()))
}
