fun Int.sharedBy(people: Int): Int {
    if (people == 0) return 0
    return this / people
}

fun main() {
    println(12.sharedBy(0))
}
