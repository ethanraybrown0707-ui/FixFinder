interface Turned {
    fun turned(value: Int): Int
}

fun made(turned: (Int) -> Int): Turned {
    return object : Turned {
        override fun turned(value: Int): Int {
            return turned(value)
        }
    }
}

fun main() {
    println(made { it * 2 }.turned(4))
}
