fun weekend(day: String): Boolean {
    return day == "Saturday" || day == "Sunday"
}

fun main() {
    println(weekend("Sunday"))
}
