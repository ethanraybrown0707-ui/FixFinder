func countDown(_ n: Int) -> Int {
    return countDown(n - 1) + 1
}
print(countDown(3))
