const std = @import("std");

pub fn main() void {
    var big: i64 = 9223372036854775807;
    _ = &big;
    std.debug.print("{d}\n", .{big + 1});
}
