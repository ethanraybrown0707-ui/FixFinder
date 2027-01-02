func countdown(_ n: Int) -> Int {
    if n == 0 {
        return 0
    }
    return countdown(n - 1) + 1
}

print(countdown(5))
