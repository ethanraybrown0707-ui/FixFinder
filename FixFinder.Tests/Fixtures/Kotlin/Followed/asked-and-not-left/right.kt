fun share(total: Int, people: Int): Int {
    if (people == 0) {
        println("nobody to share with")
        return 0
    }
    return total / people
}

fun main() {
    println(share(12, 0))
}
