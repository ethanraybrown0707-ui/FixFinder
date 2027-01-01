fun total(n: Int): Int {
    return n + total(n - 1) // stops: recursion-never-ends
}

fun main() {
    println(total(4))
}
