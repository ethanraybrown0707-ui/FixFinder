func priced(_ price: Int) -> Int {
    let withTax = price * 12 / 10 // found: value-never-read
    return price
}

print(priced(200))
