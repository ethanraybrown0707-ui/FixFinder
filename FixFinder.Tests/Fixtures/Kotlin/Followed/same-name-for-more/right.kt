fun Int.stepped(by: Int): Int {
    return stepped(by, 1)
}

fun Int.stepped(by: Int, times: Int): Int {
    return this + by * times
}

fun main() {
    println(4.stepped(2))
}
