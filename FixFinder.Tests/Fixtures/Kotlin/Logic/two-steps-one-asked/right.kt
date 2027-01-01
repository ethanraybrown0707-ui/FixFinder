class Node(var next: Node?)

fun hasCycle(start: Node?): Boolean {
    var hare = start
    var tortoise = start
    while (true) {
        if (hare == null || hare!!.next == null) {
            return false
        }
        tortoise = tortoise!!.next
        hare = hare.next!!.next
        if (hare === tortoise) {
            return true
        }
    }
}

fun main() {
    println(hasCycle(Node(Node(null))))
}
