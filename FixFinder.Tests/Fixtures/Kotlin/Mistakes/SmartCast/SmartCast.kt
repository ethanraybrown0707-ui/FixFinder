class Box(var item: String?)

fun main() {
    val box = Box("a")
    if (box.item != null) {
        println(box.item.length)
    }
}
