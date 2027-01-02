func find(_ marks: [Int], _ wanted: Int) -> Int {
    var low = 0
    var high = marks.count - 1
    while low < high { // endless: loop-can-get-stuck
        let middle = (low + high) / 2
        if marks[middle] <= wanted {
            low = middle
        } else {
            high = middle - 1
        }
    }
    return low
}

print(find([10, 20, 30, 40], 40))
