fun lastLetter(word: String): Char {
    return word[word.length] // stops: index-out-of-range
}

fun main() {
    println(lastLetter("Ada"))
}
