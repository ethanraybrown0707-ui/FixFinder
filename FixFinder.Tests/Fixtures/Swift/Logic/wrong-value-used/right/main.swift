func average(_ marks: [Int]) -> Int {
    let total = marks.reduce(0, +)
    let average = total / marks.count
    return average
}

print(average([70, 80, 90]))
