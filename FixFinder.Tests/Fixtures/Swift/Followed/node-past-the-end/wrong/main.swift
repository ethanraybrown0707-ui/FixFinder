final class Node {
    let value: Int
    var next: Node?

    init(_ value: Int, _ next: Node?) {
        self.value = value
        self.next = next
    }
}

func last(_ first: Node) -> Int {
    var node: Node? = first
    while node != nil {
        node = node!.next
    }
    return node!.value // stops: null-used
}

print(last(Node(1, Node(2, nil))))
