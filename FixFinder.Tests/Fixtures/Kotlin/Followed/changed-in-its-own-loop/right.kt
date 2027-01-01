fun main() {
    val marks = mutableListOf(35, 60, 20, 80)
    for (mark in marks.toList()) {
        if (mark < 40) {
            marks.remove(mark)
        }
    }
    println(marks)
}
