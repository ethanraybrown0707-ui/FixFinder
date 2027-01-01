fun weekend(day: String): Boolean {
    return day == "Saturday" && day == "Sunday" // found: never-true
}

fun main() {
    println(weekend("Sunday"))
}
