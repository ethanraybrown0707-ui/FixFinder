fun flatten(items: List<*>): List<Any?> {
    val flat = mutableListOf<Any?>()
    for (item in items) {
        if (item is List<*>) {
            flat.addAll(flatten(item))
        } else {
            flat.addAll(flatten(listOf(item)))
        }
    }
    return flat
}

fun main() {
    println(flatten(listOf(1, listOf(2, 3))))
}
