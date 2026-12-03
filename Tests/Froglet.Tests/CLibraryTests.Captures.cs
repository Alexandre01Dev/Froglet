using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Compilation.Lowering;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A closure that captures a record holding a String, a list or an optional field, built by <c>frog build --lib</c>
/// and compared with the virtual machine. A record declared in another module and named through an alias
/// (<c>include shapes as m;</c>, <c>m.R</c>) was refused with FLETC1501: the cell kept the source spelling of its
/// type, which names nothing once the modules are linked, where a parameter keeps its runtime name.
/// </summary>
public sealed partial class CLibraryTests
{
    /// <summary>The included module: records with a String, a list and an optional field.</summary>
    private const string CapturedShapes = """
        export record Named { name: String, n: Int }
        export record Listed { items: List<Int>, n: Int }
        export record Tagged { tag: String?, n: Int }
        export record Mixed { name: String, items: List<Int>, tag: String? }
        export fun named(name: String): Named { return Named(name: name, n: name.length); }
        export fun listed(count: Int): Listed {
            List<Int> items = [];
            Int index = 0;
            while (index < count) {
                items.add(index * 3);
                index += 1;
            }
            return Listed(items: items, n: count);
        }
        export fun tagged(tag: String?): Tagged { return Tagged(tag: tag, n: 7); }
        export fun mixed(tag: String?): Mixed { return Mixed(name: "abc", items: [4, 5], tag: tag); }
        """;

    [Theory]
    // The reproduction: a record of another module, through an alias, holding a String, captured as a parameter.
    [InlineData("""
        include shapes as m;
        fun run(f: fun(): Int): Int { return f(); }
        fun len(r: m.Named): Int { return run(fun(): Int { return r.name.length; }); }
        export fun go(): Int { return len(m.named("froglet")); }
        """)]
    // A list field, captured as a parameter, read in the closure and by the function that made it.
    [InlineData("""
        include shapes as m;
        fun run(f: fun(): Int): Int { return f(); }
        fun sum(r: m.Listed): Int {
            Int inside = run(fun(): Int {
                Int total = 0;
                for (item in r.items) { total += item; }
                return total + r.items.length * 100;
            });
            return inside + r.items[1] * 10000;
        }
        export fun go(): Int { return sum(m.listed(4)) * 1000000 + sum(m.listed(2)); }
        """)]
    // An optional field, null and not null, captured as a typed local.
    [InlineData("""
        include shapes as m;
        fun run(f: fun(): Int): Int { return f(); }
        fun check(tag: String?): Int {
            m.Tagged t = m.tagged(tag);
            var f = fun(): Int {
                if (t.tag == null) { return t.n; }
                return t.n * 10 + (t.tag ?? "").length;
            };
            return run(f);
        }
        export fun go(): Int { return check("ab") * 1000 + check(null); }
        """)]
    // A record of every kind, captured from a loop variable, one closure per item, as markup lowers a `for`.
    [InlineData("""
        include shapes as m;
        fun each(rs: List<m.Mixed>): Int {
            List<fun(): Int> renderers = [];
            for (x in rs) {
                renderers.add(fun(): Int {
                    Int t = 0;
                    if (x.tag != null) { t = 100; }
                    return x.name.length + x.items.length * 10 + t;
                });
            }
            Int total = 0;
            for (render in renderers) { total = total * 1000 + render(); }
            return total;
        }
        export fun go(): Int { return each([m.mixed(null), m.mixed("q"), m.mixed(null)]); }
        """)]
    // The record through a nested closure: the inner one captures the outer one's capture.
    [InlineData("""
        include shapes as m;
        fun run(f: fun(): Int): Int { return f(); }
        fun nested(r: m.Mixed): Int {
            return run(fun(): Int { return run(fun(): Int => r.name.length + r.items[0]); });
        }
        export fun go(): Int { return nested(m.mixed("x")); }
        """)]
    // Included without an alias: the record's own name.
    [InlineData("""
        include shapes;
        fun run(f: fun(): Int): Int { return f(); }
        fun len(r: Named): Int { return run(fun(): Int { return r.name.length + r.n; }); }
        export fun go(): Int { return len(named("abc")); }
        """)]
    // Records of the library's own module: a String, a list and an optional field.
    [InlineData("""
        record S { name: String, n: Int }
        record L { items: List<Int> }
        record O { tag: String? }
        fun run(f: fun(): Int): Int { return f(); }
        fun s(r: S): Int { return run(fun(): Int { return r.name.length + r.n; }); }
        fun l(r: L): Int { return run(fun(): Int { return r.items.length; }); }
        fun o(r: O): Int {
            return run(fun(): Int {
                if (r.tag == null) { return 1; }
                return 2;
            });
        }
        export fun go(): Int { return s(S(name: "four", n: 10)) * 10000 + l(L(items: [1, 2, 3])) * 100 + o(O(tag: null)) * 10 + o(O(tag: "t")); }
        """)]
    public void AClosureCapturingARecordWithAStringAListOrAnOptionalFieldAgreesWithTheVirtualMachine(string entry)
    {
        string folder = Directory.CreateTempSubdirectory("froglet-c-captures").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "shapes.flet"), CapturedShapes);
            string path = Path.Combine(folder, "cap.flet");
            File.WriteAllText(path, entry);
            FletCLibraryResult library = FletCLibrary.CompileSource(entry, path, "cap", Host,
                out FletCompilationResult compilation, "cap.flet");
            Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
            Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));

            using FletVirtualMachine machine = new(compilation.Module!, Host);
            Assert.True(machine.Execute().IsSuccess);
            FletExecutionResult call = machine.InvokeFunction("go", []);
            Assert.True(call.IsSuccess, call.Error?.ToString());
            string expected = I64(call.Value);

            if (Need(CCompiler(), "C compiler: the library is not run") is not { } compiler)
                return;
            string main = CPrelude("cap") + """
                int main(void) {
                    int64_t result = 0;
                    if (cap_runtime_create(&rt) != CAP_OK)
                        return 1;
                    if (report(cap_go(rt, &result), 1))
                        print_i64(result);
                    cap_runtime_destroy(rt);
                    printf("live %llu\n", (unsigned long long)cap_debug_live_cells());
                    return 0;
                }
                """;
            Assert.Equal($"ok {expected}\nlive 0", BuildAndRun(compiler, library, main).ReplaceLineEndings("\n"));
        }
        finally
        {
            Delete(folder);
        }
    }

    [Theory]
    // A List and a Map that come back from a call through a function value keep their types (FLETC1510 and
    // FLETC1512 before: the result was an Any).
    [InlineData("""
        fun items(f: fun(): List<Int>): Int {
            List<Int> xs = f();
            Int t = 0;
            for (x in xs) { t += x; }
            return t + xs.length * 100;
        }
        fun table(f: fun(): Map<String, Int>): Int {
            Map<String, Int> m = f();
            return m["b"] + m.length * 10;
        }
        fun mk(): Map<String, Int> {
            Map<String, Int> m = {"a": 1, "b": 2};
            return m;
        }
        export fun go(): Int {
            return items(fun(): List<Int> => [1, 2, 3]) + table(mk) * 1000 + table(fun(): Map<String, Int> {
                Map<String, Int> m = {"b": 5};
                return m;
            }) * 100000;
        }
        """)]
    // A list of records of another module, from a closure that captures one of them; an Int result used as an Int.
    [InlineData("""
        include shapes as m;
        fun names(f: fun(): List<m.Named>): Int {
            Int total = 0;
            for (r in f()) { total = total * 10 + r.name.length; }
            return total;
        }
        fun twice(f: fun(): Int): Int { return f() * 2 + f() % 3; }
        export fun go(): Int {
            m.Named first = m.named("ab");
            var many = fun(): List<m.Named> {
                List<m.Named> all = [first, m.named("abcd"), first];
                return all;
            };
            return names(many) * 100 + twice(fun(): Int => first.n);
        }
        """)]
    // Through a list of function values and a function-typed record field.
    [InlineData("""
        record Source { read: fun(): List<String> }
        fun count(sources: List<fun(): List<String>>): Int {
            Int total = 0;
            for (source in sources) { total = total * 10 + source().length; }
            return total;
        }
        fun first(s: Source): Int { return s.read()[0].length; }
        export fun go(): Int {
            List<fun(): List<String>> sources = [fun(): List<String> => ["a"], fun(): List<String> => ["a", "b", "c"]];
            return count(sources) * 100 + first(Source(read: fun(): List<String> => ["xyz"]));
        }
        """)]
    // A Void result, and a function value that returns a function value, which is called in turn.
    [InlineData("""
        fun each(n: Int, f: fun(Int): Void): Void {
            Int i = 0;
            while (i < n) { f(i); i += 1; }
        }
        fun maker(base: Int): fun(): Int { return fun(): Int => base * 2; }
        fun twice(g: fun(Int): fun(): Int): Int { return g(4)() + g(5)(); }
        export fun go(): Int {
            Int total = 0;
            each(4, fun(i: Int): Void { total += i; });
            return total * 1000 + twice(maker);
        }
        """)]
    public void AListOrAMapReturnedThroughAFunctionValueKeepsItsTypeAndAgrees(string entry) =>
        AClosureCapturingARecordWithAStringAListOrAnOptionalFieldAgreesWithTheVirtualMachine(entry);

    /// <summary>
    /// The result of a call through a function value is typed by the target's signature in the lowering of the C and
    /// web builds (typedCells), and stays an Any for the IL tier, whose emitter is not changed.
    /// </summary>
    [Fact]
    public void AFunctionValueCallIsTypedByItsSignatureOnlyWhereCellsAreTyped()
    {
        BytecodeModule module = Compile("""
            fun items(f: fun(): List<Int>): Int { return f().length; }
            """).Module;
        FletFunction items = Assert.Single(module.Functions, function => function.Name == "items");
        FletLoweredModule lowered = FletLoweredModule.Create(module);
        int call = Enumerable.Range(items.EntryPoint, lowered.GetExtentEnd(items.EntryPoint) - items.EntryPoint)
            .Single(index => module.Instructions[index].OpCode == OpCode.CallValue);

        string ResultAfterCall(bool typedCells)
        {
            TypedBytecodeLowerer lowerer = new(lowered, Host, typedMaps: true, typedCells: typedCells);
            Assert.True(lowerer.TryLower(items, out TypedFunction? typed, out FletIlFallbackReason? reason), reason?.ToString());
            FlowState after = typed!.States[call + 1 - items.EntryPoint]!;
            return after.Stack[^1].DisplayName;
        }

        Assert.Equal("List<Int>", ResultAfterCall(typedCells: true));
        Assert.Equal(FletTypeFacts.Any, ResultAfterCall(typedCells: false));
    }

    /// <summary>
    /// Examples/Froglet/c_library_closures: closures that capture a record of another module (two Strings, a list and an
    /// optional field), built as a C library and called from its main.c under ASan and UBSan. The C caller prints what
    /// the virtual machine answers, and both print what the README says.
    /// </summary>
    [Fact]
    public void TheClosureExampleLibraryAnswersAsTheVirtualMachineAndItsReadmeSay()
    {
        string example = Path.Combine(RepositoryRoot(), "Examples", "Froglet", "c_library_closures");
        string path = Path.Combine(example, "tree.flet");
        FletCLibraryResult library = FletCLibrary.CompileSource(File.ReadAllText(path), path, "tree", Host,
            out FletCompilationResult compilation, "tree.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));

        using FletVirtualMachine machine = new(compilation.Module!, Host);
        Assert.True(machine.Execute().IsSuccess);
        FletValue Call(string name)
        {
            FletExecutionResult call = machine.InvokeFunction(name, []);
            Assert.True(call.IsSuccess, call.Error?.ToString());
            return call.Value;
        }
        string expected = (Call("render").AsString() + "widest name: " + Call("widest").AsString() + "\n" +
            "children: " + I64(Call("childCount"))).ReplaceLineEndings("\n");
        Assert.Contains("```text\n" + expected + "\n```",
            File.ReadAllText(Path.Combine(example, "README.md")).ReplaceLineEndings("\n"));

        if (Need(CCompiler(), "C compiler: the example library is not run") is not { } compiler)
            return;
        Assert.Equal(expected, BuildAndRun(compiler, library, File.ReadAllText(Path.Combine(example, "main.c")))
            .ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// A captured variable's cell, and each closure's capture of it, carry the runtime name of the variable's type,
    /// as its parameter does: the typed lowering reads the cell as that type.
    /// </summary>
    [Fact]
    public void ACapturedCellCarriesTheRuntimeNameOfItsTypeAsAParameterDoes()
    {
        string folder = Directory.CreateTempSubdirectory("froglet-c-captures").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "shapes.flet"), CapturedShapes);
            string path = Path.Combine(folder, "cap.flet");
            const string entry = """
                include shapes as m;
                fun run(f: fun(): Int): Int { return f(); }
                fun len(r: m.Named): Int { return run(fun(): Int { return r.name.length; }) + r.n; }
                """;
            File.WriteAllText(path, entry);
            FletCompilationResult compilation = FletCompilation.Create(entry, path).Compile(Host);
            Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
            BytecodeModule module = compilation.Module!;

            FletFunction len = Assert.Single(module.Functions, function => function.Name == "len");
            FletParameterInfo parameter = Assert.Single(len.Parameters);
            string runtimeName = parameter.RuntimeTypeName ?? parameter.TypeName!;
            Assert.NotEqual("m.Named", runtimeName);
            Assert.Equal(runtimeName, len.CellTypeNames![0]);

            FletFunction closure = Assert.Single(module.Functions, function => function.CaptureTypeNames is not null);
            Assert.Equal([runtimeName], closure.CaptureTypeNames!);
        }
        finally
        {
            Delete(folder);
        }
    }
}
