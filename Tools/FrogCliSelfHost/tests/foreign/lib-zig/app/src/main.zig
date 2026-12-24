//! Every kind of value of club.flet, from Zig: what goes and comes, what is refused, what is let go of.
const std = @import("std");
const club = @import("club");
const words = @import("words.zig");

var out: *std.Io.Writer = undefined;

pub fn print(comptime text: []const u8, shown: anytype) void {
    out.print(text ++ "\n", shown) catch @panic("nothing can be printed");
    out.flush() catch @panic("nothing can be printed");
}

fn refused(what: []const u8, answer: anytype) void {
    if (answer) |_| {
        print("{s}: it should have been refused", .{what});
    } else |failure| {
        if (failure == error.ClubError) {
            print("{s}: {s}: {s}", .{ what, club.lastError().code, club.lastError().message });
        } else print("{s}: {t}", .{ what, failure });
    }
}

fn values(gpa: std.mem.Allocator) !void {
    print("{d} {d} {d}", .{ try club.areaFloat(3), try club.areaFloatFloat(2, 5), try club.widths(-1, 2, 3, 4, 0.5, true) });
    const greeting = try club.greeting(gpa, "Zoé 🐸", 2, true, "ça va");
    defer gpa.free(greeting);
    print("{s}", .{greeting});
    print("{any}", .{try club.turned(.{ .from = .{ .row = 1, .seat = 2 }, .open = false, .size = 1.5 })});
    print("{any} {any} {any} {any}", .{ try club.next(null), try club.next(.master), try club.half(9), try club.half(null) });

    var points: club.Map([]const u8, i64) = .empty;
    defer points.deinit(gpa);
    try points.put(gpa, "b", 2);
    try points.put(gpa, "a", 1);
    const kim: club.Member = .{ .name = "Kim", .level = .club, .seat = .{ .row = 3, .seat = 4 }, .friends = &.{ "Zoé", "Lou" }, .points = points };
    const promoted = try club.promote(gpa, kim);
    defer promoted.deinit();
    print("{s} {t} {any} {any} {s}", .{ promoted.value.name, promoted.value.level, promoted.value.rating, promoted.value.seat, promoted.value.friends[2] });
    // In the order the library has them.
    for (promoted.value.points.keys(), promoted.value.points.values()) |name, count| print("  {s} {d}", .{ name, count });

    const ratings = try club.ratings(gpa, &.{ kim, promoted.value });
    defer ratings.deinit();
    print("{any} {any} {any}", .{ ratings.value.get("KIM").?, ratings.value.get("Kim").?, ratings.value.get("Lou") });
    const levels = try club.levels(gpa, &.{ kim, promoted.value });
    defer levels.deinit();
    print("{d} {} {}", .{ levels.value.count(), levels.value.contains(.club), levels.value.contains(.beginner) });
    var by_level: club.Map(club.Level, []const []const u8) = .empty;
    defer by_level.deinit(gpa);
    try by_level.put(gpa, .club, &.{ "a", "b" });
    try by_level.put(gpa, .master, &.{});
    print("{d}", .{try club.byLevel(by_level)});

    const endings = try club.endings(gpa);
    defer endings.deinit();
    for (endings.value) |ending| switch (ending) {
        .score => |score| print("score {d} {d}", .{ score[0], score[1] }),
        .win => |name| print("{s} won", .{name}),
        else => {
            const told = try club.told(gpa, ending);
            defer gpa.free(told);
            print("{t}: {s}", .{ ending, told });
        },
    };
    const x: club.Ending = .{ .win = "x" };
    const told = try club.told(gpa, .{ .match = &.{ .draw, .{ .after = .{ &x, null } } } });
    defer gpa.free(told);
    print("{s}", .{told});
    const deepest = try club.deepest(gpa, .{ .name = "a", .inside = &.{} });
    defer deepest.deinit();
    print("{s} {d} {s} {}", .{ deepest.value.name, deepest.value.inside.len, deepest.value.next.?.name, deepest.value.next.?.next == null });
    const reversed = try club.reversed(gpa, &.{ 1, 2, 0 });
    defer gpa.free(reversed);
    const nothing = try club.reversed(gpa, "");
    defer gpa.free(nothing);
    print("{any} {any} {d} {d}", .{ reversed, nothing, try club.lambda(1, 2), try club.parse("four") });
}

fn objects(gpa: std.mem.Allocator) !void {
    const games = try club.games(gpa, 2);
    defer games.deinit();
    const first, const second = .{ games.value[0], games.value[1] };
    const label = try second.label(gpa);
    defer gpa.free(label);
    print("{} {d} {s}", .{ first.asTimed() == null, second.asTimed().?.seconds(), label });
    const blitz = try club.Game.initBlitz(5);
    defer blitz.deinit();
    const labels = try club.labels(gpa, &.{ .{ .game = second }, .{ .game = blitz, .note = "fast" } });
    defer labels.deinit();
    for (labels.value) |text| print("{s}", .{text});

    print("{}", .{try club.busiest(null, null) == null});
    _ = try first.play(1);
    try first.setMoves(first.moves() + 3);
    const busiest = (try club.busiest(first, second)).?;
    defer busiest.deinit();
    print("{d} {d} {d}", .{ busiest.moves(), try club.Game.limit(), club.Game.made() });

    const clock = try club.Timed.init("clock", 2.5);
    const title = try clock.title(gpa);
    defer gpa.free(title);
    const named = try club.labelOf(gpa, clock.asNamed());
    defer gpa.free(named);
    print("{s} {d} {s} {}", .{ title, try clock.play(2), named, clock.asNamed().asTimed() != null });
    refused("a move back", clock.play(-1));
    const kept = clock.retain();
    clock.deinit();
    print("kept: {d}", .{kept.moves()});
    kept.deinit();
    kept.deinit();
    refused("a game let go", clock.play(1));
    refused("a game let go, its text", clock.title(gpa));
    refused("a game let go, changed", clock.setSeconds(1));
    refused("a game let go, in a list", club.labels(gpa, &.{.{ .game = clock.asGame() }}));
}

const Sum = struct {
    calls: i64 = 0,

    fn add(self: *Sum, name: []const u8, place: i64) !i64 {
        if (name.len == 0) return error.NoName;
        self.calls += 1;
        return place + 1;
    }

    fn press(self: *Sum, number: i64) !void {
        self.calls += number;
    }
};

fn isTimed(_: void, game: club.Game) !bool {
    return game.asTimed() != null;
}

fn better(_: void, arena: std.mem.Allocator, member: club.Member) !club.Member {
    var changed = member;
    changed.name = try std.fmt.allocPrint(arena, "{s}!", .{member.name});
    changed.rating = (member.rating orelse 0) + 1;
    return changed;
}

fn newGame(moves: i64) !?club.Game {
    return if (moves < 0) null else try club.Game.init("new", moves);
}

/// What the library asks for is one it was given: it lets go of it, and so does whoever made it.
fn same(game: club.Game) !?club.Game {
    return game.retain();
}

fn quiet(_: void) !void {}

fn says(_: void) !void {
    return club.fail("MINE", "no");
}

fn asks(_: void) !void {
    _ = try club.parse("");
}

fn notToday(_: void, _: []const u8, _: i64) !i64 {
    return error.NotToday;
}

fn functions(gpa: std.mem.Allocator) !void {
    var sum: Sum = .{};
    print("{d} {d}", .{ try club.each(&.{ "a", "Zoé 🐸" }, &sum, Sum.add), sum.calls });
    refused("a function that fails", club.each(&.{ "a", "" }, &sum, Sum.add));
    const games = try club.games(gpa, 4);
    defer games.deinit();
    const chosen = try club.chosen(gpa, games.value, {}, isTimed);
    defer chosen.deinit();
    print("{d}", .{chosen.value.len});
    const changed = try club.changed(gpa, .{ .name = "Lou", .level = .club, .friends = &.{}, .points = .empty }, {}, better);
    defer changed.deinit();
    print("{s} {any}", .{ changed.value.name, changed.value.rating });
    print("{d} {d} {d}", .{ try club.played(@as(i64, 4), newGame), try club.played(@as(i64, -1), newGame), try club.played(games.value[0], same) });
    print("still there: {d}", .{games.value[0].moves()});
    inline for (.{ quiet, says, asks }) |risky| {
        const went = try club.attempt(gpa, {}, risky);
        defer gpa.free(went);
        print("{s}", .{went});
    }

    // A listener that the library keeps, called on whatever thread presses.
    const bell = try club.Bell.init(&sum, Sum.press);
    sum.calls = 0;
    _ = try bell.press();
    const other = try std.Thread.spawn(.{}, struct {
        fn run(held: club.Bell) void {
            _ = held.press() catch @panic("it was refused");
        }
    }.run, .{bell});
    other.join();
    print("pressed twice: {d}", .{sum.calls});
    bell.deinit();
    const names = try gpa.alloc([]const u8, 100000);
    defer gpa.free(names);
    @memset(names, "x");
    sum.calls = 0;
    print("{d} {d}", .{ try club.each(names, &sum, Sum.add), sum.calls });
    print("{d}", .{try nested(50)});
}

/// Calls one inside the other.
fn nested(depth: i64) anyerror!i64 {
    return if (depth == 0) club.parse("four") else club.each(&.{"x"}, depth, struct {
        fn call(left: i64, _: []const u8, _: i64) !i64 {
            return nested(left - 1);
        }
    }.call);
}

fn refusals(gpa: std.mem.Allocator) !void {
    refused("no number", club.parse(""));
    refused("a UInt64 above the greatest Int", club.widths(0, 0, 0, std.math.maxInt(u64), 0, false));
    refused("half a letter", club.greeting(gpa, "\xf0\x9f", 1, false, null));
    var folder: club.Folder = .{ .name = "it is in itself", .inside = &.{} };
    folder.next = &folder;
    refused("a value without end", club.deepest(gpa, folder));
    refused("an error of the function's own", club.each(&.{"a"}, {}, notToday));
    refused("no memory left", club.greeting(std.testing.failing_allocator, "a", 1, false, null));
    refused("no memory left, for objects", club.games(std.testing.failing_allocator, 20));
    print("{}", .{club.lastError().is("EMPTY")});
    _ = club.parse("") catch print("its code: {}", .{club.lastError().is("EMPTY")});
    const many = try gpa.alloc(u8, 400000);
    defer gpa.free(many);
    for (0..100000) |place| @memcpy(many[4 * place ..][0..4], "🐸");
    const greeting = try club.greeting(gpa, many, 1, false, null);
    defer gpa.free(greeting);
    print("{} {}", .{ greeting.len == 400006, std.mem.endsWith(u8, greeting, many) });
    const zero = try club.greeting(gpa, "a\x00b", 1, false, null);
    defer gpa.free(zero);
    print("{} {any}", .{ std.mem.eql(u8, zero, "hello a\x00b"), try club.half(std.math.minInt(i64)) });
}

fn turns(number: usize, wrong: *std.atomic.Value(u32)) !void {
    const gpa = std.heap.c_allocator;
    var text: [8]u8 = undefined;
    const title = try std.fmt.bufPrint(&text, "g{d}", .{number});
    for (0..2000) |turn| {
        const count: i64 = @intCast(turn);
        const game = try club.Game.init(title, count);
        defer game.deinit();
        const shown = try game.title(gpa);
        defer gpa.free(shown);
        if (try game.play(1) != count + 1 or !std.mem.eql(u8, shown, title)) _ = wrong.fetchAdd(1, .monotonic);
        // A function that calls the library, while the others wait for it.
        const halves = try club.each(&.{ "a", "b" }, count, struct {
            fn call(n: i64, _: []const u8, place: i64) !i64 {
                return (try club.half(n)).? + place;
            }
        }.call);
        if (halves != @divTrunc(count, 2) * 2 + 1) _ = wrong.fetchAdd(1, .monotonic);
        if (game.play(-1)) |_| {
            _ = wrong.fetchAdd(1, .monotonic);
        } else |_| if (!club.lastError().is("NO_WAY_BACK")) {
            _ = wrong.fetchAdd(1, .monotonic);
        }
    }
}

fn threads() !void {
    var wrong: std.atomic.Value(u32) = .init(0);
    var all: [8]std.Thread = undefined;
    for (&all, 0..) |*thread, number| thread.* = try std.Thread.spawn(.{}, turns, .{ number, &wrong });
    for (all) |thread| thread.join();
    print("8 threads: {d} wrong answers", .{wrong.load(.monotonic)});
}

/// The first fields of the library's FrogletMemoryStats: it writes no more than `size` bytes.
const Stats = extern struct { size: u32 = @sizeOf(Stats), allocator: u32 = 0, bytes: u64 = 0, peak_bytes: u64 = 0, allocations: u64 = 0, live_blocks: u64 = 0 };
extern fn club_runtime_shared(runtime: *?*anyopaque) i32;
extern fn club_runtime_destroy(runtime: ?*anyopaque) void;
extern fn club_memory_collect(runtime: ?*anyopaque, budget: u64) u64;
extern fn club_memory_trim(runtime: ?*anyopaque, bytes: u64) u64;
extern fn club_memory_stats(runtime: ?*anyopaque, stats: *Stats) i32;

/// How much the library holds.
fn live() u64 {
    var runtime: ?*anyopaque = null;
    _ = club_runtime_shared(&runtime);
    defer club_runtime_destroy(runtime);
    var stats: Stats = .{};
    _ = club_memory_collect(runtime, 0);
    _ = club_memory_trim(runtime, 0);
    _ = club_memory_stats(runtime, &stats);
    return stats.live_blocks;
}

fn nothingLeft(gpa: std.mem.Allocator) !void {
    const before = live();
    for (0..100000) |_| (try club.Game.init("dropped", 0)).deinit();
    print("100000 games dropped, left: {d}", .{live() - before});
    var sum: Sum = .{};
    for (0..100000) |_| _ = try club.each(&.{"a"}, &sum, Sum.add);
    for (0..1000) |_| {
        const bell = try club.Bell.init(&sum, Sum.press);
        _ = try bell.press();
        bell.deinit();
        (try club.games(gpa, 20)).deinit();
        _ = try club.played(@as(i64, 1), newGame);
        if (club.games(std.testing.failing_allocator, 20)) |_| unreachable else |_| {}
        (try club.changed(gpa, .{ .name = "Lou", .level = .club, .friends = &.{}, .points = .empty }, {}, better)).deinit();
    }
    print("functions, lists of games and answers dropped, left: {d}", .{live() - before});
}

pub fn main(init: std.process.Init) !void {
    var buffer: [4096]u8 = undefined;
    var stdout: std.Io.File.Writer = .init(.stdout(), init.io, &buffer);
    out = &stdout.interface;
    var memory: std.heap.DebugAllocator(.{}) = .init;
    const gpa = memory.allocator();
    try values(gpa);
    try objects(gpa);
    try functions(gpa);
    try refusals(gpa);
    try threads();
    try words.awkward(gpa);
    try nothingLeft(gpa);
    print("this program's memory: {t}", .{memory.deinit()});
    try out.flush();
}
