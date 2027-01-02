final class Node {
    var next: Node?

    init(_ next: Node?) {
        self.next = next
    }
}

func hasCycle(_ start: Node?) -> Bool {
    var hare = start
    var tortoise = start
    while true {
        if hare == nil || hare!.next == nil {
            return false
        }
        tortoise = tortoise!.next
        hare = hare!.next!.next
        if hare === tortoise {
            return true
        }
    }
}

print(hasCycle(Node(Node(nil))))
