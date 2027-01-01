fun evaluate(tokens: List<String>): Int {
    val stack = ArrayDeque<Int>()
    for (token in tokens) {
        if (token in listOf("+", "-", "*")) {
            val b = stack.removeLast()
            val a = stack.removeLast()
            stack.addLast(when (token) {
                "+" -> a + b
                "-" -> a - b
                else -> a * b
            })
        } else {
            stack.addLast(token.toInt())
        }
    }
    return stack.removeLast()
}

fun main() {
    println(evaluate(listOf("10", "2", "-", "3", "*")))
}
