fun main() {
    var first = 1
    var second = 2
    val held = first
    first = second
    second = held
    println("$first $second")
}
