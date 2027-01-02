func choices(_ first: Int, _ last: Int, _ count: Int) -> [[Int]] {
    if count == 0 {
        return [[]]
    }
    var found: [[Int]] = []
    for start in stride(from: first, through: last, by: 1) {
        for rest in choices(start + 1, last, count - 1) {
            found.append([start] + rest)
        }
    }
    return found
}

print(choices(1, 4, 2))
