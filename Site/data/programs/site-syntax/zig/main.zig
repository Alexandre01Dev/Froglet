const std = @import("std");

/// The rewards of a file, read while compiling.
fn Rewards(comptime table: []const u8) type {
    @setEvalBranchQuota(20_000);
    return struct {
        pub fn drops(comptime name: []const u8, level: i64, roll: i64) bool {
            comptime var lines = std.mem.tokenizeScalar(u8, table, '\n');
            inline while (comptime lines.next()) |line| {
                comptime var words = std.mem.tokenizeScalar(u8, line, ' ');
                comptime expect(&words, "drop");
                const reward = comptime words.next().?;
                comptime expect(&words, "at");
                comptime expect(&words, "level");
                const least = comptime number(words.next().?);
                comptime expect(&words, "chance");
                const chance = comptime number(std.mem.trimEnd(u8, words.next().?, "%"));
                if (comptime std.mem.eql(u8, reward, name))
                    return level >= least and roll >= 0 and roll < 100 and roll < chance;
            }
            @compileError("no reward called " ++ name);
        }

        fn number(comptime text: []const u8) i64 {
            return std.fmt.parseInt(i64, text, 10) catch @compileError("not a number: " ++ text);
        }

        fn expect(comptime words: anytype, comptime word: []const u8) void {
            const found = words.next() orelse "";
            if (!std.mem.eql(u8, found, word)) @compileError("expected '" ++ word ++ "', found '" ++ found ++ "'");
        }
    };
}

const rewards = Rewards(@embedFile("rewards.loot"));

pub fn main() void {
    std.debug.print("{}\n{}\n{}\n", .{ rewards.drops("ruby", 5, 19), rewards.drops("ruby", 5, 20), rewards.drops("crown", 9, 0) });
}
