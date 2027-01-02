func primesUpTo(_ max: Int) -> [Int] {
    var primes: [Int] = []
    for n in 2...max {
        if primes.contains(where: { n % $0 != 0 }) {
            primes.append(n)
        }
    }
    return primes
}

print(primesUpTo(30))
