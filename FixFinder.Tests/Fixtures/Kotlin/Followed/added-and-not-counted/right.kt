class Shelf {
    private val books = mutableListOf<String>()
    private var count = 0

    fun add(title: String) {
        books.add(title)
        count++
    }

    fun take(title: String) {
        if (books.remove(title)) count--
    }

    fun shown(): Int = count
}

fun main() {
    val shelf = Shelf()
    shelf.add("Emma")
    shelf.take("Emma")
    println(shelf.shown())
}
