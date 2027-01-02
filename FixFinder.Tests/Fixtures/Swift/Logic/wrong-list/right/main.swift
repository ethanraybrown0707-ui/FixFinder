func bucketSort(_ items: [Int], _ largest: Int) -> [Int] {
    var counts = Array(repeating: 0, count: largest)
    for item in items {
        counts[item] += 1
    }
    var sorted: [Int] = []
    for (i, count) in counts.enumerated() {
        for _ in 0..<count { sorted.append(i) }
    }
    return sorted
}

print(bucketSort([3, 1, 2, 1], 5))
