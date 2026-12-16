```froglet
fun isPalindrome(text: String): Boolean {
    String lower = text.toLowerCase()
    var letters = ""
    for (i in 0..lower.length) {
        String character = lower[i]
        if (character != " ") {
            letters = letters + character
        }
    }
    var left = 0
    var right = letters.length - 1
    while (left < right) {
        if (letters[left] != letters[right]) {
            return false
        }
        left = left + 1
        right = right - 1
    }
    return true
}
```
