class Counter {
    var count = 0
    companion object {
        fun show() = println(count)
    }
}

fun main() {
    Counter.show()
}
