class Pins {
    private val pins = mutableListOf("a", "b", "c", "d")

    fun doubled(pins: List<String>): Int {
        for (pin in pins) {
            this.pins.add(pin + pin)
        }
        return this.pins.size
    }
}

fun main() {
    println(Pins().doubled(listOf("e")))
}
