```froglet
fun greet(name: String?): String {
    if (name == null || name == "") {
        return "Hello, stranger!"
    }
    return "Hello, ${name}!"
}

fun phoneOf(book: Map<String, String>, name: String): String? {
    return book[name]
}
```
