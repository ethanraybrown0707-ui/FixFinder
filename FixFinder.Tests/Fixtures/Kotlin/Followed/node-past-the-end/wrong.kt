class Node(val value: Int, var next: Node?)

fun last(first: Node): Int {
    var node: Node? = first
    while (node != null) {
        node = node.next
    }
    return node!!.value // stops: null-used
}

fun main() {
    println(last(Node(1, Node(2, null))))
}
