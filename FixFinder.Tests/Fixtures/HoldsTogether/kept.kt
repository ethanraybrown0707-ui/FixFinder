fun shareOfThoseKept(names: List<String>): Int {
    val kept = mutableListOf<String>()
    names.forEach(kept::add)
    if (kept.size == 0) return 1
    return 10 / kept.size
}

fun shareOfThosePut(names: List<String>): Int {
    val kept = mutableListOf<String>()
    val put: (String) -> Boolean = kept::add
    for (name in names) put(name)
    return if (kept.isEmpty()) 1 else 10 / kept.size
}

fun shareWithNoQuestion(names: List<String>): Int {
    val kept = mutableListOf<String>()
    names.filterTo(kept) { it.length > 3 }
    return 10 / kept.size // fails: division-by-zero
}

fun fail(what: String): Nothing = throw IllegalStateException(what)

fun fail(what: String, line: Int): Nothing = fail("$what on line $line")

fun lengthOf(name: String?): Int {
    if (name == null) fail("no name", 3)
    return name.length
}

fun main() {
    val names = listOf("Ada", "Grace")
    println("${shareOfThoseKept(names)} ${shareOfThosePut(names)} ${shareWithNoQuestion(names)} ${lengthOf("Ada")}")
}
