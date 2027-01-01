fun share(total: Int, people: Int): Int {
    require(people > 0) { "there has to be someone to share with" }
    return total / people
}

fun main() {
    println(share(12, 0)) // stops: contract-broken
}
