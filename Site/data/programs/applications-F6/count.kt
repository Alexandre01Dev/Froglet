import kotlin.concurrent.thread

var count = 0

fun bump(n: Int) {
    repeat(n) { count++ }
}

fun main() {
    val threads = List(4) { thread { bump(200_000) } }
    threads.forEach { it.join() }
    println("$count of 800000")
}
