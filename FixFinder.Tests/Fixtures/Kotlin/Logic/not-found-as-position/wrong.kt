fun find(items: List<String>, wanted: String): Int {
    for (i in items.indices) {
        if (items[i] == wanted) {
            return i
        }
    }
    return -1
}

fun main() {
    val names = listOf("Ada", "Alan")
    val place = find(names, "Grace")
    println(names[place])
}
