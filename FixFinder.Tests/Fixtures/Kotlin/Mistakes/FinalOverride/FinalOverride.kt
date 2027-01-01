open class Animal {
    fun sound(): String {
        return "..."
    }
}

class Dog : Animal() {
    override fun sound(): String {
        return "Woof"
    }
}

fun main() {
    println(Dog().sound())
}
