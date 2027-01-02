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
    while node!.next != nil {
        node = node!.next
    }
    return node!.value
}

print(last(Node(1, Node(2, nil))))
