fun gcd(a: Int, b: Int): Int {
    if (b == 0) {
        return a
    }
    return gcd(a % b, b)
}

fun main() {
    println(gcd(35, 21))
}
