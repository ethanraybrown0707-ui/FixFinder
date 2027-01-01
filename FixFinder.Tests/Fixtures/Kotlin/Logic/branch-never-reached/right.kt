fun grade(mark: Int): String {
    if (mark >= 70) {
        return "first"
    } else if (mark >= 40) {
        return "pass"
    }
    return "fail"
}

fun main() {
    println(grade(75))
}
