import java.io.File

fun firstLine(name: String): String {
    return File(name).bufferedReader().use { reader -> reader.readLine() }
}

fun main() {
    val file = File.createTempFile("marks", ".txt")
    file.writeText("70")
    println(firstLine(file.path))
    println(file.delete())
}
