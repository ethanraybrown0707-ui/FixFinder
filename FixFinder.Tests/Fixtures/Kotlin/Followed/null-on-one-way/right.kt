fun shown(name: String?): Int {
    if (name == null) {
        println("no name")
        return 0
    }
    return name.length
}

fun main() {
    println(shown(null))
}
