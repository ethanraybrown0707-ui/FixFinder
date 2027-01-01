fun backwards(word: String): String {
    var turned = ""
    for (i in word.indices) {
        turned += word[word.length - 1 - i]
    }
    return turned
}

fun main() {
    println(backwards("abc"))
}
