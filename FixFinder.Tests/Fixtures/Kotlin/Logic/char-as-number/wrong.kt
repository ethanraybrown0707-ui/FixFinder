fun main() {
    var total = 0
    for (digit in "123") {
        total += digit.code
    }
    println(total)
}
