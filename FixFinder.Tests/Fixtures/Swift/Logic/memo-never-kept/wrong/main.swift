var known: [Int: Int] = [:]

func fib(_ n: Int) -> Int {
    if n < 2 {
        return n
    }
    if let answer = known[n] {
        return answer
    }
    return fib(n - 1) + fib(n - 2)
}

print(fib(20))
