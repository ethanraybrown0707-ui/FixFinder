enum class Light { RED, AMBER, GREEN }

fun action(light: Light): String {
    return when (light) {
        Light.RED -> "stop"
        Light.GREEN -> "go"
    }
}

fun main() {
    println(action(Light.RED))
}
