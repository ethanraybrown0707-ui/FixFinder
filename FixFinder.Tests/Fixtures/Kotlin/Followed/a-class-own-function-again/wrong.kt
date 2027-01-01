open class Shape {
    open fun sides(): Int {
        return 4
    }
}

class Square : Shape() {
    override fun sides(): Int {
        return sides() // stops: recursion-never-ends
    }
}

fun main() {
    println(Square().sides())
}
