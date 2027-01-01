fun average(marks: List<Int>): Int {
    return marks.sum() / marks.size
}

fun main() {
    println(average(emptyList()))
}
