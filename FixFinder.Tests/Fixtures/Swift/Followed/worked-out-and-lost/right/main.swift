func total(_ price: Int, _ postage: Int) -> Int {
    var sum = price + postage
    sum = sum * 2
    return sum
}

print(total(10, 3))
