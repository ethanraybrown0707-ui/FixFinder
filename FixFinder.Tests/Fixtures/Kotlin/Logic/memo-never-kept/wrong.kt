val known = mutableMapOf<Int, Long>()

fun fib(n: Int): Long {
    if (n < 2) return n.toLong()
    if (n in known) return known.getValue(n)
    return fib(n - 1) + fib(n - 2)
}

fun main() {
    println(fib(20))
}
