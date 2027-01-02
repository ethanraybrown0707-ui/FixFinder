enum BankError: Error { case tooLittle }

func take(_ amount: Int) throws -> Int {
    if amount > 20 { throw BankError.tooLittle }
    return 20 - amount
}

func show() {
    let left = try take(30)
    print(left)
}

do {
    try show()
} catch {
    print("not enough")
}
