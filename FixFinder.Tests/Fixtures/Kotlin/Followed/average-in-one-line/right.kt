fun average(marks: List<Int>): Int = if (marks.any()) marks.sum() / marks.size else 0

fun main() {
    println(average(listOf(70, 80)))
    println(average(emptyList()))
}
