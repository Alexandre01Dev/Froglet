fun size(name: String?): Int {
    return name?.length ?: 0
}

fun main() {
    println("${size("Lily")} ${size(null)}")
}
