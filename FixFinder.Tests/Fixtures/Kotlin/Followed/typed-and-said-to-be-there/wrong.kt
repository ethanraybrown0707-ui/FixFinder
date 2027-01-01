fun main() {
    val people = readLine()!!.toInt()
    if (people < 0) return
    println(100 % people) // stops: division-by-zero
}
