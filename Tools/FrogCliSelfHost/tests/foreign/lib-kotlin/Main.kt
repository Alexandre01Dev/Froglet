// The jar of club.flet from Kotlin: properties, what may be null, lambdas, `when`, and errors.
import club.*
import dev.froglet.FrogletException

fun main() {
    val kim = Member("Kim", Level.Club, null, Spot(3, 4), listOf("Zoé", "Lou"), mapOf("a" to 1L))
    val promoted = Club.promote(kim)
    println("${promoted.name} ${promoted.level} ${promoted.rating} ${promoted.seat} ${promoted.friends} ${promoted.points}")
    val rating: Long? = kim.rating
    val row: Int? = kim.seat?.row
    val friends: List<String> = promoted.friends
    println("${rating ?: "none"} $row ${friends.map { it.uppercase() }}")

    val game = Game("chess")
    game.moves += 3
    println("${game.title} ${game.moves} ${game.play()} ${Game.limit()}")
    println(Club.each(listOf("a", "b")) { name, place -> name.length + place })
    println(Club.chosen(Club.games(4)) { it is Timed }.map { it.title })
    println(Club.changed(kim) { it.withRating((it.rating ?: 0) + 1) }.rating)
    println("${Club.played { null }} ${Club.played { Game("new", 4) }}")
    val rung = mutableListOf<Long>()
    Bell(rung::add).press()
    println(rung)

    for (level in listOf(null, Level.Beginner, Level.Master)) {
        // Every case is there: no else.
        println(when (Club.next(level)) {
            Level.Beginner -> "starts"
            Level.Club -> "plays"
            Level.Master -> "wins"
            null -> "has nothing above"
        })
    }
    for (ending in Club.endings()) {
        println(when {
            ending == Ending.Draw -> "nobody"
            ending.isWin -> ending.win
            ending.isScore -> "${ending.score1} to ${ending.score2}"
            else -> ending.variant()
        })
    }
    for ((name, points) in Club.ratings(listOf(kim, promoted))) {
        println("$name $points")
    }
    println(Club.reversed(byteArrayOf(1, 2, 3)).toList())
    try {
        Club.parse("")
    } catch (wrong: FrogletException) {
        println("${wrong.code()}: ${wrong.message}")
    }
    println(runCatching { Club.each(listOf("a")) { _, _ -> error("mine") } }.exceptionOrNull())
}
