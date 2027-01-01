fun factors(n: Int): List<Int> {
    if (n == 1) return emptyList()
    var i = 2
    while (i * i <= n) {
        if (n % i == 0) return listOf(i) + factors(n / i)
        i += 1
    }
    return emptyList()
}

fun main() {
    println(factors(60))
}
