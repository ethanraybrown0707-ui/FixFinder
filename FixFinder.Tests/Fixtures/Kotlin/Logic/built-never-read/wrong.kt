fun evens(items: List<Int>): List<Int> {
    val found = mutableListOf<Int>()
    for (item in items) {
        if (item % 2 == 0) {
            found.add(item)
        }
    }
    return items
}

fun main() {
    println(evens(listOf(1, 2, 3, 4)))
}
