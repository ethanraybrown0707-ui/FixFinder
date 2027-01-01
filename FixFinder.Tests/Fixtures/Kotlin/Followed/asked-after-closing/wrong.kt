import java.io.BufferedReader
import java.io.StringReader

fun main() {
    val reader = BufferedReader(StringReader("70"))
    reader.close()
    println(reader.readLine()) // stops: used-after-close
}
