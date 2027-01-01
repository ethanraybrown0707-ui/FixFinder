fun inRange(mark: Int): Boolean {
    return mark >= 0 || mark <= 100 // found: always-true
}

fun main() {
    println(inRange(150))
}
