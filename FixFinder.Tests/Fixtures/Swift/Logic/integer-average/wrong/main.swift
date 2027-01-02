func average(_ marks: [Int]) -> Double {
    let total = marks.reduce(0, +)
    return Double(total / marks.count)
}

print(average([3, 4]))
