class Node(val value: Int) {
    var left: Node? = null
    var right: Node? = null
}

fun insert(node: Node?, value: Int): Node {
    if (node == null) return Node(value)
    if (value < node.value) {
        node.left = insert(node.left, value)
    } else {
        node.right = insert(node.right, value)
    }
    return node
}

fun main() {
    var root: Node? = null
    for (value in listOf(5, 3, 8)) root = insert(root, value)
    println(root?.left?.value)
}
