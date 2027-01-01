fun main() {
    val marks = mutableListOf(35, 60, 20, 80)
    for (mark in marks) {
        if (mark < 40) {
            marks.remove(mark) // found: changed-while-looping
        }
    }
    println(marks)
}
