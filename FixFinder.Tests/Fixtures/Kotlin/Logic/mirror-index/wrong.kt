fun backwards(word: String): String {
    var turned = ""
    for (i in word.indices) {
        turned += word[word.length - i]
    }
    return turned
}

fun main() {
    println(backwards("abc"))
}
