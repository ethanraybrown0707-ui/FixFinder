fun main() {
    val price = 200
    val withTax = price * 12 / 10 // found: value-never-read
    println(price)
}
