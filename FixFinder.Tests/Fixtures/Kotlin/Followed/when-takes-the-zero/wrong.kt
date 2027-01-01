fun share(total: Int, people: Int): Int = when {
    people < 0 -> 0
    else -> total / people // stops: division-by-zero
}

fun main() {
    println(share(12, 0))
}
