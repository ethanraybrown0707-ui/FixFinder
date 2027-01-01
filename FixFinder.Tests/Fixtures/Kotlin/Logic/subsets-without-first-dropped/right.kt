fun subsets(items: List<Int>): List<List<Int>> {
    if (items.isEmpty()) return listOf(emptyList())
    val first = items.first()
    val rest = subsets(items.drop(1))
    return rest + rest.map { listOf(first) + it }
}

fun main() {
    println(subsets(listOf(1, 2, 3)))
}
