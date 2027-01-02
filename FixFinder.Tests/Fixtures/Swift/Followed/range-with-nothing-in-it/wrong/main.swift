func show(_ marks: [Int]) {
    for place in 1...marks.count { // stops: range-backwards
        print(place, marks[place - 1])
    }
}

show([])
