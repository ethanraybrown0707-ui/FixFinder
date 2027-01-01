fun shout(text: String): String {
    return text.uppercase()
}

fun main() {
    println(shout(readlnOrNull()))
}
