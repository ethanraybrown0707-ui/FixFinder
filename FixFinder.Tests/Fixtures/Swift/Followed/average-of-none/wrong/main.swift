func average(_ marks: [Int]) -> Int {
    var total = 0
    for mark in marks {
        total += mark
    }
    return total / marks.count // stops: division-by-zero
}

print(average([]))
