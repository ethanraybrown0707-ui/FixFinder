open class Animal {
    open fun sound(): String {
        return "..."
    }
}

class Dog : Animal() {
    override fun sounds(): String {
        return "Woof"
    }
}

fun main() {
    println(Dog().sound())
}
