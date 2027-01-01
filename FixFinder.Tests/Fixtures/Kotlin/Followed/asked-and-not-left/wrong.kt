fun share(total: Int, people: Int): Int {
    if (people == 0) {
        println("nobody to share with")
    }
    return total / people // stops: division-by-zero
}

fun main() {
    println(share(12, 0))
}
