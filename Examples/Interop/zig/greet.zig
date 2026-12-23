//! A library in Zig for programs in any language. libgreet.h says to them what it has: Zig writes no header itself.
const std = @import("std");

var said: [200]u8 = undefined;

/// Says hello, loudly. The text is there until the next call.
export fn greet(name: [*:0]const u8) [*:0]const u8 {
    const text = std.fmt.bufPrintSentinel(&said, "Hello {s}", .{name}, 0) catch return "HELLO, WHOEVER HAS SO LONG A NAME";
    for (text) |*letter| letter.* = std.ascii.toUpper(letter.*);
    return text;
}

/// The nth number of Fibonacci.
export fn fib(n: i64) i64 {
    var a: i64 = 0;
    var b: i64 = 1;
    var left = n;
    while (left > 0) : (left -= 1) {
        const next = a +% b;
        a = b;
        b = next;
    }
    return a;
}
