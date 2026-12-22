// A library in Swift for programs in any language: `@c` gives a function the name and the types of C (Swift 6.3).

/// How loud a greeting is.
@c public enum Tone: CInt { case calm, loud }

private nonisolated(unsafe) var last: UnsafeMutablePointer<CChar>?

/// Says hello. The text is there until the next call.
@c public func greet(_ name: UnsafePointer<CChar>, _ tone: Tone) -> UnsafePointer<CChar> {
    let hello = "Hello \(String(cString: name))"
    let text = (tone == .loud ? hello.uppercased() + "!" : hello).utf8CString
    last?.deallocate()
    last = .allocate(capacity: text.count)
    for (place, byte) in text.enumerated() { (last! + place).initialize(to: byte) }
    return UnsafePointer(last!)
}

/// The nth number of Fibonacci.
@c public func fib(_ n: Int64) -> Int64 {
    var (a, b): (Int64, Int64) = (0, 1)
    for _ in 0..<max(n, 0) { (a, b) = (b, a &+ b) }
    return a
}
