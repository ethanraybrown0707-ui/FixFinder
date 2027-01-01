object Site {
    private val address: String by lazy { "localhost" }

    fun address(): String {
        return address
    }
}

fun main() {
    println(Site.address())
}
