func pascal(_ n: Int) -> [[Int]] {
    var rows = [[1]]
    for r in 1..<n {
        var row: [Int] = []
        for c in 0..<r + 1 {
            let upleft = c > 0 ? rows[r - 1][c - 1] : 0
            let upright = c < r ? rows[r - 1][c] : 0
            row.append(upleft + upright)
        }
        rows.append(row)
    }
    return rows
}

print(pascal(5))
