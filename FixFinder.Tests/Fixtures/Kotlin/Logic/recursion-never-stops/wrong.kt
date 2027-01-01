fun factorial(n: Int): Long {
    if (n <= 1) {
        return 1
    }
    return n * factorial(n)
}

fun main() {
    println(factorial(5))
}
