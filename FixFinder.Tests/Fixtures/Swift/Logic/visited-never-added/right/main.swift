let graph = [[1], [2], [0, 3], []]
var visited = Set<Int>()

func reach(_ node: Int) -> Int {
    if visited.contains(node) {
        return 0
    }
    visited.insert(node)
    var count = 1
    for next in graph[node] {
        count += reach(next)
    }
    return count
}

print(reach(0))
