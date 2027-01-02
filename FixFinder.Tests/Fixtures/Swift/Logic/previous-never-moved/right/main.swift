final class Node {
    let value: Int
    var next: Node?

    init(_ value: Int, _ next: Node?) {
        self.value = value
        self.next = next
    }
}

func reversed(_ first: Node?) -> Node? {
    var previous: Node? = nil
    var node = first
    while node != nil {
        let following = node!.next
        node!.next = previous
        previous = node
        node = following
    }
    return previous
}

print(reversed(Node(1, Node(2, nil)))?.value ?? 0)
