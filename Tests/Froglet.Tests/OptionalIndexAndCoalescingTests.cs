using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class OptionalIndexAndCoalescingTests
{
    private static FletHost CreateHost(TextWriter? output = null) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output ?? TextWriter.Null), exposeGlobally: true)
        .Build();

    [Fact]
    public void OptionalIndex_HandlesNullAndPresentCollectionsOnVmAndIl()
    {
        const string source = """
            List<Int>? emptyList = null;
            List<Int>? numbers = [10, 20, 30];
            Map<String, String>? missingMap = null;
            Map<String, String>? greetings = {"world": "hello"};
            Deque<Int>? deque = Deque<Int>();
            if (deque != null) {
                deque.pushBack(7);
            }
            Deque<Int>? nullDeque = null;
            SortedMap<String, Int>? sorted = SortedMap<String, Int>();
            if (sorted != null) {
                sorted["a"] = 5;
            }
            SortedMap<String, Int>? nullSorted = null;

            print(emptyList?[0] ?? -1);
            print(numbers?[1] ?? -1);
            print(missingMap?["world"] ?? "none");
            print(greetings?["world"] ?? "none");
            print(nullDeque?[0] ?? -1);
            print(deque?[0] ?? -1);
            print(nullSorted?["a"] ?? -1);
            print(sorted?["a"] ?? -1);
            """;

        TypeSystemTestKit.AssertBothBackendsPrint(source, "-1\n20\nnone\nhello\n-1\n7\n-1\n5\n");
    }

    [Fact]
    public void OptionalIndex_SupportsChainingAndNullLiteralOnVmAndIl()
    {
        const string source = """
            class User { var name: String = "Ada"; }
            List<List<Int>?>? matrix = [null, [4, 9]];
            Map<String, User>? users = {"u1": User()};
            Map<String, User>? noUsers = null;

            print(matrix?[0]?[0] ?? -1);
            print(matrix?[1]?[1] ?? -1);
            print(users?["u1"]?.name ?? "none");
            print(noUsers?["u1"]?.name ?? "none");
            print(null?[0] == null);
            """;

        TypeSystemTestKit.AssertBothBackendsPrint(source, "-1\n9\nAda\nnone\ntrue\n");
    }

    [Fact]
    public void OptionalIndex_EvaluatesReceiverOnceAndSkipsIndexWhenNullOnVmAndIl()
    {
        const string source = """
            Int receiverCalls = 0;
            Int indexCalls = 0;

            fun pickList(returnNull: Bool): List<Int>? {
                receiverCalls += 1;
                if (returnNull) { return null; }
                return [11, 22, 33];
            }

            fun pickIndex(v: Int): Int {
                indexCalls += 1;
                return v;
            }

            print(pickList(true)?[pickIndex(1)] ?? -1);
            print(receiverCalls);
            print(indexCalls);
            print(pickList(false)?[pickIndex(2)] ?? -1);
            print(receiverCalls);
            print(indexCalls);
            """;

        TypeSystemTestKit.AssertBothBackendsPrint(source, "-1\n1\n0\n33\n2\n1\n");
    }

    [Fact]
    public void CoalescingAssignment_MemberTargetsEvaluateReceiverOnceAndFallbackLazilyOnVmAndIl()
    {
        const string source = """
            class Box {
                var value: String? = null;
                static var shared: Int? = null;
            }

            Int receiverCalls = 0;
            Int fallbackCalls = 0;
            Int staticFallbackCalls = 0;

            fun getBox(box: Box): Box {
                receiverCalls += 1;
                return box;
            }

            fun makeValue(tag: String): String {
                fallbackCalls += 1;
                return tag;
            }

            fun makeShared(): Int {
                staticFallbackCalls += 1;
                return 99;
            }

            Box box = Box();
            String first = (getBox(box).value ??= makeValue("init"));
            String second = (getBox(box).value ??= makeValue("later"));
            getBox(box).value ??= makeValue("ignored");
            print(first);
            print(second);
            print(box.value ?? "");
            print(receiverCalls);
            print(fallbackCalls);

            Box? maybeNull = null;
            Box? maybeBox = Box();
            print((maybeNull?.value ??= makeValue("skipped")) ?? "null");
            print((maybeBox?.value ??= makeValue("safe")) ?? "null");
            print((maybeBox?.value ??= makeValue("kept")) ?? "null");
            print(fallbackCalls);

            Int shared1 = (Box.shared ??= makeShared());
            Int shared2 = (Box.shared ??= makeShared());
            print(shared1);
            print(shared2);
            print(staticFallbackCalls);
            """;

        TypeSystemTestKit.AssertBothBackendsPrint(
            source,
            "init\ninit\ninit\n3\n1\nnull\nsafe\nsafe\n2\n99\n99\n1\n");
    }

    [Fact]
    public void CoalescingAssignment_IndexTargetsEvaluateReceiverAndIndexOnceAndFallbackLazilyOnVmAndIl()
    {
        const string source = """
            Int mapCalls = 0;
            Int keyCalls = 0;
            Int fallbackCalls = 0;

            fun getMap(m: Map<String, Int>?): Map<String, Int>? {
                mapCalls += 1;
                return m;
            }

            fun getKey(k: String): String {
                keyCalls += 1;
                return k;
            }

            fun makeCount(v: Int): Int {
                fallbackCalls += 1;
                return v;
            }

            Map<String, Int> counts = {};
            Int? a1 = (getMap(counts)?[getKey("a")] ??= makeCount(10));
            Int? a2 = (getMap(counts)?[getKey("a")] ??= makeCount(20));
            counts["b"] ??= makeCount(30);
            counts["b"] ??= makeCount(40);
            print(a1 ?? -1);
            print(a2 ?? -1);
            print(counts["b"]);
            print(mapCalls);
            print(keyCalls);
            print(fallbackCalls);

            Map<String, Int>? missing = null;
            print((getMap(missing)?[getKey("x")] ??= makeCount(50)) ?? -1);
            print(mapCalls);
            print(keyCalls);
            print(fallbackCalls);

            List<Int?> items = [null, 7];
            Int i0 = (items[0] ??= makeCount(8));
            Int i1 = (items[1] ??= makeCount(9));
            print(i0);
            print(i1);
            print(fallbackCalls);

            List<Int?>? maybeItems = items;
            List<Int?>? nullItems = null;
            print((nullItems?[0] ??= makeCount(100)) ?? -1);
            print((maybeItems?[0] ??= makeCount(101)) ?? -1);
            print(fallbackCalls);
            """;

        TypeSystemTestKit.AssertBothBackendsPrint(
            source,
            "10\n10\n30\n2\n2\n2\n-1\n3\n2\n2\n8\n7\n3\n-1\n8\n3\n");
    }

    [Fact]
    public void NativeCBackend_MatchesVmAndIlForOptionalIndexAndCoalescingAssignment()
    {
        const string source = """
            class Counter {
                var value: Int? = null;
                var receiverCalls: Int = 0;
                var keyCalls: Int = 0;
                var fallbackCalls: Int = 0;
            }

            fun pickMap(c: Counter, m: Map<Int, Int>?): Map<Int, Int>? {
                c.receiverCalls += 1;
                return m;
            }

            fun pickKey(c: Counter, k: Int): Int {
                c.keyCalls += 1;
                return k;
            }

            fun compute(c: Counter, v: Int): Int {
                c.fallbackCalls += 1;
                return v;
            }

            fun kernel(iterations: Int): Int {
                Map<Int, Int> table = {};
                Map<Int, Int>? maybe = table;
                Map<Int, Int>? absent = null;
                List<Int?> slots = [null, 5];
                Counter c = Counter();

                Int i = 0;
                Int sum = 0;
                while (i < iterations) {
                    Int k = i % 3;
                    sum += ((pickMap(c, maybe)?[pickKey(c, k)] ??= compute(c, k + 1)) ?? 0);
                    sum += (absent?[pickKey(c, 99)] ?? -1);
                    sum += (slots[0] ??= compute(c, 4));
                    sum += (slots[1] ??= compute(c, 99));
                    sum += (c.value ??= compute(c, 2));
                    i += 1;
                }
                return sum * 1000 + c.receiverCalls * 100 + c.keyCalls * 10 + c.fallbackCalls;
            }
            """;

        BytecodeModule module = CBackendTests.Compile(source);
        string vm = CBackendTests.RunOnVirtualMachine(module, 6);
        string il = CBackendTests.RunOnIl(module, 6);
        Assert.Equal(vm, il);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());

        if (CBackendTests.FindCCompiler() is not { } compiler)
            return;

        string? native = TryBuildAndRunNative(compiler, emitted, 6);
        if (native is not null)
            Assert.Equal(vm, native);
    }

    private static string? TryBuildAndRunNative(string compiler, FletCCompilationResult emitted, long argument)
    {
        string work = Directory.CreateTempSubdirectory("froglet-optidx-c-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "kernel.c"), emitted.Source!);
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                #include <stdlib.h>
                int64_t {{emitted.EntryPointName}}(int64_t, FrogletStatus *);
                int main(int argc, char **argv) {
                    (void)argc;
                    FrogletStatus status = FROGLET_OK;
                    int64_t result = {{emitted.EntryPointName}}(atoll(argv[1]), &status);
                    if (froglet_live_cells != 0) {
                        printf("leaked %llu", (unsigned long long)froglet_live_cells);
                        return 0;
                    }
                    froglet_pool_drain();
                    if (status.code != NULL) {
                        printf("error %s", status.code);
                        return 0;
                    }
                    printf("ok %lld", (long long)result);
                    return 0;
                }
                """);

            string binary = Path.Combine(work, OperatingSystem.IsWindows() ? "kernel.exe" : "kernel");
            List<string> args =
            [
                "-std=c11", "-Wall", "-Wextra", "-Werror", "-D_CRT_SECURE_NO_WARNINGS", "-O1", "-g",
                "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                Path.Combine(work, "kernel.c"), Path.Combine(work, "froglet-rt.c"),
                Path.Combine(work, "main.c"), "-o", binary,
            ];
            if (!OperatingSystem.IsWindows())
                args.Add("-lm");
            var probe = BoundedProcess.Run(compiler, [.. args], work);
            if (probe.ExitCode != 0 && probe.Error.Contains("file not found", StringComparison.Ordinal))
                return null;
            Assert.True(probe.ExitCode == 0, $"The emitted C did not compile:{Environment.NewLine}{probe.Error}");

            var run = BoundedProcess.Run(binary, [argument.ToString()], work);
            Assert.True(run.ExitCode == 0, $"The native binary failed:{Environment.NewLine}{run.Error}");
            return run.Output.Trim();
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Diagnostics_RejectInvalidAssignmentsAndNonOptionalCoalescingTargets()
    {
        Assert.Contains("FLET1244", TypeSystemTestKit.CompileErrors("""
            Map<String, Int>? m = {};
            m?["a"] = 1;
            """));
        Assert.Contains("FLET1244", TypeSystemTestKit.CompileErrors("""
            List<Int>? xs = [1];
            xs?[0] += 1;
            """));
        Assert.Contains("FLET1244", TypeSystemTestKit.CompileErrors("""
            fun f(): Void {
                List<Int>? xs = [1];
                ref var r = xs?[0];
            }
            """));
        Assert.Contains("FLET1245", TypeSystemTestKit.CompileErrors("""
            Map<String, Int>? m = null;
            m["a"] ??= 1;
            """));
        Assert.Contains("FLET1245", TypeSystemTestKit.CompileErrors("""
            class Box { var value: Int? = null; }
            Box? b = null;
            b.value ??= 1;
            """));
        Assert.Contains("FLET1236", TypeSystemTestKit.CompileErrors("""
            class Box { var fixedValue: Int = 1; }
            Box b = Box();
            b.fixedValue ??= 2;
            """));
        Assert.Contains("FLET1236", TypeSystemTestKit.CompileErrors("""
            List<Int> xs = [1];
            xs[0] ??= 2;
            """));
        Assert.Contains("FLET1236", TypeSystemTestKit.CompileErrors("""
            List<Int>? xs = [1];
            xs?[0] ??= 2;
            """));
        Assert.Contains("FLET1215", TypeSystemTestKit.CompileErrors("""
            Map<String, Int> m = {};
            m["a"] ??= null;
            """));
        Assert.Contains("FLET1259", TypeSystemTestKit.CompileErrors("""
            PersistentMap<String, Int> pm = PersistentMap<String, Int>();
            pm["a"] ??= 1;
            """));
    }

    [Fact]
    public void FlintSafeAccessRule_ForbidsOptionalIndexing()
    {
        string root = Path.Combine(Path.GetTempPath(), "froglet-flint-optidx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "rules.json"), """
                {"schemaVersion":1,"id":"test.flint","version":"0.1.0","features":[{
                  "name":"test.strict","validationRules":[],"forbiddenSyntax":["safe-access"]}]}
                """);
            File.WriteAllText(Path.Combine(root, "project.pad"),
                "project test {\ninclude std\nextensions = [\"rules.json\"]\nfeatures { test.strict = [declarative] }\n}");
            string main = Path.Combine(root, "main.flet");
            const string source = "var xs: List<Int>? = null;\nprint(xs?[0] ?? 0);\n";
            File.WriteAllText(main, source);
            FletCompilationResult result = FletCompilation.Create(source, main).Compile(CreateHost());
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLINT1005");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
