func show(_ marks: [Int]) {
    for place in stride(from: 1, through: marks.count, by: 1) {
        print(place, marks[place - 1])
    }
}

show([])
