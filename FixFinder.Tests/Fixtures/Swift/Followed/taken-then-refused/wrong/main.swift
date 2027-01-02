enum BankError: Error { case tooLittle }

struct Account {
    var balance: Int

    mutating func withdraw(_ amount: Int) throws {
        balance -= amount
        if balance < 0 { throw BankError.tooLittle } // found: changed-before-refusing
    }
}

var account = Account(balance: 50)
do {
    try account.withdraw(80)
} catch {
    print("not enough")
}
print(account.balance)
