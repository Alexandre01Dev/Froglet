const std = @import("std");

var count: u64 = 0;

fn bump(n: u64) void {
    for (0..n) |_| count += 1;
}

pub fn main() !void {
    var threads: [4]std.Thread = undefined;
    for (&threads) |*t| t.* = try std.Thread.spawn(.{}, bump, .{200000});
    for (threads) |t| t.join();
    std.debug.print("{d} of 800000\n", .{count});
}
