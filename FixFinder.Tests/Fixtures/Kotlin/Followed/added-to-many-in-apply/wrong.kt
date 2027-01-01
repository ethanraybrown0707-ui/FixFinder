class Basket {
    private val fruit = mutableListOf("apple", "pear", "fig")

    fun fill(vararg fruit: String): Int {
        apply {
            for (each in this.fruit) {
                this.fruit.add(each) // found: changed-while-looping
            }
        }
        return this.fruit.size
    }
}

fun main() {
    println(Basket().fill("plum"))
}
