func maxSubarray(_ items: [Int]) -> Int {
    var current = 0
    var best = 0
    for item in items {
        current = max(0, current + item)
        best = max(best, current)
    }
    return best
}

print(maxSubarray([4, -5, 2, 1, -1, 3]))
