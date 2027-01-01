fun toBase(start: Int, base: Int): String {
    val digits = "0123456789ABCDEF"
    var number = start
    var result = ""
    while (number > 0) {
        result = digits[number % base] + result
        number /= base
    }
    return result
}

fun main() {
    println(toBase(3005, 16))
}
