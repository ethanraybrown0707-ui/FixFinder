fun squareRoot(x: Double, closeness: Double): Double {
    var guess = x / 2
    while (Math.abs(x - guess * guess) > closeness) {
        guess = (guess + x / guess) / 2
    }
    return guess
}

fun main() {
    println("%.2f".format(squareRoot(16.0, 0.001)))
}
