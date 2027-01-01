import org.springframework.stereotype.Service
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.Assertions.assertEquals
import javafx.application.Application
import javafx.stage.Stage

@Service
class Marks : Application() {
    override fun start(stage: Stage) {
        stage.title = "Marks"
        stage.show()
        super.start(stage)
    }

    @Test
    fun adds() {
        assertEquals(4, 2 + 2)
    }
}

fun show(application: Application): String = application.toString()

fun main() {
    Application.launch(Marks::class.java)
    val marks = Marks()
    marks.stop()
    println(show(marks).length)
}
