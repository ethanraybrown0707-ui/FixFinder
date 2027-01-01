fun main() {
    val names = listOf("Ada", "Bob")
    var i = 0
    while (i <= names.size) {
        println(names[i]) // stops: index-out-of-range
        i++
    }
}
