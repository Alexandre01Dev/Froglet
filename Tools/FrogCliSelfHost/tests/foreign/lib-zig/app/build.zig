const std = @import("std");

pub fn build(b: *std.Build) void {
    const target = b.standardTargetOptions(.{});
    const optimize = b.standardOptimizeOption(.{});
    const program = b.addExecutable(.{ .name = "app", .root_module = b.createModule(.{
        .root_source_file = b.path("src/main.zig"),
        .target = target,
        .optimize = optimize,
    }) });
    for ([_][]const u8{ "club", "words", "names" }) |name| {
        program.root_module.addImport(name, b.dependency(name, .{ .target = target, .optimize = optimize }).module(name));
    }
    b.step("run", "Runs the program").dependOn(&b.addRunArtifact(program).step);
}
