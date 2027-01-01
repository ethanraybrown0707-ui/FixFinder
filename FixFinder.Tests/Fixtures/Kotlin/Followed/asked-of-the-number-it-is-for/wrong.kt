fun Int.sharedBy(people: Int): Int {
    if (people == 0) println("nobody")
    return this / people // stops: division-by-zero
}

fun main() {
    println(12.sharedBy(0))
}
