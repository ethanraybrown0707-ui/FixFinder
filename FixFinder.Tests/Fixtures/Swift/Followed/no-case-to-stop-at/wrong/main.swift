func countdown(_ n: Int) -> Int {
    if n == 0 {
        print("go")
    }
    return countdown(n - 1) + 1 // stops: recursion-never-ends
}

print(countdown(5))
