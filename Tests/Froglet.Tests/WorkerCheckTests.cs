using Xunit;
using static Froglet.Tests.WorkerTestKit;

namespace Froglet.Tests;

/// <summary>
/// The static checks of std.workers (FROGLET_SPEC.md §10.6): what may cross to a worker (FLET1980), what a spawned
/// function may capture (FLET1982) and which statics it may reach (FLET1983), and every rule of `move` — where it is
/// written (FLET1984), what it names (FLET1985), what can move (FLET1986), only a value held once (FLET1987), dead after
/// the move (FLET1988), once (FLET1989) — with the accepted cases beside the refused ones.
/// </summary>
public sealed class WorkerCheckTests
{
    private const string Total = """
        fun total(values: List<Float>): Float {
            var sum = 0.0;
            for (v in values) { sum = sum + v; }
            return sum;
        }
        fun count(n: Int): Int { return n; }

        """;

    private static void AssertOnly(string code, string source)
    {
        IReadOnlyList<string> codes = Errors(source);
        Assert.True(codes.Count > 0 && codes.All(actual => actual == code),
            $"Expected only {code}, got: {string.Join(", ", Messages(source))}");
    }

    // ───────────────────────────── crossing (FLET1980) ─────────────────────────────

    [Theory(Timeout = TestTimeout)]
    [InlineData("List<Float> values = [1.0]; Worker.spawn(total, values);")]
    [InlineData("var m: Map<String, Int> = {a: 1}; Worker.spawn(fun(x: Map<String, Int>): Int { return 0; }, m);")]
    [InlineData("var f = fun(n: Int): Int { return n; }; Worker.spawn(fun(g: fun(Int): Int): Int { return 0; }, f);")]
    [InlineData("var channel = WorkerChannel<List<Int>>(); List<Int> items = [1]; await channel.send(items);")]
    [InlineData("var channel = WorkerChannel<Future<Int>>();")]
    public Task AMutableOrRuntimeBoundValueDoesNotCrossByCopy(string body) =>
        Bounded(() => AssertOnly("FLET1980", Total + "fun main() { " + body + " }\nmain().detach();"));

    [Fact(Timeout = TestTimeout)]
    public Task AnInstanceOfAClassDoesNotCrossByCopyAndTheMessageSuggestsMove() => Bounded(() =>
    {
        IReadOnlyList<string> diagnostics = Messages("""
            class Point { var x: Int = 0; }
            fun consume(p: Point): Int { return p.x; }
            fun main() { var p = Point(); Worker.spawn(consume, p); }
            main().detach();
            """);
        string message = Assert.Single(diagnostics);
        Assert.StartsWith("FLET1980", message, StringComparison.Ordinal);
        Assert.Contains("'move'", message, StringComparison.Ordinal);
    });

    [Fact(Timeout = TestTimeout)]
    public Task ImmutableValuesCrossAsTheyAre() => Bounded(() => Compiles("""
        record Pixel { x: Int, y: Int, shade: Float }
        enum Shape { Dot, Line(Int, Int) }
        fun consume(p: Pixel, s: Shape, name: String, list: PersistentList<Int>, r: Result<Int, Error>): Int { return 0; }
        fun main() {
            var w = Worker.spawn(consume, Pixel(x: 1, y: 2, shade: 0.5), Shape.Line(1, 2), "name",
                PersistentList<Int>([1, 2]), Ok(1));
            var channel = WorkerChannel<Pixel>(capacity: 8);
            await channel.send(Pixel(x: 0, y: 0, shade: 1.0));
            await w.join();
        }
        main().detach();
        """));

    [Fact(Timeout = TestTimeout)]
    public Task ARecordHoldingAListDoesNotCrossByCopy() =>
        Bounded(() => AssertOnly("FLET1980", """
            record Bag { items: List<Int> }
            fun consume(b: Bag): Int { return 0; }
            fun main() { Worker.spawn(consume, Bag(items: [1])); }
            main().detach();
            """));

    // ───────────────────────────── the entry (FLET1981, FLET1991) ─────────────────────────────

    [Theory(Timeout = TestTimeout)]
    [InlineData("var f = count; Worker.spawn(f, 1);")]
    [InlineData("Worker.spawn(1, 2);")]
    [InlineData("Worker(count, null, 0, 0, 1);")]
    public Task TheEntryIsANamedFunctionOrALambdaWrittenInTheCall(string body) =>
        Bounded(() => AssertOnly("FLET1981", Total + "fun main() { " + body + " }\nmain().detach();"));

    [Fact(Timeout = TestTimeout)]
    public Task AnEntryReturningAFunctionCannotHandItsResultBack() =>
        Bounded(() => AssertOnly("FLET1991", """
            fun makes(): fun(Int): Int { return fun(n: Int): Int { return n; }; }
            fun main() { Worker.spawn(makes); }
            main().detach();
            """));

    [Fact(Timeout = TestTimeout)]
    public Task TheArgumentsAreCheckedAgainstTheEntrysParameters() => Bounded(() =>
    {
        IReadOnlyList<string> codes = Errors(Total + """
            fun main() { Worker.spawn(count, "text"); Worker.spawn(count); }
            main().detach();
            """);
        Assert.Contains("FLET1216", codes);
        Assert.Contains("FLET1205", codes);
    });

    [Fact(Timeout = TestTimeout)]
    public Task AffinityMustBeAnAffinity() =>
        Bounded(() => AssertOnly("FLET1216", Total + """
            fun main() { Worker.spawn(count, 1, affinity: "fast"); }
            main().detach();
            """));

    // ───────────────────────────── captures and statics (FLET1982, FLET1983) ─────────────────────────────

    [Theory(Timeout = TestTimeout)]
    [InlineData("var n = 1; Worker.spawn(fun(): Int { return n; });")]
    [InlineData("const items = [1, 2]; Worker.spawn(fun(): Int { return items.length; });")]
    [InlineData("const helper = fun(n: Int): Int { return n; }; Worker.spawn(fun(): Int { return helper(1); });")]
    public Task ASpawnedLambdaCapturesOnlyConstsHoldingImmutableValues(string body) =>
        Bounded(() => AssertOnly("FLET1982", Total + "fun main() { " + body + " }\nmain().detach();"));

    [Theory(Timeout = TestTimeout)]
    [InlineData("var counter = 0;\nfun bump(n: Int): Int { counter = counter + n; return n; }")]
    [InlineData("var counter = 0;\nfun bump(n: Int): Int { return counter + n; }")]
    [InlineData("const items = [1, 2];\nfun bump(n: Int): Int { return items.length + n; }")]
    [InlineData("class Registry { static var size: Int = 0; }\nfun bump(n: Int): Int { return Registry.size + n; }")]
    [InlineData("var counter = 0;\nfun deep(n: Int): Int { counter = n; return n; }\nfun bump(n: Int): Int { return deep(n); }")]
    public Task AWorkersCodeReachesNoMutableStaticOfItsParent(string declarations) =>
        Bounded(() => AssertOnly("FLET1983", declarations + """

            fun main() { Worker.spawn(bump, 1); }
            main().detach();
            """));

    [Fact(Timeout = TestTimeout)]
    public Task AWorkerMayReadConstsHoldingImmutableValues() => Bounded(() => Compiles("""
        const SCALE = 4;
        record Config { size: Int }
        const CONFIG = Config(size: 16);
        class Limits { static const MAX: Int = 9; }
        fun scaled(n: Int): Int { return n * SCALE + CONFIG.size + Limits.MAX; }
        fun main() { Worker.spawn(scaled, 1); }
        main().detach();
        """));

    // ───────────────────────────── where move is written (FLET1984, FLET1985) ─────────────────────────────

    [Theory(Timeout = TestTimeout)]
    [InlineData("List<Int> a = [1]; var b = move a;")]
    [InlineData("List<Int> a = [1]; print(move a);")]
    [InlineData("List<Int> a = [1]; var channel = WorkerChannel<List<Int>>(); channel.trySend(move a);")]
    public Task MoveIsWrittenOnlyWhereAValueCrossesToAWorker(string body) =>
        Bounded(() => Assert.Contains("FLET1984", Errors("fun main() { " + body + " }\nmain().detach();")));

    [Fact(Timeout = TestTimeout)]
    public Task MoveIsNotAKeywordWhereANameIsMeant() => Bounded(() => Compiles("""
        class Player { var x: Int = 0; fun move(dx: Int) { this.x = this.x + dx; } }
        fun move(n: Int): Int { return n; }
        fun main() {
            var player = Player();
            player.move(2);
            var moves = [1, 2];
            for (move in moves) { print(move); }
            print(move(3));
        }
        main().detach();
        """));

    [Theory(Timeout = TestTimeout)]
    [InlineData("List<Float> buffer = [1.0];\nfun main() { Worker.spawn(total, move buffer); }")]
    [InlineData("fun main() { List<List<Float>> rows = [[1.0]]; Worker.spawn(total, move rows[0]); }")]
    public Task MoveNamesALocalOfTheFunction(string program) =>
        Bounded(() => Assert.Contains("FLET1985", Errors(Total + program + "\nmain().detach();")));

    [Fact(Timeout = TestTimeout)]
    public Task AMoveInTopLevelCodeIsRefusedBecauseItsVariableIsAStatic() =>
        Bounded(() => Assert.Contains("FLET1985", Errors(Total + "List<Float> buffer = [1.0];\nWorker.spawn(total, move buffer);")));

    // ───────────────────────────── what can move (FLET1986) ─────────────────────────────

    [Theory(Timeout = TestTimeout)]
    [InlineData("class Box { var items: List<Int> = []; }", "Box")]
    [InlineData("class Leaky { var n: Int = 0; init() { registry.add(this); } }", "Leaky")]
    [InlineData("class Escapes { var n: Int = 0; fun keep() { kept = this; } }", "Escapes")]
    [InlineData("class Captures { var n: Int = 0; fun later(): fun(): Int { return fun(): Int { return this.n; }; } }",
        "Captures")]
    [InlineData("struct Vec { var x: Float = 0.0; }", "Vec")]
    public Task AClassMovesOnlyWhenItIsSelfContained(string declaration, string type) => Bounded(() =>
    {
        string program = $$"""
            var registry = [];
            var kept: Any = null;
            {{declaration}}
            fun consume(value: {{type}}): Int { return 0; }
            fun main() { var value = {{type}}(); Worker.spawn(consume, move value); }
            main().detach();
            """;
        Assert.Contains("FLET1986", Errors(program));
    });

    [Fact(Timeout = TestTimeout)]
    public Task AListOfListsCannotMoveSinceItsRowsMayBeShared() =>
        Bounded(() => AssertOnly("FLET1986", """
            fun consume(rows: List<List<Int>>): Int { return 0; }
            fun main() { List<List<Int>> rows = [[1], [2]]; Worker.spawn(consume, move rows); }
            main().detach();
            """));

    [Fact(Timeout = TestTimeout)]
    public Task AnImmutableValueCrossesByCopySoMoveIsRefusedAsPointless() =>
        Bounded(() => AssertOnly("FLET1986", """
            record Point { x: Int }
            fun consume(p: Point): Int { return p.x; }
            fun main() { Point p = Point(x: 1); Worker.spawn(consume, move p); }
            main().detach();
            """));

    [Fact(Timeout = TestTimeout)]
    public Task CollectionsOfImmutableValuesAndSelfContainedObjectsMove() => Bounded(() => Compiles("""
        record Pixel { x: Int, y: Int }
        class Stats {
            var hits: Int = 0;
            var label: String = "";
            fun hit() { this.hits = this.hits + 1; }
        }
        fun consume(a: List<Float>, b: Map<String, Int>, c: Set<Int>, d: Deque<Pixel>, e: Stats): Int { return 0; }
        fun main() {
            List<Float> a = [1.0];
            Map<String, Int> b = {x: 1};
            var c = Set<Int>();
            var d = Deque<Pixel>();
            var e = Stats();
            e.hit();
            Worker.spawn(consume, move a, move b, move c, move d, move e);
        }
        main().detach();
        """));

    // ───────────────────────────── only a value held once (FLET1987) ─────────────────────────────

    [Theory(Timeout = TestTimeout)]
    [InlineData("List<Float> a = [1.0]; var b = a; Worker.spawn(total, move a);")]
    [InlineData("List<Float> a = [1.0]; List<List<Float>> all = []; all.add(a); Worker.spawn(total, move a);")]
    [InlineData("List<Float> a = [1.0]; keep(a); Worker.spawn(total, move a);")]
    [InlineData("List<Float> a = [1.0]; var f = fun(): Int { return a.length; }; Worker.spawn(total, move a);")]
    [InlineData("List<Float> a = makeList(); Worker.spawn(total, move a);")]
    [InlineData("List<Float> a = [1.0]; holder.values = a; Worker.spawn(total, move a);")]
    [InlineData("List<Float> a = [1.0]; if (true) { var b = a; }\nWorker.spawn(total, move a);")]
    [InlineData("List<Float> a = [1.0]; List<Float> b = [2.0]; a = b; Worker.spawn(total, move a);")]
    public Task AValueThatMayBeSharedCannotMove(string body) =>
        Bounded(() => AssertOnly("FLET1987", Total + """
            class Holder { var values: List<Float> = []; }
            var holder = Holder();
            fun keep(values: List<Float>) { }
            fun makeList(): List<Float> { return [1.0]; }

            """ + "fun main() { " + body + " }\nmain().detach();"));

    [Fact(Timeout = TestTimeout)]
    public Task AParameterCannotMoveSinceTheCallerMayStillHoldIt() =>
        Bounded(() => AssertOnly("FLET1987", Total + """
            fun forward(values: List<Float>) { Worker.spawn(total, move values); }
            """));

    [Fact(Timeout = TestTimeout)]
    public Task ReadingOrMutatingAValueInPlaceKeepsItMovable() => Bounded(() => Compiles(Total + """
        fun main() {
            List<Float> a = [1.0, 2.0];
            a.add(3.0);
            a[0] = 4.0;
            print(a, a.length, len(a), str(a), a[1:]);
            for (v in a) { print(v); }
            if (a.length > 1 && a[0] > 0.0) { print("big"); }
            var copy = a[:];
            Worker.spawn(total, move a);
            Worker.spawn(total, move copy);
        }
        main().detach();
        """));

    [Fact(Timeout = TestTimeout)]
    public Task AValueReceivedFromAWorkerCanMoveOn() => Bounded(() => Compiles("""
        fun relay(inbox: WorkerChannel<List<Int>>, outbox: WorkerChannel<List<Int>>) {
            List<Int> item = await inbox.receive();
            item.add(1);
            await outbox.send(move item);
            var blocking = inbox.receiveBlocking();
            outbox.sendBlocking(move blocking);
        }
        fun build(): List<Int> { return [1]; }
        fun main() {
            var w = Worker.spawn(build);
            List<Int> back = await w.join();
            var out = WorkerChannel<List<Int>>();
            await out.send(move back);
        }
        main().detach();
        """));

    // ───────────────────────────── dead after the move (FLET1988, FLET1989) ─────────────────────────────

    [Theory(Timeout = TestTimeout)]
    [InlineData("List<Float> a = [1.0]; Worker.spawn(total, move a); print(a.length);")]
    [InlineData("List<Float> a = [1.0]; Worker.spawn(total, move a); a.add(2.0);")]
    [InlineData("List<Float> a = [1.0]; if (flag) { Worker.spawn(total, move a); }\nprint(a);")]
    [InlineData("List<Float> a = [1.0]; Worker.spawn(total, move a); var f = fun(): Int { return a.length; };")]
    [InlineData("List<Float> a = [1.0]; try { Worker.spawn(total, move a); } catch (e) { print(a); }\n")]
    [InlineData("List<Float> a = [1.0]; while (flag) { print(a.length); Worker.spawn(total, move a); break; }\nprint(a);")]
    public Task AVariableIsDeadAfterItsValueMoved(string body) =>
        Bounded(() => AssertOnly("FLET1988", Total + "var flag = true;\nfun main() { " + body + " }\nmain().detach();"));

    [Theory(Timeout = TestTimeout)]
    [InlineData("List<Float> a = [1.0]; Worker.spawn(total, move a); Worker.spawn(total, move a);")]
    [InlineData("List<Float> a = [1.0]; for (i in 0..3) { Worker.spawn(total, move a); }")]
    public Task AValueMovesOnce(string body) =>
        Bounded(() => Assert.Contains("FLET1989", Errors(Total + "fun main() { " + body + " }\nmain().detach();")));

    [Fact(Timeout = TestTimeout)]
    public Task AssigningAgainRevivesAMovedVariable() => Bounded(() => Compiles(Total + """
        var flag = true;
        fun main() {
            List<Float> a = [1.0];
            Worker.spawn(total, move a);
            a = [2.0];
            Worker.spawn(total, move a);
            for (i in 0..4) {
                List<Float> fresh = [Float(i)];
                Worker.spawn(total, move fresh);
            }
            List<Float> b = [1.0];
            if (flag) { Worker.spawn(total, move b); } else { Worker.spawn(total, move b); }
            List<Float> c = [3.0];
            while (flag) {
                Worker.spawn(total, move c);
                c = [4.0];
                flag = false;
            }
            print(c);
        }
        main().detach();
        """));

    [Fact(Timeout = TestTimeout)]
    public Task TheMessagesSayWhyAndHowToFixIt() => Bounded(() =>
    {
        IReadOnlyList<string> shared = Messages(Total + """
            fun main() { List<Float> a = [1.0]; var b = a; Worker.spawn(total, move a); }
            main().detach();
            """);
        string message = Assert.Single(shared);
        Assert.Contains("'a' was stored, passed or returned on line", message, StringComparison.Ordinal);
        Assert.Contains("'var copy = a[:];', then 'move copy'", message, StringComparison.Ordinal);

        IReadOnlyList<string> dead = Messages(Total + """
            fun main() { List<Float> a = [1.0]; Worker.spawn(total, move a); print(a); }
            main().detach();
            """);
        Assert.Contains("was moved to another worker on line", Assert.Single(dead), StringComparison.Ordinal);
    });
}
