enum BankError: Error { case tooLittle }

struct Account {
    var balance: Int

    mutating func withdraw(_ amount: Int) throws {
        if balance < amount { throw BankError.tooLittle }
        balance -= amount
    }
}

var account = Account(balance: 50)
do {
    try account.withdraw(80)
} catch {
    print("not enough")
}
print(account.balance)
