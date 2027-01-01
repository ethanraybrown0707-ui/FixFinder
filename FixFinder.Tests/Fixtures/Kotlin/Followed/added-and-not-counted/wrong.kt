class Shelf {
    private val books = mutableListOf<String>()
    private var count = 0

    fun add(title: String) {
        books.add(title)
        count++
    }

    fun take(title: String) {
        books.remove(title) // found: count-out-of-step
    }

    fun shown(): Int = count
}

fun main() {
    val shelf = Shelf()
    shelf.add("Emma")
    shelf.take("Emma")
    println(shelf.shown())
}
