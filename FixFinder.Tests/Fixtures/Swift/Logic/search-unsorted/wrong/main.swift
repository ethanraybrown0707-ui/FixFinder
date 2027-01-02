func find(_ items: [Int], _ wanted: Int) -> Int {
    var low = 0
    var high = items.count - 1
    while low <= high {
        let middle = low + (high - low) / 2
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

let marks = [70, 40, 90, 10]
print(find(marks, 10))
