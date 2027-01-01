class Account(private var balance: Int) {
    fun withdraw(amount: Int) {
        if (balance < amount) throw IllegalStateException("not enough money")
        balance -= amount
    }

    fun shown(): Int = balance
}

fun main() {
    val account = Account(50)
    try {
        account.withdraw(80)
    } catch (refused: IllegalStateException) {
        println(refused.message)
    }
    println(account.shown())
}
