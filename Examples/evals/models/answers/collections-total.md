Here is the function:

```froglet
fun total(values: List<Int>): Int {
    return values.fold(0, (sum: Int, value: Int) -> sum + value)
}
```
