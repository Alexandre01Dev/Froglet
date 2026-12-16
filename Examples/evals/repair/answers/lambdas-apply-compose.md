```froglet
fun applyTwice(f: (Int) -> Int, x: Int): Int {
    return f(f(x))
}

fun compose(f: (Int) -> Int, g: (Int) -> Int): (Int) -> Int {
    return (x: Int) -> f(g(x))
}
```
