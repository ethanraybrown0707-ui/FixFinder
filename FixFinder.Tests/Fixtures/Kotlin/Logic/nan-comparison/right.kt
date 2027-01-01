fun main() {
    val value = "NaN".toDouble()
    println(if (value.isNaN()) "missing" else "there")
}
