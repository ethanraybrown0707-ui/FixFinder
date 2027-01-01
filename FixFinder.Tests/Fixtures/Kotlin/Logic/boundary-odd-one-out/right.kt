fun grade(mark: Int): String {
    if (mark >= 70) {
        return "A"
    } else if (mark >= 60) {
        return "B"
    } else if (mark >= 50) {
        return "C"
    } else if (mark >= 40) {
        return "D"
    }
    return "F"
}

fun main() {
    println(grade(60))
}
