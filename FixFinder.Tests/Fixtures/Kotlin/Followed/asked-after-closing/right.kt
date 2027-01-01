import java.io.BufferedReader
import java.io.StringReader

fun main() {
    val reader = BufferedReader(StringReader("70"))
    println(reader.readLine())
    reader.close()
}
