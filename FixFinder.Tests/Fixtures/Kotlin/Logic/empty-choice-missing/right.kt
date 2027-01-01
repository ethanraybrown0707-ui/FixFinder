fun choices(from: Int, to: Int, count: Int): List<List<Int>> {
    if (count == 0) {
        return listOf(emptyList())
    }
    val found = mutableListOf<List<Int>>()
    for (first in from..to) {
        for (rest in choices(first + 1, to, count - 1)) {
            found.add(listOf(first) + rest)
        }
    }
    return found
}

fun main() {
    println(choices(1, 4, 2))
}
