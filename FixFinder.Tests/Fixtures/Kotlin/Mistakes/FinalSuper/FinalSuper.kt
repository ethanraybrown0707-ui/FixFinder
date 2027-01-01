class Animal(val name: String)

class Dog(name: String) : Animal(name)

fun main() {
    println(Dog("Rex").name)
}
