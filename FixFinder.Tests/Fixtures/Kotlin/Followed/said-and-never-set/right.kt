fun main() {
    val names = listOf("Ada", "Bob")
    var found = false
    for (name in names) {
        if (name == "Bob") {
            found = true
        }
    }
    if (found) println("found")
}
