func biggest(_ numbers: [Int]) -> Int {
    var best = numbers[0]
    for number in numbers {
        if number > best {
            best = number
        }
    }
}
print(biggest([3, 9, 4]))
