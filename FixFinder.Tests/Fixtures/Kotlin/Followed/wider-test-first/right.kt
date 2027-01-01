fun grade(mark: Int): String {
    return when {
        mark >= 70 -> "first"
        mark >= 40 -> "pass"
        else -> "fail"
    }
}

fun main() {
    println(grade(75))
}
