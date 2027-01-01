fun main() {
    val ages = mapOf("Ada" to 36)
    println(ages["Bob"]!! + 1) // stops: null-used
}
