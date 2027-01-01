fun main() {
    val price = 200
    var total = price * 12 / 10 // found: overwritten-before-read
    total = price - 20
    println(total)
}
