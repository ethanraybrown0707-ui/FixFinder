interface Shape {
    fun area(): Double
}

class Square(val side: Double) : Shape {
    fun area(): Double {
        return side * side
    }
}

fun main() {
    println(Square(2.0).area())
}
