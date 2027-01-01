fun main() {
    var total = 0
    for (digit in "123") {
        total += digit.digitToInt()
    }
    println(total)
}
