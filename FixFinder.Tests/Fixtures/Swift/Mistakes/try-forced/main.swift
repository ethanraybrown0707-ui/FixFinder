enum BankError: Error { case tooLittle(Int) }
func take(_ amount: Int) throws -> Int {
    if amount > 100 { throw BankError.tooLittle(amount) }
    return 100 - amount
}
let left = try! take(300)
print(left)
