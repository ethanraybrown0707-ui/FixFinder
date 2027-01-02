struct Point { let x: Int; let y: Int }
var seen = Set<Point>()
seen.insert(Point(x: 1, y: 2))
print(seen.count)
