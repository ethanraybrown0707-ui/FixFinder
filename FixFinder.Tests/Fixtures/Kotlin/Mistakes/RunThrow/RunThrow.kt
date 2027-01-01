fun withdraw(balance: Int, amount: Int): Int {
    if (amount > balance) throw IllegalArgumentException("not enough money")
    return balance - amount
}

fun main() {
    println(withdraw(5, 10))
}
