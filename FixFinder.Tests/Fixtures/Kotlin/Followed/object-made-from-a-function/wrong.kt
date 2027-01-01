interface Turned {
    fun turned(value: Int): Int
}

class Made : Turned {
    override fun turned(value: Int): Int {
        return turned(value) // stops: recursion-never-ends
    }
}

fun made(turning: (Int) -> Int): Turned {
    return Made()
}

fun main() {
    println(made { it * 2 }.turned(4))
}
