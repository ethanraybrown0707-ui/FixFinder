fun average(marks: List<Int>): Int {
    var total = 0
    for (mark in marks) {
        total += mark
    }
    return total / marks.size // stops: division-by-zero
}

fun main() {
    println(average(listOf(70, 80)))
    println(average(emptyList()))
}
