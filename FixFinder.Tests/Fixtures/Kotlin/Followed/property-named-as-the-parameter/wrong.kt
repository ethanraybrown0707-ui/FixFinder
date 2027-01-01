class Pins {
    private val pins = mutableListOf("a", "b", "c", "d")

    fun doubled(): Int {
        for (pin in pins) {
            this.pins.add(pin + pin) // found: changed-while-looping
        }
        return pins.size
    }
}

fun main() {
    println(Pins().doubled())
}
