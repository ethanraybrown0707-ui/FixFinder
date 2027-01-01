fun half(n: Int): Int {
    require(n >= 0) { "n must not be negative, was $n" }
    return n / 2
}

fun main() {
    println(half(-4))
}
