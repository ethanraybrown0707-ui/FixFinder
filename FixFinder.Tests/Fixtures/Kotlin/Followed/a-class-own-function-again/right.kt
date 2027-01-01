open class Shape {
    open fun sides(): Int {
        return 4
    }
}

class Square : Shape() {
    override fun sides(): Int {
        return super.sides()
    }
}

fun main() {
    println(Square().sides())
}
