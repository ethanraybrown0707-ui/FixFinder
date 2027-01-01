class Counter {
    fun total(): Int {
        return listOf(1, 2).run { sum() }
    }
}

fun main() {
    println(Counter().total())
}
