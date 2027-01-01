fun waysToPay(coins: List<Int>, total: Int): Int {
    if (total == 0) {
        return 1
    }
    if (total < 0 || coins.isEmpty()) {
        return 0
    }
    return waysToPay(coins, total - coins.first()) + waysToPay(coins.drop(1), total)
}

fun main() {
    println(waysToPay(listOf(1, 5, 10, 25), 11))
}
