class Node(val value: Int, var next: Node?)

fun reverse(head: Node?): Node? {
    var previous: Node? = null
    var node = head
    while (node != null) {
        val following = node.next
        node.next = previous
        previous = node
        node = following
    }
    return previous
}

fun main() {
    println(reverse(Node(1, Node(2, Node(3, null))))?.value)
}
