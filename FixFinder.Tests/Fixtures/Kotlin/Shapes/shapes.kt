@file:Suppress("unused")
package a.`is`.b

import a.b.*; import c.d as e

fun f1() {
    val a = 1
    val b = 2
    val c = 3
    f(a < b, c > (d))
    val less = a < b
    val x = foo<Int>(3)
    val y = foo<Int>
    val z = if (a < b && c > a) 1 else 2
    val t = a
        .plus(1)
        ?.minus(2)
        ?: 5
    val u = a
    -1
    val v = a +
        1
    val w = (a
        + 1)
    foo()
    { println("x") }
    foo() { 1 }
    foo { 1 } { 2 }
    foo(1)(2)
    a.b(1)[2]!!.c++
    return
}

fun f2(n: Int) = when {
    n in 1..5, n !in 3..9 -> "a"
    n is Int && n !is Long -> { "b" }
    else -> if (n > 3) "c" else "d"
}

fun f3(x: Any): Any = when (val y = x as? Int ?: return 5) {
    in 1..3 -> y
    !in 4..6 -> 0
    is Int if y > 5 -> 1
    is Comparable<*> -> 2
    else if y == 9 -> 3
    else -> throw Exception()
}

fun f4() {
    outer@ for ((i, x) in listOf(1).withIndex()) {
        for (y: Int in 1 until 5 step 2) {
            if (y == 3) continue@outer
            if (y == 4) break
        }
    }
    listOf(1).forEach lit@{ if (it == 1) return@lit; println(it) }
    listOf(1).map { x -> x * 2 }.filter { (it % 2) == 0 }
    mapOf(1 to 2).forEach { (k, v) -> println("$k=${v + 1} ${"a${k}"} \$no $ 5") }
    val g = fun(x: Int): Int { return x }
    val h: (Int, String) -> Unit = { _, _ -> }
    val i: (suspend () -> Unit)? = null
    val o = object : Runnable, Foo<Int>(3) { override fun run() {} }
    do { val q = 1 } while (q < 2)
    while (true);
    if (a) b
    else c
    if (a) else c
    if (a) b; else c
    try { a } catch (e: Exception) { b } finally { c }
    val r = try { a } catch (_: Exception) { b }
    a = b
    a += 1
    a[1] = 2
    a.b -= 3
    `my name`(1)
    val `x y` = 5
    @Suppress("X") val s = 1
    @Suppress("X") foo()
    fun inner(a: Int = 5, vararg b: String): Int = a
    class Local(val a: Int)
    data class P(val a: Int)
    String::class.java
    ::f1
    Foo::bar
    a.b::c
    this@f4.x
    super<Foo>.bar()
    super@f4.bar()
    val value = 5
    value
    val open = value
    data
    println(open)
    x!!.y
    !x
    !!x
    - -x
    a xor b shl 2
    a to b to c
    a ?: b ?: c
    a == b != c
    a..b step 2
    a in b == c
    a as Int + 5
    a as Int? ?: 5
    """raw $x ${y}
      "quoted" """"
    'c'; '\''; '\u0041'
    0xFFu; 1_000L; 1.5f; 1e3; .5; 5.toString(); 1.0.toInt()
    a.also { it }.let(::println)
    return@f4
}

enum class E(val n: Int) : I { A(1) { override fun x() = 1 }, @Dep B(2), C(3); companion object { val z = 1 }; abstract fun x(): Int }
enum class E2 { A, B, C }
enum class E3 { A, B, ; fun x() = 1 }

sealed class S<out T : Any>(private val a: Int = 1, vararg val b: String) : Base(a), I by foo(), J<T> where T : I {
    val p: Int get() = 5
    var q = 1
        private set
    var r: Int = 1
        get() { return field }
        set(value) { field = value }
    val s by lazy { 1 }
    lateinit var t: String
    init { println(a) }
    constructor() : this(1) { println(2) }
    constructor(a: String) : super(a)
    private companion object Named : I { const val X = 1 }
    inner class In
    object O
    interface II { fun a(): Int; val b: Int }
    operator fun plus(o: S<*>): S<*> = this
    abstract val u: List<Map<String, Int?>>
    fun <T> List<T>.second(): T = this[1]
    fun String?.isX(): Boolean = this == null
    val String.initial: Char get() = this[0]
    val <T> List<T>.last2: T
        get() = this[size - 1]
    infix fun Int.pow(o: Int): Int = 1
    fun interface F { fun run() }
    fun (() -> Int).twice() = this() + this()
    fun ext(f: Int.(String) -> Unit, g: (Int) -> (Int) -> Int) = 1
}

typealias H<T> = (T) -> Unit
context(a: Foo) fun withContext() = 1
suspend inline fun <reified T : Any> g(crossinline f: suspend () -> T): T = f()
@JvmInline value class V(val a: Int)
annotation class Ann(val a: Array<String> = ["a", "b"])
private val lock = Any()
val x1 = if (a) { b } else if (c) { d } else { e }
val x2 = a.b?.c!!.d(1, *arr, name = 3) { }
val x3 = { }
val x4 = { a: Int, b: Int -> a + b }
val x5 = a<b>(c)
val x6 = a < b
val x7 = (a) - 1
val x8 = -5.abs()
val x9 = a.b<Int, String>().c
val x10 get() = 5
object Single : Foo() { fun a() {} }
fun last() = run {
    val x = 5
    x
}
