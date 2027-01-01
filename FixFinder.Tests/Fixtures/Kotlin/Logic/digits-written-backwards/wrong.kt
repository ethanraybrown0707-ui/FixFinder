fun toBase(start: Int, base: Int): String {
    val digits = "0123456789ABCDEF"
    var number = start
    var result = ""
    while (number > 0) {
        result = result + digits[number % base]
        number /= base
    }
    return result
}

fun main() {
    println(toBase(3005, 16))
}
