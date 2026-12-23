// What Kotlin refuses, because the jar says where null may be.
import club.*

fun main() {
    val kim = Member("Kim", Level.Club, null, null, listOf(), mapOf())
    Club.parse(null)
    val rating: Long = kim.rating
    val rated: Map<String, Long> = Club.ratings(listOf(kim))
    Club.ratings(listOf(kim, null))
    val next: Level = Club.next(null)
    Club.each(listOf("a")) { name, place -> null }
    Member(null, Level.Club, null, null, listOf(), mapOf())
    println(Club.busiest(null, null).title)
}
