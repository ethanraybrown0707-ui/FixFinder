func average(_ marks: [Int]) -> Int {
    var total = 0
    for mark in marks {
        total += mark
    }
    if marks.isEmpty {
        return 0
    }
    return total / marks.count
}

print(average([]))
