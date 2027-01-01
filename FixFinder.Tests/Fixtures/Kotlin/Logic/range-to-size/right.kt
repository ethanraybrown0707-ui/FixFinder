fun main() {
    val marks = listOf(70, 80, 90)
    var total = 0
    for (i in marks.indices) {
        total += marks[i]
    }
    println(total)
}
