class Account(private var balance: Int) {
    fun withdraw(amount: Int) {
        balance -= amount
        if (balance < 0) throw IllegalStateException("not enough money") // found: changed-before-refusing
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
