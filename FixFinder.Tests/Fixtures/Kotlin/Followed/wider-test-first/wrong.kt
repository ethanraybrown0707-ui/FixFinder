fun grade(mark: Int): String {
    return when {
        mark >= 40 -> "pass"
        mark >= 70 -> "first" // found: never-true
        else -> "fail"
    }
}

fun main() {
    println(grade(75))
}
