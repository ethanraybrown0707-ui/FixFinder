func evens(_ items: [Int]) -> [Int] {
    var found: [Int] = []
    for item in items {
        if item % 2 == 0 {
            found.append(item)
        }
    }
    return items
}

print(evens([1, 2, 3, 4]))
