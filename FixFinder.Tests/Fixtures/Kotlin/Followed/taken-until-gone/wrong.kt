fun main() {
    val waiting = mutableListOf("Ada", "Bob")
    while (waiting.isNotEmpty()) {
        println(waiting.removeAt(waiting.size - 1))
    }
    println(waiting.last()) // stops: empty-collection
}
