import java.sql.Connection
import java.sql.DriverManager

fun ageOf(database: Connection, name: String): Int {
    val asked = database.prepareStatement("SELECT age FROM people WHERE name = ?")
    asked.setString(1, name)
    val found = asked.executeQuery()
    return if (found.next()) found.getInt("age") else 0
}

fun main() {
    val name = readln()
    val database = DriverManager.getConnection("jdbc:sqlite:people.db")
    println(ageOf(database, name))
}
