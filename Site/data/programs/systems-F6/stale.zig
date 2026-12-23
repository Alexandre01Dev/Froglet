const std = @import("std");

pub fn main() !void {
    var scores: std.ArrayList(i64) = .empty;
    const gpa = std.heap.page_allocator;
    try scores.appendSlice(gpa, &.{ 3, 8, 1 });
    const best = &scores.items[0];
    scores.clearAndFree(gpa);
    best.* = 10;
}
