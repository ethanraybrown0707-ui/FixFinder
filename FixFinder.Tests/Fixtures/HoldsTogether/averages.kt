fun ofNothing(marks: List<Int>): Int = marks.sum() / marks.size // fails: division-by-zero

fun keptFirst(marks: List<Int>): Int {
    val total = marks.sum()
    return total % marks.size // fails: division-by-zero
}

fun askedFirst(marks: MutableList<Int>): Int {
    if (marks.isEmpty()) return 0
    marks.sort()
    marks.shuffle()
    return marks.sum() / marks.size
}

fun askedInPassing(marks: List<Int>): Int = if (marks.isNotEmpty()) marks.sumOf { it } / marks.size else 0

fun askedOfWhatMayBeNull(marks: List<Int>?): Int {
    if (marks.isNullOrEmpty()) return 0
    return marks.sum() / marks.size
}

fun bestFirst(marks: List<Int>): Int {
    val best = marks.max()
    return best / marks.size
}

fun requiredToHaveSome(marks: List<Int>): Int {
    require(marks.isNotEmpty()) { "nothing to divide by" }
    var total = 0
    marks.forEach { total += it }
    return total / marks.size
}

fun main() {
    val marks = mutableListOf(70, 80)
    println(ofNothing(marks) + keptFirst(marks) + askedFirst(marks) + askedInPassing(marks))
    println(askedOfWhatMayBeNull(null) + bestFirst(marks) + requiredToHaveSome(marks))
}
