fun primesUpTo(max: Int): List<Int> {
    val primes = mutableListOf<Int>()
    for (n in 2..max) {
        if (primes.any { n % it != 0 }) {
            primes.add(n)
        }
    }
    return primes
}

fun main() {
    println(primesUpTo(30))
}
