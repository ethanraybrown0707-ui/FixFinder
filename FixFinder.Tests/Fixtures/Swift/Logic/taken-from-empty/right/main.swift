func reachable(_ graph: [[Int]], _ start: Int, _ goal: Int) -> Bool {
    var waiting = [start]
    var seen: Set<Int> = [start]
    while !waiting.isEmpty {
        let node = waiting.removeFirst()
        if node == goal {
            return true
        }
        for next in graph[node] where !seen.contains(next) {
            seen.insert(next)
            waiting.append(next)
        }
    }
    return false
}

print(reachable([[1, 2], [3], [3], [], [0]], 0, 4))
