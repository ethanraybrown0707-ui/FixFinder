fun parse(text: String): Int {
    try {
        return text.toInt()
    } catch (e: NumberFormatException) {
        throw IllegalStateException("bad mark", e)
    }
}

fun main() {
    println(parse("x"))
}
