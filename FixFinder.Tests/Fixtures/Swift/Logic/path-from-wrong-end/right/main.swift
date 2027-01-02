let far = 1_000_000_000
let graph = [[(1, 4), (2, 1)], [(3, 1)], [(1, 2), (3, 5)], []]
var distances = [0, far, far, far]
var done = [false, false, false, false]
for _ in 0..<4 {
    var node = -1
    for each in 0..<4 where !done[each] && (node == -1 || distances[each] < distances[node]) {
        node = each
    }
    done[node] = true
    for (next, length) in graph[node] {
        distances[next] = min(distances[next], distances[node] + length)
    }
}
print(distances)
