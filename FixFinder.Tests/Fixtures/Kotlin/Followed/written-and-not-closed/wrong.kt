import java.io.File

fun main() {
    val file = File.createTempFile("marks", ".txt")
    val writer = file.bufferedWriter() // found: resource-not-closed
    writer.write("70")
    println(file.readText())
    file.delete()
}
