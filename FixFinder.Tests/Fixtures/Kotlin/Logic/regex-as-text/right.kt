fun main() {
    val line = "one  two   three"
    println(line.split(Regex("\\s+")).size)
}
