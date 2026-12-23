//! words.flet and names.flet, two libraries more in the same program: names that Zig, or the code of the packages, has a use for.
const std = @import("std");
const words = @import("words");
const names = @import("names");
const print = @import("main.zig").print;

fn twice(_: void, n: i64) !i64 {
    return n * 2;
}

fn given(_: void, _: std.mem.Allocator) ![]const u8 {
    return "given";
}

fn closed(_: void, closer: words.Closer) !?words.Closer {
    const file = closer.asFile() orelse return closer;
    try file.close();
    return null;
}

fn sized(_: void, count: i64, text: []const u8) !i64 {
    return count * 10 + @as(i64, @intCast(text.len));
}

fn none(_: void) !?names.Object {
    return null;
}

fn fresh(_: void) !?names.Object {
    return try names.Object.init();
}

pub fn awkward(gpa: std.mem.Allocator) !void {
    const score = try words.score(gpa, .{ .points = 1, .user_id = "abc", .user_id_ = 9 });
    defer score.deinit();
    print("{d} {s} {d}", .{ score.value.points, score.value.user_id, score.value.user_id_ });
    const failure = try words.@"error"(gpa, .{ .code = 40, .message = "text" }, 2);
    defer failure.deinit();
    print("{d} {s} {any}", .{ failure.value.code, failure.value.message.?, try words.empty(.{}, &.{}) });
    print("{t} {t}", .{ try words.typeProtocol(.type, 1, 2, "len", true, 4, 2, 3), words.Type.self_ });

    var corners: words.Map(words.Cell, []const u8) = .empty;
    defer corners.deinit(gpa);
    try corners.put(gpa, .{ .row = 1, .column = -300 }, "a");
    var marks: words.Set(words.Cell) = .empty;
    defer marks.deinit(gpa);
    try marks.put(gpa, .{ .row = 5, .column = 0 }, {});
    var by: words.Map(bool, []const ?words.Cell) = .empty;
    defer by.deinit(gpa);
    try by.put(gpa, true, &.{ null, .{ .row = 7, .column = 0 } });
    const grid = try words.grid(gpa, .{ .corners = corners, .marks = marks, .by = by, .seen = &.{.{}} });
    defer grid.deinit();
    print("{s} {} {d} {any}", .{ grid.value.corners.get(.{ .row = 2, .column = -300 }).?, grid.value.marks.contains(.{ .row = 5, .column = 0 }), grid.value.seen.?.len, grid.value.by.get(true).? });
    const strings = try words.strings(gpa, .{ .string = "x", .int = 1, .bytes = "ab" });
    defer strings.deinit();
    print("{s} {s} {}", .{ strings.value.string, strings.value.bytes.?, strings.value.lines == null });
    const result = try words.result(gpa, .{ .err = .{ .code = 1 } });
    defer result.deinit();
    print("{d}", .{result.value.optional.?.err.code});

    const closers = try words.closers(gpa);
    defer closers.deinit();
    for (closers.value) |closer| {
        if (closer.asSocket()) |socket| {
            const url = try socket.url(gpa);
            defer gpa.free(url);
            print("a socket {s} {d} {f}", .{ url, socket.file(), socket });
        } else if (closer.asFile()) |file| {
            print("{f}", .{file});
        } else print("what the library keeps to itself {d}", .{try closer.code()});
    }
    print("{d} open", .{words.File.openFiles()});
    print("{d}, {d} open, {f}", .{ try words.closeAll(closers.value, {}, closed), words.File.openFiles(), closers.value[0].asFile().? });
    const file = try words.newFile("url");
    defer file.deinit();
    const first = try file.readInt(gpa, 1);
    defer gpa.free(first);
    const second = try file.readIntInt(gpa, 1, 2);
    defer gpa.free(second);
    const text = try words.call(gpa, {}, twice, {}, given);
    defer gpa.free(text);
    print("{s} {s} {s}", .{ first, second, text });

    const held = try names.Object.init();
    defer held.deinit();
    try held.setHandle(4);
    const box = try names.Box.init(held);
    defer box.deinit();
    print("{d} {d} {d} {f}", .{ try names.call(1, 2, 3), try names.Object.make(9), try held.object(), box });
    var one: names.Map([]const u8, i64) = .empty;
    defer one.deinit(gpa);
    try one.put(gpa, "a", 1);
    print("{d} {d}", .{ try names.bytes(&.{ 1, 2 }, one, .{ .type = "x", .self = 5, .class = 1 }, "abc"), try names.bytes(&.{}, .empty, null, "") });
    print("{d}", .{try names.each({}, sized, .{ .value = &.{ 1, 2, 3 }, .from = .{ .type = "ab", .self = 0, .class = 0 } }, .{ .out = 7, .own = true })});
    for ([_]names.Object{ try names.keep({}, none, held), try names.keep({}, fresh, held) }) |kept| {
        defer kept.deinit();
        print("{d}", .{try kept.object()});
    }
    const action = try names.go(gpa, .{ .go = .some });
    defer action.deinit();
    print("{t} {t}", .{ action.value.then.go, (try stopped(gpa)) });
    const options = try names.options(gpa, .{ .some = 3, .box = &.{} });
    defer options.deinit();
    print("{d} {d}", .{ options.value.len, options.value[1].box[0].some.? });
    const reader = try names.Reader.init();
    defer reader.deinit();
    const name = try names.name(gpa, "x", .default, 1);
    defer gpa.free(name);
    const self = try names.self_(gpa, reader, true, 0.5);
    defer gpa.free(self);
    print("{s} {s}", .{ name, self });
}

fn stopped(gpa: std.mem.Allocator) !std.meta.Tag(names.Action) {
    const action = try names.go(gpa, .stop);
    defer action.deinit();
    return action.value.then.*;
}
