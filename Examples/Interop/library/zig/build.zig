const std = @import("std");

pub fn build(b: *std.Build) void {
    const target = b.standardTargetOptions(.{});
    const optimize = b.standardOptimizeOption(.{});
    const contest = b.addExecutable(.{ .name = "contest", .root_module = b.createModule(.{
        .root_source_file = b.path("src/main.zig"),
        .target = target,
        .optimize = optimize,
    }) });
    const scoring = b.dependency("scoring", .{ .target = target, .optimize = optimize });
    contest.root_module.addImport("scoring", scoring.module("scoring"));
    b.step("run", "Runs the contest").dependOn(&b.addRunArtifact(contest).step);
}
