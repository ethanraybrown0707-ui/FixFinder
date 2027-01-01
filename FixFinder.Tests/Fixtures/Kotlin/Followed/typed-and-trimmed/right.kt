fun main() {
    val typed = readln()
    val people = typed.trim().toInt()
    if (people <= 0) return
    println(100 / typed.trim().toInt())
}
