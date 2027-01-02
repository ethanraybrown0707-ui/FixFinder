func knapsack(_ capacity: Int, _ weights: [Int], _ values: [Int]) -> Int {
    var table = Array(repeating: Array(repeating: 0, count: capacity + 1), count: weights.count + 1)
    for i in 1...weights.count {
        let weight = weights[i - 1]
        let value = values[i - 1]
        for j in 1...capacity {
            if weight <= j {
                table[i][j] = max(table[i - 1][j], value + table[i - 1][j - weight])
            } else {
                table[i][j] = table[i - 1][j]
            }
        }
    }
    return table[weights.count][capacity]
}

print(knapsack(7, [5, 4, 6, 3], [10, 40, 30, 50]))
