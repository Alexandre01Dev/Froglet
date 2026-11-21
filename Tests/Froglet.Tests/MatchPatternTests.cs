using Xunit;
using static Froglet.Tests.TypeSystemTestKit;

namespace Froglet.Tests;

/// <summary>Record field patterns and per-arm narrowing of a match subject (phase A7).</summary>
public sealed class MatchPatternTests
{
    [Fact]
    public void RecordPatterns_TestBindAndNestOnBothBackends()
    {
        const string source = """
            record Point { x: Int, y: Int }
            record Pair<A, B> { first: A, second: B }
            enum Shape { Dot(Point), Line(Point, Point) }
            fun describe(point: Point): String {
                return match (point) {
                    Point { x: 0, y: 0 } => "origin",
                    Point { x: 0, y } => "on y at " + str(y),
                    Point { x, y: _ } => "x " + str(x)
                };
            }
            fun length(shape: Shape): Int {
                return match (shape) {
                    Shape.Dot(_) => 0,
                    Shape.Line(Point { x: x1, y: y1 }, Point { x: x2, y: y2 }) => (x2 - x1) + (y2 - y1)
                };
            }
            fun kind(value: Any): String {
                return match (value) {
                    Point { x } => "point " + str(x + value.y),
                    _ => "other"
                };
            }
            var pair = Pair(first: 3, second: "three");
            print(describe(Point(x: 0, y: 0)));
            print(describe(Point(x: 0, y: 4)));
            print(describe(Point(x: 2, y: 9)));
            print(str(length(Shape.Line(Point(x: 1, y: 1), Point(x: 4, y: 5)))));
            print(kind(Point(x: 1, y: 2)));
            print(kind("text"));
            print(match (pair) { Pair { first, second } => second + str(first + 1) });
            """;

        AssertBothBackendsPrint(source, "origin\non y at 4\nx 2\n7\npoint 3\nother\nthree4\n");
    }

    [Fact]
    public void Narrowing_RemovesAbsenceAfterANullArmAndInNonNullArms()
    {
        const string source = """
            enum Load { Idle, Ready(Int) }
            fun label(name: String?): String {
                return match (name) {
                    null => "anonymous",
                    _ => name.toUpper()
                };
            }
            fun state(load: Load?): Int {
                return match (load) {
                    null => -1,
                    Load.Idle => 0,
                    Load.Ready(count) => count
                };
            }
            print(label(null));
            print(label("ada"));
            print(str(state(null)));
            print(str(state(Load.Ready(5))));
            print(str(state(Load.Idle)));
            """;

        AssertBothBackendsPrint(source, "anonymous\nADA\n-1\n5\n0\n");
        Assert.Contains("FLET1254", CompileErrors("""
            enum Load { Idle, Ready(Int) }
            fun state(load: Load?): Int {
                return match (load) { Load.Idle => 0, Load.Ready(count) => count };
            }
            """));
    }

    [Fact]
    public void RecordPatterns_ReportInvalidUses()
    {
        Assert.Contains("FLET1248", CompileErrors("""
            record Point { x: Int, y: Int }
            var p = Point(x: 1, y: 2);
            var r = match (p) { Point { z } => z, _ => 0 };
            """));
        Assert.Contains("FLET1248", CompileErrors("""
            record Point { x: Int, y: Int }
            record Size { w: Int }
            var p = Point(x: 1, y: 2);
            var r = match (p) { Size { w } => w, _ => 0 };
            """));
        Assert.Contains("FLET1248", CompileErrors("""
            record Point { x: Int, y: Int }
            var p = Point(x: 1, y: 2);
            var r = match (p) { Point { x, x: 1 } => x, _ => 0 };
            """));
        Assert.Contains("FLET1255", CompileErrors("""
            record Point { x: Int, y: Int }
            var p = Point(x: 1, y: 2);
            var r = match (p) { Point { x } => x, _ => 0 };
            """));
    }
}
