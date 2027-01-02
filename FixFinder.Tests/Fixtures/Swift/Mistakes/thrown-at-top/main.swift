enum BankError: Error { case tooLittle }
func take(_ amount: Int) throws -> Int {
    if amount > 100 { throw BankError.tooLittle }
    return 100 - amount
}
print(try take(300))
