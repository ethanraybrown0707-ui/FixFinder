func waysToPay(_ coins: [Int], _ total: Int) -> Int {
    if total == 0 {
        return 1
    }
    if total < 0 || coins.isEmpty {
        return 0
    }
    return waysToPay(coins, total - coins[0]) + waysToPay(Array(coins.dropFirst()), total)
}

print(waysToPay([1, 5, 10, 25], 11))
