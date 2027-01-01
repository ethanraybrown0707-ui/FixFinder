fun main() {
    val row = mutableListOf(0, 0, 0)
    val grid = List(3) { row.toMutableList() }
    grid[0][0] = 5
    println(grid)
}
