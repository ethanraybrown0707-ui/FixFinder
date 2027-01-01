fun ones(start: Int): Int {
    var n = start
    var count = 0
    while (n != 0) {
        n = n xor (n - 1)
        count += 1
    }
    return count
}

fun main() {
    println(ones(127))
}
