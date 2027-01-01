fun main() {
    val marks = listOf(4, 5, 6)
    var total = 0
    for (mark in marks) {
        total = mark // found: total-replaced-each-time
    }
    println(total)
}
