fun grade(mark: Int): String = when {
    mark >= 70 -> "first"
    mark >= 50 -> "pass"
}
fun main() { println(grade(60)) }
