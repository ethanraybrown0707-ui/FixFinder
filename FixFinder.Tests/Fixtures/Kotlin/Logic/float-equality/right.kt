fun main() {
    val total = 0.1 + 0.2
    println(if (kotlin.math.abs(total - 0.3) < 1e-9) "same" else "different")
}
