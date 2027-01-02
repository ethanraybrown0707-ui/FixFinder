func total(_ price: Int, _ postage: Int) -> Int {
    var sum = price + postage // found: overwritten-before-read
    sum = price * 2
    return sum
}

print(total(10, 3))
