fun main() {
    val marks = intArrayOf(70, 80, 90)
    var total = 0
    for (i in 0..marks.size) {
        total += marks[i] // stops: index-out-of-range
    }
    println(total)
}
