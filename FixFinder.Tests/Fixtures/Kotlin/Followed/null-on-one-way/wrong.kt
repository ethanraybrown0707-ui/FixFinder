fun shown(name: String?): Int {
    if (name == null) {
        println("no name")
    }
    return name!!.length // stops: null-used
}

fun main() {
    println(shown(null))
}
