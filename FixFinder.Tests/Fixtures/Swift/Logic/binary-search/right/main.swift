func find(_ items: [Int], _ wanted: Int) -> Int {
    var low = 0
    var high = items.count - 1
    while low <= high {
        let middle = (low + high) / 2
        if items[middle] == wanted {
            return middle
        } else if items[middle] < wanted {
            low = middle + 1
        } else {
            high = middle - 1
        }
    }
    return -1
}

print(find([1, 3, 5, 7], 7))
