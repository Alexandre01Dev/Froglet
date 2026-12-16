```froglet
fun isPrime(n: Int): Boolean {
    var d = 2
    while (d * d <= n) {
        if (n % d == 0) {
            return false
        }
        d = d + 1
    }
    return true
}

List<String> primes = []
for (n in 2..50) {
    if (isPrime(n)) {
        primes.add(str(n))
    }
}
var line = ""
for (i in 0..primes.length) {
    line = if (i == 0) primes[i] else line + ", " + primes[i]
}
print(line)
```
