import kotlinx.coroutines.*
import kotlinx.coroutines.flow.Flow

fun main() = runBlocking {
    val job = launch {
        delay(100)
        println("done")
    }
    job.join()
    val answers = listOf(1, 2).map { async { it * 2 } }
    println(answers.awaitAll().sum())
    val total: Int = "three"
}

suspend fun load(): Int {
    delay(10)
    return withContext(Dispatchers.IO) { 3 }
}
