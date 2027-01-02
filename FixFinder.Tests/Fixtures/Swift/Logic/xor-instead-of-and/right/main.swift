func ones(_ start: Int) -> Int {
    var n = start
    var count = 0
    while n != 0 {
        n = n & (n - 1)
        count += 1
    }
    return count
}

print(ones(127))
