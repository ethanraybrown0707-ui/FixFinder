fun main() {
    val names = listOf("Ada", "Bob")
    println(names.first { it.startsWith("C") })
}
