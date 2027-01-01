object Site {
    private val address: String by lazy { "localhost" }

    fun address(): String {
        return address() // stops: recursion-never-ends
    }
}

fun main() {
    println(Site.address())
}
