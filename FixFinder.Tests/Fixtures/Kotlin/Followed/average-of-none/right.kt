fun average(marks: List<Int>): Int {
    var total = 0
    for (mark in marks) {
        total += mark
    }
    return if (marks.isEmpty()) 0 else total / marks.size
}

fun main() {
    println(average(listOf(70, 80)))
    println(average(emptyList()))
}
