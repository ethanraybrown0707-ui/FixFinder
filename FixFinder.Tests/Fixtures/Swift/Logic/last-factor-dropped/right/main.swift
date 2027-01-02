func factors(_ n: Int) -> [Int] {
    if n == 1 {
        return [Int]()
    }
    var i = 2
    while i * i <= n {
        if n % i == 0 {
            return [i] + factors(n / i)
        }
        i += 1
    }
    return [n]
}

print(factors(60))
