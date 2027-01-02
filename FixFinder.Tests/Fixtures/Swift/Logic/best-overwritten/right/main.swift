func longestRising(_ items: [Int]) -> Int {
    var ends = Array(repeating: 0, count: items.count + 1)
    var longest = 0
    for i in items.indices {
        var length = 0
        for j in stride(from: 1, through: longest, by: 1) {
            if items[ends[j]] < items[i] {
                length = j
            }
        }
        if length == longest || items[i] < items[ends[length + 1]] {
            ends[length + 1] = i
            longest = max(longest, length + 1)
        }
    }
    return longest
}

print(longestRising([4, 1, 5, 3, 7, 6, 2]))
