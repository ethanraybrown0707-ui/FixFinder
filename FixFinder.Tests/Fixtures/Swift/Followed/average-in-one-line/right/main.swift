func average(_ marks: [Int]) -> Int {
    return marks.isEmpty ? 0 : marks.reduce(0, +) / marks.count
}

print(average([]))
