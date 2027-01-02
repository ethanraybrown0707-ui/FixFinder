func average(_ marks: [Int]) -> Double {
    let total = marks.reduce(0, +)
    return Double(total) / Double(marks.count)
}

print(average([3, 4]))
