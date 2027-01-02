final class Node {
    let value: Int
    var left: Node?
    var right: Node?

    init(_ value: Int) {
        self.value = value
    }
}

@discardableResult
func insert(_ node: Node?, _ value: Int) -> Node {
    guard let node = node else { return Node(value) }
    if value < node.value {
        node.left = insert(node.left, value)
    } else {
        node.right = insert(node.right, value)
    }
    return node
}

let root = insert(nil, 5)
insert(root, 3)
insert(root, 8)
print(root.left?.value ?? 0)
