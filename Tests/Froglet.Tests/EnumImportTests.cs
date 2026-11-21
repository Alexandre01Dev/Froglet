using Xunit;
using static Froglet.Tests.TypeSystemTestKit;

namespace Froglet.Tests;

/// <summary>Enums exported by one source module and imported by another (phase A7).</summary>
public sealed class EnumImportTests
{
    [Fact]
    public void ExportedEnums_AreConstructedMatchedAndPassedAcrossModulesOnBothBackends()
    {
        using TemporaryProject project = new();
        string entry = project.Write("main.flet", """
            include lib.shapes as shapes;
            import lib.shapes.{ Direction, Load, Tree, turn };

            Direction heading = .North;
            shapes.Direction aliased = shapes.Direction.East;
            Load ready = Load.Ready(3);
            var tree = shapes.Tree.Node(Tree.Leaf(1), Tree.Leaf(2));
            fun describe(load: shapes.Load): String {
                return match (load) {
                    .Idle => "idle",
                    Load.Ready(count) => "ready " + str(count),
                    Load.Failed(message) => message
                };
            }
            print(str(turn(heading)));
            print(str(aliased == turn(heading)));
            print(describe(ready));
            print(describe(shapes.Load.Failed("boom")));
            print(str(shapes.total(tree)));
            print(str(match (heading) { Direction.North => 1, _ => 0 }));
            """);
        project.Write("lib/shapes.flet", """
            export enum Direction { North, East, South, West }
            export enum Load { Idle, Ready(Int), Failed(String) }
            export enum Tree<T> { Leaf(T), Node(Tree<T>, Tree<T>) }
            export fun turn(direction: Direction): Direction {
                return match (direction) {
                    .North => .East,
                    .East => .South,
                    .South => .West,
                    .West => .North
                };
            }
            export fun total(tree: Tree<Int>): Int {
                return match (tree) {
                    Tree.Leaf(value) => value,
                    Tree.Node(left, right) => total(left) + total(right)
                };
            }
            """);

        AssertBothBackendsPrint(File.ReadAllText(entry), "East\ntrue\nready 3\nboom\n3\n1\n", entry);
    }

    [Fact]
    public void EnumImports_RejectConflictsAndKeepEnumsDistinct()
    {
        using TemporaryProject project = new();
        string sameName = project.Write("main.flet", """
            include lib.a as a;
            include lib.b as b;
            var value = a.Mode.On;
            """);
        project.Write("lib/a.flet", "export enum Mode { On, Off }\n");
        project.Write("lib/b.flet", "export enum Mode { Up, Down }\n");
        Assert.Contains("FLET1310", CompileErrors(File.ReadAllText(sameName), sameName));

        string distinct = project.Write("distinct.flet", """
            import lib.a.{ Mode };
            import lib.c.{ Level };
            Mode mode = Level.High;
            """);
        project.Write("lib/c.flet", "export enum Level { High, Low }\n");
        Assert.Contains("FLET1215", CompileErrors(File.ReadAllText(distinct), distinct));

        string missing = project.Write("missing.flet", "import lib.d.{ Hidden };\n");
        project.Write("lib/d.flet", "enum Hidden { One }\nexport fun one(): Int { return 1; }\n");
        Assert.Contains("FLET1306", CompileErrors(File.ReadAllText(missing), missing));
    }
}
