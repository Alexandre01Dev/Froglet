// frog build --lib --for zig scoring.flet && cd zig && zig build run
const std = @import("std");
const scoring = @import("scoring");

pub fn main(init: std.process.Init) !void {
    const kim = try scoring.Card.init("Kim");
    defer kim.deinit();
    const lou = try scoring.Card.init("Lou");
    defer lou.deinit();

    const points = try kim.add(.{ .distance = 120, .height = 30, .clean = true });
    const player = try kim.player(init.gpa);
    defer init.gpa.free(player);
    std.debug.print("{d} points for {s} {t}\n", .{ points, player, (try kim.medal()).? });

    _ = try lou.add(.{ .distance = 80, .height = 5, .clean = false });
    const podium = try scoring.podium(init.gpa, &.{ lou, kim });
    defer podium.deinit();
    std.debug.print("the best first:", .{});
    for (podium.value) |name| std.debug.print(" {s}", .{name});
    std.debug.print("\n", .{});

    if (lou.add(.{ .distance = -5, .height = 0, .clean = false })) |_| unreachable else |_| {
        const foul = scoring.lastError();
        std.debug.print("{s}: {s}\n", .{ foul.code, foul.message });
    }
}
