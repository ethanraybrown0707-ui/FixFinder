let far = 1_000_000_000
var edges = [[0, 1, 4], [0, 2, 1], [2, 1, 2], [1, 3, 1], [2, 3, 5]]
var distances = [0, far, far, far]
for _ in 0..<3 {
    for e in edges.indices {
        let (from, to, length) = (edges[e][0], edges[e][1], edges[e][2])
        distances[to] = min(distances[from] + length, distances[to])
    }
}
print(distances)
