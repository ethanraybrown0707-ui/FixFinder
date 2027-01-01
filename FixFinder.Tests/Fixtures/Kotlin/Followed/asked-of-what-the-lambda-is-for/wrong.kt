class Counter {
    fun total(): Int {
        return listOf(1, 2).run { total() } // stops: recursion-never-ends
    }
}

fun main() {
    println(Counter().total())
}
