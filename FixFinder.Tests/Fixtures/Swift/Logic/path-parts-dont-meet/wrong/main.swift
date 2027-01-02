let far = 1_000_000_000
let n = 4
var distances = [[0, 4, 1, far], [far, 0, far, 1], [far, 2, 0, 5], [far, far, far, 0]]
for k in 0..<n {
    for i in 0..<n {
        for j in 0..<n {
            distances[i][j] = min(distances[i][j], distances[i][k] + distances[j][k])
        }
    }
}
print(distances[0])
