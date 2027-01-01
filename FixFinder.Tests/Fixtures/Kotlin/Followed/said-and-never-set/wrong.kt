fun main() {
    val names = listOf("Ada", "Bob")
    var found = false
    for (name in names) {
        if (name == "Bob") {
            println("looking at Bob")
        }
    }
    if (found) println("found") // found: flag-never-set
}
