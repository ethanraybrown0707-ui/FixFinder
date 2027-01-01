import java.io.File

fun main() {
    val file = File.createTempFile("marks", ".txt")
    file.bufferedWriter().use { writer -> writer.write("70") }
    println(file.readText())
    file.delete()
}
