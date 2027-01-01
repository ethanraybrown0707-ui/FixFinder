import java.io.File

fun firstLine(name: String): String {
    val reader = File(name).bufferedReader() // found: resource-not-closed
    return reader.readLine()
}

fun main() {
    val file = File.createTempFile("marks", ".txt")
    file.writeText("70")
    println(firstLine(file.path))
    println(file.delete())
}
