interface Shape {
    fun area(): Double
}

class Square(val side: Double) : Shape

fun main() {
    println(Square(2.0).area())
}
