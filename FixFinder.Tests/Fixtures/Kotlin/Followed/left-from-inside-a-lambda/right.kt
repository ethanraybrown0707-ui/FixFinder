import java.util.concurrent.locks.ReentrantLock
import kotlin.concurrent.withLock

class Till(private var coins: Int) {
    private val lock = ReentrantLock()

    private fun take(wanted: Int): Boolean {
        lock.withLock {
            if (wanted > coins) return false
            coins -= wanted
        }
        return true
    }

    fun pay(wanted: Int): String {
        if (!take(wanted)) return "not enough"
        return "paid, $coins left"
    }
}

fun main() {
    println(Till(5).pay(8))
}
