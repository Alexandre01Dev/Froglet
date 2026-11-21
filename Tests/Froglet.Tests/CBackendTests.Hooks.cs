using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Maps of keys of any kind under `equals` and `hashCode` hooks, and instances displayed through `toString`:
/// whole programs, run natively under ASan and UBSan and compared with the virtual machine — what they print,
/// the result or the failure, and no live cell at exit.
/// </summary>
public sealed partial class CBackendTests
{
    [Theory]
    // The corpus program that first needed it: an equal key replaces the value and keeps the first key.
    [InlineData("""
        class PlayerKey {
            readonly id: Int = 0;
            init(id: Int) { this.id = id; }
            fun toString(): String { return "player-key"; }
            fun equals(other: PlayerKey): Bool { return this.id == other.id; }
            fun hashCode(): Int { return this.id; }
        }
        PlayerKey first = PlayerKey(7);
        PlayerKey equivalent = PlayerKey(7);
        PlayerKey different = PlayerKey(8);
        Map values = {};
        values[first] = "frog";
        values[equivalent] = "toad";
        List<PlayerKey> keys = [first];
        var same = first == equivalent;
        var other = first != different;
        var value = values[equivalent];
        var contains = keys.contains(equivalent);
        print(first, same, other, value, contains, values);
        Int result = values.length * 10;
        if (values.containsKey(different)) { result += 1; }
        """)]
    // Every key hashes alike and `equals` is no equivalence: which stored key answers depends on the order the
    // candidates are visited in, insertion order on both sides.
    [InlineData("""
        class Loose {
            var id: Int = 0;
            init(id: Int) { this.id = id; }
            fun toString(): String { return "Loose"; }
            fun equals(other: Loose): Bool { return this.id >= other.id; }
            fun hashCode(): Int { return 1; }
        }
        Map values = { seed: 0 };
        values[Loose(1)] = 10;
        values[Loose(5)] = 50;
        values[Loose(3)] = 30;
        Loose probe = Loose(4);
        Int found = values[probe];
        Int missing = values.get(Loose(9), -1);
        print(values.length, found, missing, values.containsKey(Loose(0)));
        Int result = found * 1000 + missing + values.length;
        """)]
    // Hashes that differ only above the low 32 bits fold together, as GetObjectHashCode folds them.
    [InlineData("""
        class Wide {
            var id: Int = 0;
            var tag: Int = 0;
            init(id: Int, tag: Int) { this.id = id; this.tag = tag; }
            fun toString(): String { return "Wide"; }
            fun equals(other: Wide): Bool { return this.tag == other.tag; }
            fun hashCode(): Int { return this.id; }
        }
        Map values = {};
        values[Wide(4294967296 + 5, 1)] = 1;
        values[Wide(5, 1)] = 2;
        values[Wide(-5, 2)] = 3;
        print(values.length);
        Int result = values.length * 100 + values[Wide(4294967301, 1)] * 10 + values.get(Wide(-5, 2), 0);
        """)]
    // A `hashCode` that fails stops the store with its own failure.
    [InlineData("""
        class Broken {
            var zero: Int = 0;
            init() { this.zero = 0; }
            fun toString(): String { return "Broken"; }
            fun equals(other: Broken): Bool { return true; }
            fun hashCode(): Int { return 10 / this.zero; }
        }
        Map values = {};
        print("before");
        values[Broken()] = 1;
        Int result = values.length;
        """)]
    // An `equals` that compares its receiver again runs itself recursively: FLET2601.
    [InlineData("""
        class Again {
            var id: Int = 0;
            init(id: Int) { this.id = id; }
            fun toString(): String { return "Again"; }
            fun equals(other: Again): Bool { return this == other; }
            fun hashCode(): Int { return 3; }
        }
        Map values = {};
        values[Again(1)] = 1;
        values[Again(2)] = 2;
        Int result = values.length;
        """)]
    // Instances displayed through `toString`: alone, in a list, a map, a record and an interpolation.
    [InlineData("""
        class Item {
            var name: String = "";
            init(name: String) { this.name = name; }
            fun toString(): String { return "Item:" + this.name; }
        }
        record Pair { left: Any, right: Any }
        Item a = Item("frog");
        Item b = Item("toad");
        print("pair", a, b);
        print([a, b]);
        Map byName = { first: a, second: [b] };
        print(byName);
        print(Pair(left: a, right: 2));
        String text = "value: ${b}";
        print(text, str(a));
        Int result = text.length;
        """)]
    // A `toString` that prints writes between print's separator and its own text; one that displays its own
    // receiver meets the cycle marker, as the interpreter's hook guard answers it.
    [InlineData("""
        class Noisy {
            var id: Int = 0;
            init(id: Int) { this.id = id; }
            fun toString(): String { print("showing", this.id); return "Noisy"; }
        }
        print("pair", Noisy(1), Noisy(2));
        Int result = 1;
        """)]
    [InlineData("""
        class Mirror {
            fun toString(): String { return "<" + str(this) + ">"; }
        }
        print("start");
        print(Mirror());
        Int result = 1;
        """)]
    public void HooksRunAsTheVirtualMachineRunsThem(string source) => AssertProgramMatchesVirtualMachine(source);

    /// <summary>
    /// Runs a whole program on the virtual machine and natively, and compares what each printed, then the
    /// global <c>result</c> or the failure code.
    /// </summary>
    private static void AssertProgramMatchesVirtualMachine(string source)
    {
        if (FindCCompiler() is not { } compiler)
            return;
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "program.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        BytecodeModule module = compilation.Module!;
        FletVirtualMachine machine = new(module, host);
        FletExecutionResult execution = machine.Execute();
        string outcome = !execution.IsSuccess
            ? $"error {execution.Error?.Code}"
            : machine.TryGetGlobal("result", out FletValue value) ? $"ok {value.AsInteger()}" : "missing";

        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        string native = BuildAndRunProgram(compiler, emitted, module.GlobalNames.ToList().IndexOf("result"));
        Assert.Equal(output.ToString().ReplaceLineEndings("\n") + outcome, native.ReplaceLineEndings("\n"));
    }

    [Theory]
    // The objects lot's case, once refused: a function's map of hooked keys, equal keys found through the hooks.
    [InlineData("""
        class Point {
            var x: Int = 0;
            fun equals(other: Point): Bool { return this.x == other.x; }
            fun hashCode(): Int { return this.x; }
        }
        fun kernel(iterations: Int): Int {
            Map<Point, Int> seen = Map<Point, Int>();
            Point p = Point();
            seen[p] = iterations;
            Point q = Point();
            seen[q] = iterations * 2;
            q.x = 5;
            seen[q] = 7;
            Int found = 0;
            if (seen.containsKey(Point())) { found = seen[Point()]; }
            return seen.length * 1000 + found * 10 + seen.get(q, -1);
        }
        """, 3)]
    public void AFunctionsMapOfHookedKeysGivesTheVirtualMachinesAnswer(string source, long argument) =>
        AssertNativeMatchesVirtualMachine(source, argument);

    [Theory]
    // After a removal the two tables reuse freed slots differently, which would change the order hooks run in.
    [InlineData("""
        class Key {
            var id: Int = 0;
            init(id: Int) { this.id = id; }
            fun equals(other: Key): Bool { return this.id == other.id; }
            fun hashCode(): Int { return this.id; }
        }
        Map values = {};
        values[Key(1)] = 1;
        values.remove(Key(1));
        Int result = values.length;
        """)]
    // A hook that calls: it could change a map in the middle of a probe.
    [InlineData("""
        class Key {
            var id: Int = 0;
            init(id: Int) { this.id = id; }
            fun equals(other: Key): Bool { print("comparing"); return this.id == other.id; }
            fun hashCode(): Int { return this.id; }
        }
        Map values = {};
        values[Key(1)] = 1;
        Int result = values.length;
        """)]
    // An instance without `toString` shows its identity number.
    [InlineData("""
        class Plain {
            var id: Int = 0;
            init(id: Int) { this.id = id; }
        }
        print(Plain(1));
        Int result = 1;
        """)]
    public void HooksTheNativeRuntimeCannotRunExactlyAreRefused(string source)
    {
        FletCompilationResult compilation = FletCompilation.Create(source, "program.flet").Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletCCompilationResult emitted = new FletCCompiler(compilation.Module!, Host).CompileProgram();
        Assert.False(emitted.IsSuccess);
        Assert.Equal("FLETC1511", emitted.FailureReason!.Code);
    }
}
