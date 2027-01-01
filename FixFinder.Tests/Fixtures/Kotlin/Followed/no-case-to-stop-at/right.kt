fun total(n: Int): Int {
    if (n <= 0) return 0
    return n + total(n - 1)
}

fun main() {
    println(total(4))
}
