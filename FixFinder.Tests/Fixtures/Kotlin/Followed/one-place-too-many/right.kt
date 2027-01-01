fun main() {
    val marks = intArrayOf(70, 80, 90)
    var total = 0
    for (i in 0 until marks.size) {
        total += marks[i]
    }
    println(total)
}
