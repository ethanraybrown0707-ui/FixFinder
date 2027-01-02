func kth(_ items: [Int], _ k: Int) -> Int {
    let pivot = items[0]
    let below = items.filter { $0 < pivot }
    let above = items.filter { $0 > pivot }
    let lessOrEqual = items.count - above.count
    if k < below.count {
        return kth(below, k)
    }
    if k >= lessOrEqual {
        return kth(above, k - lessOrEqual)
    }
    return pivot
}

print(kth([3, 1, 4, 5], 2))
