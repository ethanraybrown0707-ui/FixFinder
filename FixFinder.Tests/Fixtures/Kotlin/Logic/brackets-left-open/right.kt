fun balanced(text: String): Boolean {
    var depth = 0
    for (bracket in text) {
        if (bracket == '(') {
            depth += 1
        } else {
            depth -= 1
            if (depth < 0) {
                return false
            }
        }
    }
    return depth == 0
}

fun main() {
    println(balanced("(("))
}
