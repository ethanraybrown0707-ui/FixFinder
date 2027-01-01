fun main() {
    val marks = mutableListOf(1, 2, 3, 4)
    for (mark in marks) {
        if (mark == 2) marks.remove(mark)
    }
    println(marks)
}
