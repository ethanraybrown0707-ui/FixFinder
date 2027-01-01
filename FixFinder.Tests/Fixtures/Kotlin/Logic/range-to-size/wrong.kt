fun main() {
    val marks = listOf(70, 80, 90)
    var total = 0
    for (i in 0..marks.size) {
        total += marks[i]
    }
    println(total)
}
