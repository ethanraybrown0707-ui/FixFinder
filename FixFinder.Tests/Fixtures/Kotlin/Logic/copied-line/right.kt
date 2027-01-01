class Box(val width: Int, val height: Int)

fun main() {
    val box = Box(3, 8)
    var width = 0
    var height = 0
    width = box.width
    height = box.height
    println(width * height)
}
