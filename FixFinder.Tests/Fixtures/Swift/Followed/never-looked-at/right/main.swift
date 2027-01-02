func priced(_ price: Int) -> Int {
    let withTax = price * 12 / 10
    return withTax
}

print(priced(200))
