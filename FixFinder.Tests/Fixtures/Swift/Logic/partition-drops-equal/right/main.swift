func quickSort(_ items: [Int]) -> [Int] {
    if items.isEmpty {
        return items
    }
    let pivot = items[0]
    let rest = items.dropFirst()
    let below = rest.filter { $0 < pivot }
    let above = rest.filter { $0 >= pivot }
    return quickSort(below) + [pivot] + quickSort(above)
}

print(quickSort([3, 1, 2, 3, 1]))
