enum BankError: Error { case tooLittle }
func take(_ amount: Int) throws -> Int {
    if amount > 100 { throw BankError.tooLittle }
    return 100 - amount
}
func show() {
    let left = try take(30)
    print(left)
}
show()
