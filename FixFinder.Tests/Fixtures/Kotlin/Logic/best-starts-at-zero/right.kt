fun warmest(temperatures: List<Int>): Int {
    var best = temperatures[0]
    for (temperature in temperatures) {
        if (temperature > best) {
            best = temperature
        }
    }
    return best
}

fun main() {
    println(warmest(listOf(-7, -3, -9)))
}
