fun countdown(n: Int): Int {
    return countdown(n - 1)
}

fun main() {
    println(countdown(5))
}
