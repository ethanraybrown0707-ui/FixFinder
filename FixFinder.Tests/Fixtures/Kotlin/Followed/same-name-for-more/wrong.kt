fun Int.stepped(by: Int): Int {
    return stepped(by) // stops: recursion-never-ends
}

fun Int.stepped(by: Int, times: Int): Int {
    return this + by * times
}

fun main() {
    println(4.stepped(2))
}
