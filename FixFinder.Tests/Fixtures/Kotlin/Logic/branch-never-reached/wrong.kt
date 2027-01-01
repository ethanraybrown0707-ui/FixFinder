fun grade(mark: Int): String {
    if (mark >= 40) {
        return "pass"
    } else if (mark >= 70) {
        return "first"
    }
    return "fail"
}

fun main() {
    println(grade(75))
}
