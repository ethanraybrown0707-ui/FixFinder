var known: [Int: Int] = [:]

func fib(_ n: Int) -> Int {
    if n < 2 {
        return n
    }
    if let answer = known[n] {
        return answer
    }
    let answer = fib(n - 1) + fib(n - 2)
    known[n] = answer
    return answer
}

print(fib(20))
