// frog build --lib --for java ../library/scoring.flet -o build
// kotlinc -cp build/java/scoring.jar Main.kt -include-runtime -d build/main.jar
// java --enable-native-access=ALL-UNNAMED -cp build/java/scoring.jar:build/main.jar MainKt
//
// The library is the one of ../library. On Windows, `;` instead of `:`.
import dev.froglet.FrogletException
import scoring.Card
import scoring.Jump
import scoring.Medal
import scoring.Scoring

fun main() {
    val kim = Card("Kim")
    val lou = Card("Lou")
    println("${kim.add(Jump(120, 30, true))} points for ${kim.player} ${kim.medal()}")
    lou.add(Jump(80, 5, false))
    println("the best first: ${Scoring.podium(listOf(lou, kim))}")
    // A medal may be null, and Kotlin knows it.
    for (card in listOf(kim, lou)) {
        val prize = when (card.medal()) {
            Medal.Gold -> "a golden fly"
            Medal.Silver, Medal.Bronze -> "a fly"
            null -> "nothing yet"
        }
        println("${card.player} wins $prize")
    }
    try {
        lou.add(Jump(-5, 0, false))
    } catch (foul: FrogletException) {
        println("${foul.code()}: ${foul.message}")
    }
}
