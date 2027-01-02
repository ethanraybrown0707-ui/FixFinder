func subsets(_ items: [Int]) -> [[Int]] {
    if items.isEmpty {
        return [[]]
    }
    let first = items[0]
    let rest = subsets(Array(items.dropFirst()))
    return rest + rest.map { [first] + $0 }
}

print(subsets([1, 2, 3]))
