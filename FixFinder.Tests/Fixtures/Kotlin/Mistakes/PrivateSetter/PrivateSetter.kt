class Account {
    var balance = 5
        private set
}

fun main() {
    val account = Account()
    account.balance = 6
    println(account.balance)
}
