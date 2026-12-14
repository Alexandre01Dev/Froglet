using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Js.Web;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Js.Tests;

/// <summary>
/// frog build --target web: the JavaScript a module compiles to does what the virtual machine does with the same
/// module (the differential: same calls, same results, same prints, same failures), the page runtime behaves as
/// LilyFrame's native host, and both stay within their budgets. Node.js runs the JavaScript.
/// </summary>
public sealed class WebBuildTests
{
    private static readonly string WEB = Path.Combine(AppContext.BaseDirectory, "Web");

    // ───────────────────────────── page logic: the counter ─────────────────────────────

    /// <summary>The event script the differential replays: what a visitor of the counter page does.</summary>
    private static readonly (string Function, object[] Arguments)[] COUNTER_SCRIPT =
    [
        ("start", []),
        .. Enumerable.Repeat<(string, object[])>(("handle", ["click", "increment", "increment"]), 6),
        ("handle", ["keydown", "nothing", ""]),
        ("timer", [1L]), ("timer", [1L]), ("timer", [2L]),
        ("message", ["reset", "from the host"]),
        ("handle", ["click", "increment", "increment"]),
        ("handle", ["click", "reset", "reset"]),
        ("message", ["other", "tab\there\nline \\ backslash"]),
        ("timer", [1L])
    ];

    [Fact]
    public async Task CounterLogic_ReturnsTheVirtualMachinesEffects()
    {
        string source = File.ReadAllText(Path.Combine(WEB, "counter", "logic.flet"));
        List<string> vm = RunVmCalls(source, COUNTER_SCRIPT);
        List<string> js = await RunJsCalls(Compile(source), COUNTER_SCRIPT);
        Assert.Equal(vm, js);
        Assert.Equal("text\tcount\tCount: 0\nattr\treset\tdisabled\t\ntext\tstatus\tFroglet logic running\n" +
            "timer\t1\t1000\t1\nlog\tfroglet: the counter page started\nsend\tready\tcounter\n", js[0]);
        Assert.Contains("send\tmilestone\t5\n", js[5]);
    }

    [Fact]
    public void CounterLogic_LinksOnlyTheRuntimeItUses()
    {
        string js = Compile(File.ReadAllText(Path.Combine(WEB, "counter", "logic.flet")));
        // Strings, Ints and checks; no list, map, record or display helper.
        Assert.Contains("const $a=", js);
        Assert.DoesNotContain("const $la=", js);
        Assert.DoesNotContain("const $M=", js);
        Assert.DoesNotContain("class $R", js);
        Assert.DoesNotContain("const $S=", js);
        Assert.Contains("export{$x0 as start,$x1 as handle,$x2 as timer,$x3 as message};", js);
    }

    [Fact]
    public async Task ExportedFunctions_CheckWhatThePagePasses()
    {
        string js = Compile(File.ReadAllText(Path.Combine(WEB, "counter", "logic.flet")));
        List<string> results = await RunJsCalls(js, [("handle", [1L, "a", "b"]), ("timer", ["1"])]);
        Assert.Equal(["error FLET2005", "error FLET2005"], results);
    }

    // ───────────────────────────── the language: the same prints as the VM ─────────────────────────────

    [Fact]
    public async Task RecordsEnumsCollectionsStringsAndLoops_PrintWhatTheVirtualMachinePrints() => await AssertSamePrints(
        """
        record Row { id: Int, label: String }
        enum Shape { Circle(Int), Rect(Int, Int), Empty }

        var rows: List<Row> = [];
        var names = {"a": 1, "b": 2};

        fun area(shape: Shape): Int {
            return match (shape) {
                Shape.Circle(r) => 3 * r * r,
                Shape.Rect(w, h) => w * h,
                Shape.Empty => 0
            };
        }

        fun build(n: Int): String {
            var out = "";
            var i = 0;
            while (i < n) {
                rows.add(Row(id: i, label: "row ${i}"));
                i += 1;
            }
            for (r in rows) {
                if (r.id % 2 == 0 && r.label.length > 0) { out = out + r.label; }
            }
            for (k in names) { out = out + k + str(names[k]); }
            Row first = rows[0];
            Row second = first with { label: "x" };
            rows[0] = second;
            var t = if (rows.length > 3) "big" else "small";
            for (j in 0..3) {
                if (j == 2) { break; }
                out = out + str(j);
            }
            return out + t + second.label;
        }

        fun grade(score: Int): String {
            if (score >= 90) { return "A"; }
            else if (score >= 80) { return "B"; }
            else if (score >= 70) { return "C"; }
            return "F";
        }

        export fun main() {
            print(build(4));
            print(area(Shape.Circle(2)), area(Shape.Rect(3, 4)), area(Shape.Empty));
            print(Shape.Rect(1, 2), Shape.Empty, Row(id: 1, label: "x"));
            print(rows, names);
            print(Row(id: 1, label: "a") == Row(id: 1, label: "a"), Shape.Circle(1) == Shape.Circle(2), rows == rows);
            print(grade(95), grade(85), grade(75), grade(5));
            var total = 0;
            for (i in 0..10) {
                if (i % 3 == 0) { continue; }
                if (i > 7) { break; }
                total += i;
            }
            var k = 0;
            while (true) {
                k += 1;
                if (k >= 5) { break; }
            }
            print(total, k, "interp ${k} ${rows.length}");
            var list = [3, 1, 2];
            list.add(4);
            print(list.length, list.contains(2), list.indexOf(4), list.removeAt(0), list);
            var m = {"x": 1};
            m["y"] = 2;
            print(m.containsKey("y"), m.remove("x"), m.length, m, len(m), len("héllo"));
            var s = "  Hello, World  ";
            print(s.trim(), s.toUpper(), s.toLower(), s.trim().length, s.contains("World"), s.indexOf("o"));
            print(s.replace("l", "L"), s.trim().substring(7), s.trim().substring(0, 5), s.startsWith("  H"), s.endsWith("x"));
            print(min(3, 4), max(3, 4), clamp(10, 0, 5), typeOf(k), typeOf("s"), typeOf(null), typeOf(true));
        }
        """);

    [Fact]
    public async Task Integers_AreExactToSixtyFourBitsAndOverflowAsTheVirtualMachine() => await AssertSamePrints(
        """
        export fun main() {
            var big = 9007199254740991;
            print(big + 1, big * 4, (big + 10) - 20, -big - 5, big / 3, (big + 2) % 1000);
            print(4611686018427387904 + 4611686018427387903, -4611686018427387904 - 4611686018427387904);
            print(-7 / 2, -7 % 2, 7 / -2, 7 % -2, -6 % 3, 0 - 0);
            print(3037000499 * 3037000499, (big + 1) == 9007199254740992, (big + 2) != (big + 1));
            var x = 9223372036854775807;
            print(x - 1);
            print(x + 1);
        }
        """, expectedError: "FLET2003");

    /// <summary>
    /// Beyond 2^53 the virtual machine compares Ints as doubles (9007199254740993 > 9007199254740992 is false there);
    /// the C backend compares them as int64, and the web build as the C backend: exactly (FROGLET_SPEC.md §15.3).
    /// </summary>
    [Fact]
    public async Task IntegersBeyondTwoToThe53_CompareExactlyAsNativeCodeDoes()
    {
        NodeRun js = await RunJsMain(Compile(
            """
            export fun main() {
                var big = 9007199254740991;
                print((big + 2) > (big + 1), (big + 2) == (big + 1), min(big + 2, big + 1), max(big + 2, big + 1));
            }
            """));
        Assert.Equal("true false 9007199254740992 9007199254740993\n", js.Output);
    }

    /// <summary>
    /// Classes: fields and their defaults (a Float among them), a constructor, `this.x = …` and `+=`, a method
    /// overridden below the receiver's static type (dispatched through the receiver's class), a method that is not
    /// (called directly), `is`, identity equality and an instance kept in a list and a map.
    /// </summary>
    [Fact]
    public async Task Classes_DispatchStoreAndCompareAsTheVirtualMachine() => await AssertSamePrints(
        """
        class Shape {
            var name: String = "shape";
            var scale: Float = 1.5;
            var tags: List<String> = [];
            fun area(): Float { return 0.0; }
            fun describe(): String { return this.name + " " + str(this.area() * this.scale); }
            fun grow(by: Float) { this.scale += by; }
        }
        class Square extends Shape {
            var side: Float = 2.0;
            init(side: Float) {
                this.name = "square";
                this.side = side;
            }
            override fun area(): Float { return this.side * this.side; }
        }
        class Counter {
            var n: Int = 0;
            var seen: Map<String, Int> = {};
            var last: Counter? = null;
            fun hit(key: String): Int {
                this.n = this.n + 1;
                this.seen.set(key, this.n);
                return this.n;
            }
        }
        export fun main() {
            var shapes: List<Shape> = [Shape(), Square(3.0)];
            for (s in shapes) {
                s.grow(0.5);
                s.tags.add("x");
                print(s.describe(), s.tags.length, s is Square);
            }
            const c = Counter();
            c.hit("a");
            const d = Counter();
            d.last = c;
            var byName: Map<String, Counter> = {};
            byName.set("c", c);
            print(c.hit("b"), c == c, c == d, d.last == c, c.seen.get("b") ?? -1, byName.length);
        }
        """);

    /// <summary>A call through a null receiver fails as the virtual machine's does.</summary>
    [Fact]
    public async Task Classes_MethodOfNullFailsAsTheVirtualMachine()
    {
        NodeRun js = await RunJsMain(Compile(
            """
            class A { fun f(): Int { return 1; } }
            class B extends A { override fun f(): Int { return 2; } }
            export fun main() {
                var list: List<A?> = [B(), null];
                for (x in list) { print(x?.f() ?? 0); }
            }
            """));
        Assert.Equal("2\n0\n", js.Output);
    }

    [Fact]
    public async Task ListSlices_AreWhatTheVirtualMachineGives() => await AssertSamePrints(
        """
        export fun main() {
            var l = [0, 1, 2, 3, 4, 5];
            print(l[1:3], l[:2], l[4:], l[-2:], l[:-4], l[::2], l[::-1], l[4:1:-1], l[10:], l[:], l[3:1]);
            var names: List<String> = ["a", "b", "c"];
            var copy: List<String> = names[:];
            copy.add("d");
            print(names.length, copy.length);
            var zero = 0;
            print(l[::zero]);
        }
        """, expectedError: "FLET2506");

    [Fact]
    public async Task DivisionByZero_FailsAsTheVirtualMachine() => await AssertSamePrints(
        """
        export fun main() {
            var zero = 0;
            print("before");
            print(1 / zero);
        }
        """, expectedError: "FLET2002");

    [Fact]
    public async Task ModificationDuringIteration_FailsAsTheVirtualMachine() => await AssertSamePrints(
        """
        export fun main() {
            var list = [1, 2, 3];
            for (item in list) {
                print(item);
                list.add(item);
            }
        }
        """, expectedError: "FLET2504");

    [Fact]
    public async Task Closures_CaptureCellsAsTheVirtualMachine() => await AssertSamePrints(
        """
        var total = 0;
        fun counter(): fun(): Int {
            var n = 0;
            return fun(): Int { n += 1; total += 10; return n; };
        }
        export fun main() {
            const a = counter();
            const b = counter();
            print(a(), a(), b(), total);
            const fs: List<fun(): Int> = [];
            for (i in [1, 2, 3]) { fs.add(fun(): Int => i * 2); }
            for (f in fs) { print(f()); }
            const add = fun(x: Int, y: Int): Int => x + y;
            print(add(2, 3));
        }
        """);

    [Fact]
    public async Task FunctionValues_CalledWithTheWrongCountFailAsTheVirtualMachine() => await AssertSamePrints(
        """
        export fun main() {
            var f: Any = fun(x: Int): Int => x;
            print(f(1, 2));
        }
        """, expectedError: "FLET2029");

    // ───────────────────────────── List.sort and now() ─────────────────────────────

    [Fact]
    public async Task ListSort_OrdersAsTheVirtualMachineCallForCall() => await AssertSamePrints(
        """
        record Entry { key: Int, tag: String }
        fun byLength(a: String, b: String): Int { return a.length - b.length; }
        export fun main() {
            List<Int> ints = [5, -3, 9, 0, 9, -3, 2, -9223372036854775807, 9223372036854775807];
            ints.sort();
            List<Float> floats = [2.5, -1.0, 0.0, -0.0, 3.25, -7.5, 1000000.5, -0.001];
            floats.sort();
            List<String> words = ["pear", "Apple", "apple", "", "Zebra", "é", "zz", "app", "日本", "€"];
            words.sort();
            List<Int> none = [];
            none.sort();
            List<String> one = ["solo"];
            one.sort();
            print(ints);
            print(floats);
            print(words);
            print(none, one, none.length, one.length);
            var entries = [Entry(key: 2, tag: "a"), Entry(key: 1, tag: "b"), Entry(key: 2, tag: "c"),
                Entry(key: 1, tag: "d"), Entry(key: 0, tag: "e"), Entry(key: 2, tag: "f")];
            entries.sort(fun(x: Entry, y: Entry): Int { return x.key - y.key; });
            var tags = "";
            for (entry in entries) { tags = tags + entry.tag; }
            print(tags);
            List<Int> descending = [3, 1, 2, 3, 1];
            descending.sort(fun(a, b) => b - a);
            print(descending);
            var calls = 0;
            var seen = "";
            List<String> names = ["delta", "alpha", "charlie", "bravo", "echo", "fox"];
            names.sort(fun(a: String, b: String): Int {
                calls += 1;
                seen = seen + a.substring(0, 1) + b.substring(0, 1) + " ";
                return a.length - b.length;
            });
            print(names, calls, seen);
            List<String> sizes = ["ccc", "a", "bb", "d", "ee"];
            sizes.sort(byLength);
            print(sizes);
            List<Int> keys = [];
            for (i in 0..2000) { keys.add((i * 7919) % 1000); }
            keys.sort(fun(a: Int, b: Int): Int { return a / 10 - b / 10; });
            var stable = true;
            for (i in 1..2000) {
                if (keys[i - 1] / 10 > keys[i] / 10) { stable = false; }
            }
            print(stable, keys[0], keys[1], keys[2], keys[1999]);
        }
        """);

    [Fact]
    public async Task ListSort_AFailingComparatorFailsAsTheVirtualMachine() => await AssertSamePrints(
        """
        export fun main() {
            List<Int> values = [3, 1, 2];
            print("before");
            values.sort(fun(a: Int, b: Int): Int {
                if (a == 2 || b == 2) { panic("no twos"); }
                return a - b;
            });
            print(values);
        }
        """, expectedError: "FLET2010");

    [Theory]
    [InlineData("List<Int> values = [3, 1, 2];\nvalues.sort(fun(a: Int, b: Int): Int { values.add(0); return a - b; });", "FLET2504")]
    [InlineData("List<Int> values = [3, 1, 2];\nAny later = fun(a, b) => \"later\";\nvalues.sort(later);", "FLET3002")]
    [InlineData("List<Int> values = [3, 1, 2];\nAny five = 5;\nvalues.sort(five);", "FLET2028")]
    [InlineData("List<Any> mixed = [1, \"one\"];\nmixed.sort();", "FLET2508")]
    [InlineData("List<Int> values = [2, 1];\nfor (value in values) { values.sort(); }", "FLET2504")]
    public async Task ListSort_RefusesAsTheVirtualMachine(string body, string code) =>
        await AssertSamePrints("export fun main() {\n" + body + "\n}", expectedError: code);

    [Fact]
    public async Task Now_CountsSecondsForwardFromItsFirstReading()
    {
        // The clock's readings differ from run to run, so only what they mean is compared: a Duration in seconds,
        // never negative and never going backwards (the VM counts from its first use in the test process).
        const string source = """
            export fun main() {
                var first = now();
                var total = 0;
                for (i in 0..2000) { total += i; }
                var second = now();
                print(first >= 0s, second >= first, second - first < 5s, total);
            }
            """;
        await AssertSamePrints(source);
        Assert.Contains("$nw", Compile(source));
    }

    /// <summary>
    /// String.trim ($st in froglet-lib.js) strips exactly what the virtual machine's <see cref="string.Trim()"/> strips
    /// (<see cref="char.IsWhiteSpace(char)"/>: \x85 yes, \u200b and \ufeff no, unlike JavaScript's own trim), from both
    /// ends and nowhere else; and it stays linear on text a page may receive from anyone. Regression: the regex it was
    /// (<c>^[ws]+|[ws]+$</c>) took seconds on 100 000 spaces between two letters.
    /// </summary>
    [Fact]
    public async Task StringTrim_StripsTheVirtualMachinesWhitespaceInLinearTime()
    {
        int[] whitespace = Enumerable.Range(0, 0x10000).Where(unit => char.IsWhiteSpace((char)unit)).ToArray();
        Assert.Contains(0x85, whitespace);
        Assert.DoesNotContain(0x200B, whitespace);
        Assert.DoesNotContain(0xFEFF, whitespace);
        // A few texts with the virtual machine's own answer, as UTF-16 code units (lone surrogates included).
        string[] samples =
        [
            "", " ", "  \t\n ", "a", " a ", "\u3000a b\u2029", "\u200ba\u200b", "\ufeffa\ufeff", "\u0085\u00a0a\u0085\u00a0",
            "\ud800 \ud800", " \udfff", "a\u2000\u200a\u200bb", "\u180e a \u180e", "\u0009\u000a\u000b\u000c\u000d\u001c"
        ];
        int[][] inputs = samples.Select(text => text.Select(unit => (int)unit).ToArray()).ToArray();
        int[][] trimmed = samples.Select(text => text.Trim().Select(unit => (int)unit).ToArray()).ToArray();

        string module = Compile("export fun trimmed(text: String): String { return text.trim(); }\n");
        string script = $$"""
            const ws = new Set({{JsonSerializer.Serialize(whitespace)}});
            const inputs = {{JsonSerializer.Serialize(inputs)}}, trimmed = {{JsonSerializer.Serialize(trimmed)}};
            const text = units => String.fromCharCode(...units);
            const wrong = [];
            for (let i = 0; i < inputs.length; i++)
                if (m.trimmed(text(inputs[i])) !== text(trimmed[i])) wrong.push("sample " + i);
            // Every code unit at both ends and in the middle: stripped at the ends exactly when it is whitespace.
            for (let unit = 0; unit < 0x10000; unit++) {
                const c = String.fromCharCode(unit);
                const expected = ws.has(unit) ? "a" + c + "b" : c + c + "a" + c + "b" + c;
                if (m.trimmed(c + c + "a" + c + "b" + c) !== expected) wrong.push("unit " + unit.toString(16));
            }
            const all = [...ws].map(unit => String.fromCharCode(unit)).join("");
            if (m.trimmed(all + all) !== "") wrong.push("only whitespace");
            if (m.trimmed(all + "x" + all + "y" + all) !== "x" + all + "y") wrong.push("whitespace inside");
            // The pathological inputs of a backtracking regex: long whitespace runs not at the end.
            const n = 100000, started = performance.now();
            const results = [
                m.trimmed("a" + " ".repeat(n) + "a"), m.trimmed(" ".repeat(n) + "a" + " ".repeat(n)),
                m.trimmed("a" + "\u3000\t".repeat(n) + "a" + "\u200b"), m.trimmed(" ".repeat(n))
            ];
            const ms = performance.now() - started;
            if (results[0].length !== n + 2 || results[1] !== "a" || results[2].length !== 2 * n + 3 || results[3] !== "")
                wrong.push("long runs");
            process.stdout.write(JSON.stringify({ wrong: wrong.slice(0, 20), ms }));
            """;
        NodeRun run = await RunModule(module, script);
        Assert.True(run.ExitCode == 0, run.Error);
        using JsonDocument result = JsonDocument.Parse(run.Output);
        Assert.Empty(result.RootElement.GetProperty("wrong").EnumerateArray().Select(item => item.GetString()));
        double ms = result.RootElement.GetProperty("ms").GetDouble();
        Assert.True(ms < 500, $"trimming 100 000-unit whitespace runs took {ms:F0} ms");
    }

    // ───────────────────────────── what is refused, and where ─────────────────────────────

    [Theory]
    [InlineData("export fun main() { var f: Int32 = 5; print(f); }", "FLETJS003")]
    [InlineData("export fun main() { try { print(1); } catch (e) { print(2); } }", "FLETJS002")]
    public void UnsupportedConstructs_AreRefusedWithACodeAtTheirSource(string source, string code)
    {
        FletWebCompilationResult result = FletWebCompiler.CompileSource(source);
        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code.StartsWith("FLETJS", StringComparison.Ordinal));
        Assert.Equal(code, diagnostic.Code);
        Assert.Equal(1, diagnostic.Position.Line);
    }

    // ───────────────────────────── one code base, every target ─────────────────────────────

    [Fact]
    public async Task StdPlatform_AnswersWebInAWebBuildAndNativeOnTheVirtualMachine()
    {
        const string source = """
            include std.platform as platform;
            export fun main() {
                print(platform.target(), platform.isWeb(), platform.isNative(), platform.name(), platform.form(),
                    platform.isDesktop(), platform.isTablet(), platform.isMobile());
            }
            """;
        // Natively the name is the operating system, as the page's data-platform says it; in a browser, "web".
        string system = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
        Assert.Equal($"native false true {system} desktop true false false\n", RunVmPrints(source).Output);
        NodeRun web = await RunJsMain(Compile(source));
        Assert.Equal("web true false web desktop true false false\n", web.Output);
    }

    /// <summary>In a browser, form() is what froglet-page.js puts in data-form-factor: a coarse pointer that cannot hover
    /// is a phone, or a tablet when the screen's shorter side is at least 600 CSS pixels.</summary>
    [Theory]
    [InlineData(true, 390, 844, "mobile false true")]
    [InlineData(true, 1180, 820, "tablet true false")]
    [InlineData(false, 390, 844, "desktop false false")]
    public async Task StdPlatform_FormInABrowser_FollowsThePointerAndTheScreen(bool coarse, int width, int height, string expected)
    {
        string module = Compile("""
            include std.platform as platform;
            export fun main() { print(platform.form(), platform.isTablet(), platform.isMobile()); }
            """);
        NodeRun run = await RunModule(module,
            $"globalThis.matchMedia = q => ({{ matches: q === \"(hover: none) and (pointer: coarse)\" && {(coarse ? "true" : "false")} }});\n" +
            $"globalThis.screen = {{ width: {width}, height: {height} }};\nm.main();\n");
        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal(expected + "\n", run.Output);
    }

    [Fact]
    public async Task PerTargetFiles_ReplaceTheirModuleForTheirTargetOnly()
    {
        string folder = Directory.CreateTempSubdirectory("froglet-web-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "keys.flet"), "export fun shortcut(): String { return \"Ctrl+S\"; }\n");
            File.WriteAllText(Path.Combine(folder, "keys.web.flet"), "export fun shortcut(): String { return \"web Ctrl+S\"; }\n");
            string entry = Path.Combine(folder, "main.flet");
            File.WriteAllText(entry, "include keys as keys;\nexport fun main() { print(keys.shortcut()); }\n");

            using StringWriter output = new() { NewLine = "\n" };
            FletHost native = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
            FletCompilationResult compiled = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(native);
            Assert.True(compiled.IsSuccess, string.Join("\n", compiled.Diagnostics));
            using (FletVirtualMachine vm = new(compiled.Module!, native))
            {
                Assert.True(vm.Execute().IsSuccess);
                Assert.True(vm.InvokeFunction("main").IsSuccess);
            }
            Assert.Equal("Ctrl+S\n", output.ToString());

            FletWebCompilationResult web = FletWebCompiler.CompileFile(entry);
            Assert.True(web.IsSuccess, string.Join("\n", web.Diagnostics));
            Assert.Equal("web Ctrl+S\n", (await RunJsMain(web.JavaScript!)).Output);

            // The entry file too: main.web.flet is the web build's entry.
            File.WriteAllText(Path.Combine(folder, "main.web.flet"), "export fun main() { print(\"web entry\"); }\n");
            FletWebCompilationResult webEntry = FletWebCompiler.CompileFile(entry);
            Assert.EndsWith("main.web.flet", webEntry.SourcePath);
            Assert.Equal("web entry\n", (await RunJsMain(webEntry.JavaScript!)).Output);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // ───────────────────────────── the site and the page runtime ─────────────────────────────

    /// <summary>
    /// An application's generated page is titled after the project's <c>app title</c>, its theme colours from
    /// <c>app theme-color</c>; without a manifest, after its file.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Site_TitlesTheApplicationsPageAfterTheProjectsAppTitle(bool manifest)
    {
        string site = Directory.CreateTempSubdirectory("froglet-web-title-").FullName;
        string output = site + "-web";
        try
        {
            if (manifest)
            {
                File.WriteAllText(Path.Combine(site, "project.pad"), """
                    project shop {
                        include std
                        app {
                            title            = "Card & Shop"
                            theme-color      = "#ffffff"
                            theme-color-dark = "#1c1f26"
                        }
                    }
                    """);
            }
            File.WriteAllText(Path.Combine(site, "shop.fletx"), """
                include std.dom;
                export fun App(): Node { return <p>cards</p>; }
                """);
            FletWebSiteResult built = FletWebSite.Build(site, output);
            Assert.True(built.Success, string.Join("\n", built.Diagnostics));
            string page = File.ReadAllText(Path.Combine(output, "shop.html"));
            if (manifest)
            {
                Assert.Contains("<title>Card &amp; Shop</title>", page);
                Assert.Contains("<meta name=\"theme-color\" content=\"#1c1f26\" media=\"(prefers-color-scheme: dark)\">", page);
            }
            else
            {
                Assert.Contains("<title>shop</title>", page);
                Assert.DoesNotContain("theme-color", page);
            }
        }
        finally
        {
            Directory.Delete(site, recursive: true);
            if (Directory.Exists(output))
                Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public void Site_RewritesTheScriptTagAndKeepsOnlyTheRuntimePartsTheLogicNames()
    {
        string output = Path.Combine(Path.GetTempPath(), "froglet-web-site-" + Guid.NewGuid().ToString("N"));
        try
        {
            FletWebSiteResult site = FletWebSite.Build(Path.Combine(WEB, "counter"), output);
            Assert.True(site.Success, string.Join("\n", site.Diagnostics));
            Assert.Equal(["effects", "send", "timer"], site.RuntimeParts);
            string html = File.ReadAllText(Path.Combine(output, "index.html"));
            Assert.Contains("<link rel=\"modulepreload\" href=\"logic.js\"><script type=\"module\" src=\"froglet-page.js\" data-froglet=\"logic.js\"></script>", html);
            Assert.DoesNotContain("application/froglet", html);
            Assert.True(File.Exists(Path.Combine(output, "logic.js")));
            Assert.False(File.Exists(Path.Combine(output, "logic.flet")));
            Assert.Contains("setTimeout", site.PageRuntime);
            Assert.DoesNotContain("WebSocket", site.PageRuntime);
            Assert.DoesNotContain("//", site.PageRuntime.Replace("://", "", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(output))
                Directory.Delete(output, recursive: true);
        }
    }

    /// <summary>A page in a sub-folder loads the one runtime at the site's root and its own logic beside it (data-froglet
    /// is read against the page's address).</summary>
    [Fact]
    public void Site_PageInASubFolder_LoadsTheRootRuntimeAndTheLogicBesideIt()
    {
        string root = Path.Combine(Path.GetTempPath(), "froglet-web-sub-" + Guid.NewGuid().ToString("N"));
        string site = Path.Combine(root, "site"), output = Path.Combine(root, "out");
        try
        {
            Directory.CreateDirectory(Path.Combine(site, "docs"));
            File.WriteAllText(Path.Combine(site, "docs", "logic.flet"),
                "export fun start(): String { return \"text\\tstatus\\tready\\n\"; }\n" +
                "export fun handle(kind: String, action: String, id: String): String { return \"\"; }\n");
            File.WriteAllText(Path.Combine(site, "docs", "page.html"),
                "<!doctype html><p id=\"status\"></p><script type=\"application/froglet\" src=\"logic.flet\"></script>");
            FletWebSiteResult result = FletWebSite.Build(site, output);
            Assert.True(result.Success, string.Join("\n", result.Diagnostics));
            string html = File.ReadAllText(Path.Combine(output, "docs", "page.html"));
            Assert.Contains("<link rel=\"modulepreload\" href=\"logic.js\"><script type=\"module\" src=\"../froglet-page.js\" data-froglet=\"logic.js\"></script>", html);
            Assert.True(File.Exists(Path.Combine(output, "froglet-page.js")));
            Assert.True(File.Exists(Path.Combine(output, "docs", "logic.js")));
            Assert.Contains("D.baseURI", result.PageRuntime);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A page's routes (data-route-&lt;channel&gt;) are kept on the rewritten tag and their transports in the
    /// runtime; an attribute that only looks like one (no channel name, or a character a channel's name has not) is
    /// neither kept nor read.</summary>
    [Fact]
    public void Site_KeepsThePagesRoutesAndTheTransportsTheyName()
    {
        string root = Path.Combine(Path.GetTempPath(), "froglet-web-routes-" + Guid.NewGuid().ToString("N"));
        string site = Path.Combine(root, "site"), output = Path.Combine(root, "out");
        try
        {
            Directory.CreateDirectory(site);
            File.WriteAllText(Path.Combine(site, "logic.flet"),
                "export fun start(): String { return \"send\\tpond\\tready\\n\"; }\n" +
                "export fun handle(kind: String, action: String, id: String): String { return \"\"; }\n");
            File.WriteAllText(Path.Combine(site, "index.html"),
                "<!doctype html><script type=\"application/froglet\" src=\"logic.flet\" data-origin=\"vscode-webview://x\" " +
                "data-route-pond=\"post\" data-route-api=\"fetch:api/message\" data-route-=\"ws://a\" data-route-a&b=\"ws://b\" " +
                "data-fetch-token=\"X-Pond-Token\"></script>");
            FletWebSiteResult result = FletWebSite.Build(site, output);
            Assert.True(result.Success, string.Join("\n", result.Diagnostics));
            Assert.Equal(["effects", "fetch", "post", "route", "send"], result.RuntimeParts);
            string html = File.ReadAllText(Path.Combine(output, "index.html"));
            Assert.Contains(" data-origin=\"vscode-webview://x\" data-fetch-token=\"X-Pond-Token\" data-route-api=\"fetch:api/message\" data-route-pond=\"post\"></script>", html);
            Assert.Contains("fetch-token", result.PageRuntime);
            Assert.DoesNotContain("ws://", html);
            Assert.DoesNotContain("WebSocket", result.PageRuntime);
            Assert.Contains("data-route-", result.PageRuntime);
            Assert.True(FletWebSite.IsRoute("data-route-pond.v1"));
            Assert.True(FletWebSite.IsRoute("DATA-ROUTE-Api"));
            Assert.False(FletWebSite.IsRoute("data-route-"));
            Assert.False(FletWebSite.IsRoute("data-route-a/b"));
            Assert.False(FletWebSite.IsRoute("data-routes"));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void PageRuntime_LeavesOutWhatTheLogicNeverNames()
    {
        string none = FletWebSite.PageRuntimeWith([]);
        Assert.DoesNotContain("setTimeout", none);
        Assert.DoesNotContain("send:3", none);
        Assert.Equal(["timer"], FletWebSite.PartsUsedBy(["timer\t", "x"]));
        Assert.Equal(["send"], FletWebSite.PartsUsedBy(["a\nsend\tb"]));
        Assert.Empty(FletWebSite.PartsUsedBy(["timers", "resend\t"]));
        Assert.Equal("ws", FletWebSite.ChannelPart("wss://example.org/socket"));
        Assert.Equal("frame", FletWebSite.ChannelPart("frame:vue"));
    }

    [Fact]
    public void PageRuntime_StaysUnderItsGzippedBudget()
    {
        byte[] full = Encoding.UTF8.GetBytes(FletWebSite.PageRuntime);
        using MemoryStream compressed = new();
        using (GZipStream gzip = new(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
            gzip.Write(full);
        Assert.True(compressed.Length < 3520, $"froglet-page.js with every part is {compressed.Length} bytes gzipped.");
    }

    [Fact]
    public async Task PageRuntime_BehavesAsTheNativeHostUnderADomShim()
    {
        string folder = Directory.CreateTempSubdirectory("froglet-page-").FullName;
        try
        {
            string page = Path.Combine(folder, "froglet-page.js");
            File.WriteAllText(page, FletWebSite.PageRuntime);
            string logic = Path.Combine(folder, "logic.js");
            File.WriteAllText(logic, Compile(File.ReadAllText(Path.Combine(WEB, "counter", "logic.flet"))));
            NodeRun run = await RunNode(["--no-warnings", Path.Combine(WEB, "page-shim-test.mjs"), page, logic], null);
            Assert.True(run.ExitCode == 0, run.Output + run.Error);
            Assert.EndsWith("all passed\n", run.Output.ReplaceLineEndings("\n"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // ───────────────────────────── std.dom: a page's script ─────────────────────────────

    /// <summary>
    /// A page script on dom-run.mjs's small DOM, its output compared with expected.txt; LilyFrame's host runs the same
    /// cases natively (native/lilyframe-host/tests/froglet_dom.rs) and must print the same. <c>bind</c>: dom.bind from
    /// records and Json values, dom.list's adds, moves, re-renders and removals, dataset, text nodes and fragments.
    /// </summary>
    [Theory]
    [InlineData("todo")]
    [InlineData("bind")]
    [InlineData("rect")]
    [InlineData("history")]
    // The address read at launch (address.txt), and hashchange after popstate: a link, location.hash, Back.
    [InlineData("hash")]
    // std.ui's Style: what MOSS generates, a record of style functions (FLETC1501 natively before).
    [InlineData("styles")]
    public async Task DomScript_RunsOnAPageAsJavaScriptWould(string name)
    {
        string folder = Directory.CreateTempSubdirectory("froglet-dom-").FullName;
        try
        {
            string todo = Path.Combine(WEB, "dom", name);
            string logic = Path.Combine(folder, "logic.js");
            FletWebCompilationResult result = FletWebCompiler.CompileFile(Path.Combine(todo, "logic.flet"));
            Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
            Assert.True(result.UsesDom);
            Assert.Contains("$fl as __froglet", result.JavaScript);
            File.WriteAllText(logic, result.JavaScript);
            NodeRun run = await RunNode(["--no-warnings", Path.Combine(WEB, "dom", "dom-run.mjs"),
                Path.Combine(todo, "page.html"), logic, Path.Combine(todo, "steps.json")], null);
            Assert.True(run.ExitCode == 0, run.Output + run.Error);
            Assert.Equal(File.ReadAllText(Path.Combine(todo, "expected.txt")).ReplaceLineEndings("\n"),
                run.Output.ReplaceLineEndings("\n"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("document.body.setAttribute(\"onclick\", \"x()\");", "FLET3305")]
    [InlineData("document.body.setAttribute(\"SRCDOC\", \"<b>\");", "FLET3305")]
    [InlineData("document.body.setAttribute(\"href\", \" java\\tscript:alert(1)\");", "FLET3305")]
    [InlineData("document.body.setAttribute(\"src\", \"data:text/html,<script>\");", "FLET3305")]
    [InlineData("document.body.setAttribute(\"src\", \"data:image/svg+xml,<svg>\");", "FLET3305")]
    [InlineData("document.body.setAttribute(\"style\", \"background: url(javascript:x)\");", "FLET3305")]
    [InlineData("document.body.append(document.createElement(\"script\"));", "FLET3305")]
    [InlineData("document.body.append(document.createElement(\"IFRAME\"));", "FLET3305")]
    [InlineData("document.getElementById(\"s\").textContent = \"alert(1)\";", "FLET3305")]
    [InlineData("document.getElementById(\"s\").append(document.createElement(\"b\"));", "FLET3305")]
    [InlineData("document.getElementById(\"missing\").textContent = \"x\";", "FLET3304")]
    [InlineData("document.getElementById(\"s\").append(\"alert(1)\");", "FLET3305")]
    [InlineData("document.body.dataset.set(\"row-id\", \"x\");", "FLET3305")]
    [InlineData("const p = document.createElement(\"p\");\ndocument.body.append(p);\np.setAttribute(\"data-attr-onclick\", \"a\");\nbind(p, json.parse(\"{\\\"a\\\": \\\"x()\\\"}\"));", "FLET3305")]
    [InlineData("const p = document.createElement(\"p\");\ndocument.body.append(p);\np.setAttribute(\"data-attr-href\", \"a\");\nbind(p, json.parse(\"{\\\"a\\\": \\\" JavaScript:x\\\"}\"));", "FLET3305")]
    [InlineData("list(document.body, [\"a\", \"b\", \"a\"], fun(s: String): String { return s; }, fun(s: String): Element { return document.createElement(\"i\"); });", "FLET3305")]
    [InlineData("json.parse(\"[1,]\");", "FLET3303")]
    [InlineData("json.parse(\"01\");", "FLET3303")]
    [InlineData("json.parse(\"[1 2]\");", "FLET3303")]
    [InlineData("json.parse(\"{\\\"a\\\": tru}\");", "FLET3303")]
    // An attribute name of 257 characters (the host takes 256 at most), and the root emptied, which would take the
    // head and the body out of the page (the host keeps them where they are).
    [InlineData(LongName + "a\";\ndocument.body.setAttribute(name, \"x\");", "FLET3305")]
    [InlineData(LongName + "a\";\ndocument.body.toggleAttribute(name);", "FLET3305")]
    [InlineData("document.documentElement.textContent = \"x\";", "FLET3305")]
    [InlineData("document.documentElement.textContent = \"\";", "FLET3305")]
    [InlineData("document.documentElement.replaceChildren();", "FLET3305")]
    public async Task DomScript_RefusesWhatTheNativeHostRefuses(string statement, string code)
    {
        string output = await RunDomStatement(statement);
        Assert.StartsWith("error: " + code + ":", output);
        Assert.DoesNotContain("not refused", output);
    }

    /// <summary>A name of 256 characters in a Froglet statement: <c>const name = "aaa…</c>, its closing quote left out.</summary>
    private const string LongName = "const name = \"" +
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" +
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" +
        "aaaaaaaa";

    // What the host takes, the web build takes too: a name of 256 characters, the body emptied.
    [Theory]
    [InlineData(LongName + "\";\ndocument.body.setAttribute(name, \"x\");")]
    [InlineData("document.body.textContent = \"x\";")]
    [InlineData("document.body.replaceChildren();")]
    [InlineData("document.getElementById(\"p\").replaceChildren();")]
    public async Task DomScript_TakesWhatTheNativeHostTakes(string statement)
    {
        string output = await RunDomStatement(statement);
        Assert.Contains("not refused", output);
        Assert.DoesNotContain("error:", output);
    }

    /// <summary>A page script whose start runs the statement, then logs "not refused"; what it wrote.</summary>
    private static async Task<string> RunDomStatement(string statement)
    {
        string folder = Directory.CreateTempSubdirectory("froglet-dom-").FullName;
        try
        {
            string source = "include std.dom;\ninclude std.json as json;\nexport fun start() {\n" + statement + "\nconsole.log(\"not refused\");\n}\n";
            string logic = Path.Combine(folder, "logic.js");
            File.WriteAllText(logic, Compile(source));
            string page = Path.Combine(folder, "page.html");
            File.WriteAllText(page, "<!doctype html><body><p id=\"p\"></p><script id=\"s\"></script></body>");
            string steps = Path.Combine(folder, "steps.json");
            File.WriteAllText(steps, "[]");
            NodeRun run = await RunNode(["--no-warnings", Path.Combine(WEB, "dom", "dom-run.mjs"), page, logic, steps], null);
            Assert.True(run.ExitCode == 0, run.Output + run.Error);
            return run.Output;
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// A List and a Map that come back from a call through a function value keep their types in the typed lowering,
    /// as a closure's typed cell does; the page prints what the virtual machine prints.
    /// </summary>
    [Fact]
    public async Task FunctionValueResults_KeepTheirListAndMapTypes() => await AssertSamePrints(
        """
        record Named { name: String, n: Int }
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
        fun names(r: Named, f: fun(): List<Named>): Int {
            Int total = 0;
            for (x in f()) { total = total * 10 + x.name.length; }
            return total + run(fun(): Int => r.name.length + r.n);
        }
        fun run(f: fun(): Int): Int { return f(); }
        export fun main() {
            Named first = Named(name: "ab", n: 3);
            print(items(fun(): List<Int> => [1, 2, 3]), table(fun(): Map<String, Int> {
                Map<String, Int> m = {"a": 1, "b": 2};
                return m;
            }), names(first, fun(): List<Named> => [first, Named(name: "abcd", n: 1)]));
        }
        """);

    // A Float read from a record's field or a list's element is boxed on the web: compared with <, <=, > or >= to a
    // raw Float or an Int it is a number, not NaN (a fit that took only its first box, every later p.x < x0 false).
    [Fact]
    public async Task Floats_FromRecordsAndListsCompareAsNumbers() => await AssertSamePrints(
        """
        record P { x: Float, y: Float }
        export fun main() {
            const ps = [P(x: 1.25, y: 2.0), P(x: -355.95, y: -46.0), P(x: 96.5, y: 6.0)];
            var x0 = 0.0;
            var x1 = 0.0;
            var first = true;
            for (p in ps) {
                if (first || p.x < x0) { x0 = p.x; }
                if (first || p.x > x1) { x1 = p.x; }
                first = false;
            }
            print(x0, x1);
            const xs: List<Float> = [2.5, -1.0];
            const q = ps[1];
            print(q.x < 0.0, q.x <= -355.95, q.y >= -46.0, q.y > 0, xs[0] < xs[1], xs[1] < 0, 3 < xs[0], q.x < q.y);
        }
        """);

    [Fact]
    public async Task Floats_ComputeAndPrintAsTheVirtualMachine() => await AssertSamePrints(
        """
        record P { x: Float, y: Float }
        fun half(x: Float): Float { return x / 2.0; }
        fun avg(values: List<Float>): Float {
            var total = 0.0;
            for (v in values) { total = total + v; }
            return total / Float(len(values));
        }
        fun sum(p: P): Float { return p.x + p.y; }
        fun pick(flag: Bool): Any { return if (flag) 1.5 else 2; }
        export fun main() {
            const a = 0.1 + 0.2;
            print(a, half(3.0), avg([1.5, 2.5, 4.0]), str(a), "in ${a}");
            const p = P(x: 1.25, y: 2.5);
            print(sum(p), p, p with { y: -0.0 }, p == P(x: 1.25, y: 2.5));
            var xs: List<Float> = [1.0, 2.5, -0.0];
            xs.add(3.0);
            xs[0] = xs[0] + 0.5;
            print(xs, xs[1] * 2.0, xs[0] + 1, xs.contains(2.5), xs.indexOf(3.0), xs.contains(3));
            const i = 7;
            const f = i * 1.5;
            print(f, Int(f), Int(-f), Float(3), 1.0 / 3.0, 100000000000000000.0, 10000000000000000.0, 0.00001, 0.0001, -0.0);
            print(2.0 == 2, 3 is Float, 2.5 is Int, 2.5 is Number, min(1.5, 2), max(1, 2), clamp(5.5, 0.0, 2.0), min(-0.0, 0.0), max(-0.0, 0.0));
            print((2.345).toFixed(2), (-0.001).toFixed(2), (1234.5678).toFixed(0), (0.5).toFixed(0), (1.005).toFixed(2), i.toFixed(3), (-0.0).toFixed(1));
            var big = 1.0;
            for (k in 0..25) { big = big * 10.0; }
            print(big.toFixed(2), big, -big, Int(big / 100000000.0));
            var m: Map<String, Any> = {"a": 1.5, "b": 2};
            print(m, m["a"] == 1.5, m["b"] == 2.0);
            var any: Any = 2.5;
            print(any + 1, 1 + any, any == 2.5, typeOf(any), typeOf(1.0), typeOf(1), any * any, any > 2, any / 2, any % 2, -any);
            print(pick(true), pick(false), pick(true) == 1.5, typeOf(pick(false)));
            const twice = fun(x: Float): Float { return x * 2.0; };
            print(twice(1.25), twice(3));
            var acc = 0.0;
            const add = fun(x: Float) { acc = acc + x; };
            add(1.5);
            add(2.25);
            print(acc);
            if (0.0) { print("truthy zero"); } else { print("falsy zero"); }
            if (-0.0) { print("truthy minus zero"); } else { print("falsy minus zero"); }
            print(-a, 10.0 % 3.0, -10.0 % 3.0, a < 0.5, a >= 0.3, -i * 0.5, 7 / 2, 7.0 / 2);
            var counter = 0.5;
            counter += 1;
            counter *= 3.0;
            print(counter, "s ${counter} ${a}");
            var huge = 1.0;
            for (k in 0..400) { huge = huge * 10.0; }
            const nan = huge - huge;
            print(huge, -huge, nan, nan == nan, nan != nan, nan < 1.0, huge.toFixed(1), nan.toFixed(1), min(nan, 1.0));
            if (nan) { print("nan is truthy"); }
            var tiny = 1.0;
            for (k in 0..25) { tiny = tiny / 2.0; }
            var tinier = 1.0;
            for (k in 0..958) { tinier = tinier / 2.0; }
            print(tiny, -tiny, tinier, 1.0 / 1024.0, 123456789012345678.0, 0.1 * 3.0);
            print(Int(huge));
        }
        """, expectedError: "FLET2009");

    /// <summary>
    /// std.math in a browser: Math's functions, with round half away from zero ($rn) and C's pow ($pw) where Math
    /// differs. The exact functions are printed; the others, whose last bit two math libraries may disagree on, are
    /// compared within a few ulps.
    /// </summary>
    [Fact]
    public async Task StdMath_ComputesAndPrintsAsTheVirtualMachine() => await AssertSamePrints(
        """
        include std.math as math;
        fun near(a: Float, b: Float): Bool { return math.abs(a - b) <= math.abs(b) * 0.000000000000001; }
        export fun main() {
            const nan = math.sqrt(-1.0);
            const inf = math.exp(1000.0);
            const ninf = -inf;
            print(math.PI, math.E, math.sqrt(2.25), math.sqrt(16), nan, math.sqrt(-0.0), math.sqrt(inf));
            print(math.abs(-2.5), math.abs(-3), math.abs(-0.0), math.floor(-2.5), math.ceil(-2.5), math.ceil(-0.5), math.floor(ninf));
            print(math.round(2.5), math.round(-2.5), math.round(0.5), math.round(1.5), math.round(-1.5), math.round(-0.4),
                math.round(-0.5), math.round(0.49999999999999994), math.round(4503599627370497.0), math.round(nan), math.round(ninf));
            print(math.sin(0.0), math.sin(-0.0), math.cos(0.0), math.atan2(0.0, -1.0), math.atan2(-0.0, -1.0), math.exp(0.0),
                math.exp(ninf), math.log(1.0), math.log(0.0), math.log(-1.0), math.isNaN(math.sin(inf)));
            print(math.log10(1000.0), math.log10(0.0), math.pow(2.0, 10.0), math.pow(2, 10), math.pow(1.0, nan), math.pow(nan, 0.0),
                math.pow(-1.0, inf), math.pow(-1.0, ninf), math.pow(-8.0, 1.0 / 3.0), math.pow(0.0, -1.0), math.pow(-2.0, 3.0));
            print(math.hypot(3.0, 4.0), math.hypot(3, 4), math.hypot(inf, nan), math.hypot(nan, ninf), math.hypot(nan, 1.0),
                math.isNaN(nan), math.isNaN(1.0), math.isFinite(1.0), math.isFinite(inf), math.isFinite(nan));
            print(near(math.sin(1.0), 0.8414709848078965), near(math.cos(1.0), 0.5403023058681398),
                near(math.tan(1.0), 1.5574077246549023), near(math.atan2(1.0, 1.0), math.PI / 4.0), near(math.exp(1.0), math.E),
                near(math.log(10.0), 2.302585092994046), near(math.log10(2.0), 0.3010299956639812),
                near(math.pow(2.0, 0.5), math.sqrt(2.0)), math.atan2(1.0, 0.0) == math.PI / 2.0, math.sqrt(2.0) == 1.4142135623730951);
            var xs: List<Float> = [2.25, -2.5];
            const i = 9;
            print(math.sqrt(xs[0]), math.round(xs[1]), math.sqrt(i), str(math.round(2.5)), "pi ${math.PI}", Int(math.round(-2.5)),
                typeOf(math.abs(-3)), 2.0 * math.PI);
            if (math.isNaN(nan)) { print("nan tested"); }
            if (!math.isFinite(inf)) { print("inf tested"); }
        }
        """);

    [Fact]
    public async Task FloatDivisionByZero_FailsAsTheVirtualMachine() => await AssertSamePrints(
        """
        export fun main() {
            var zero = 0.0;
            print(1.0 / 3.0);
            print(1.0 / zero);
        }
        """, expectedError: "FLET2002");

    [Fact]
    public async Task FloatConversionsOfOtherValues_FailAsTheVirtualMachine() => await AssertSamePrints(
        """
        export fun main() {
            var text: Any = "x";
            print(clamp(1.0, 0.0, 2.0));
            print(Float(text));
        }
        """, expectedError: "FLET3002");

    /// <summary>
    /// A Float is written as .NET's "G" writes it, and toFixed as JavaScript's toFixed (exact below 1e21, the
    /// integer's digits above): thousands of doubles of every magnitude, as literals, through both runtimes.
    /// </summary>
    [Fact]
    public async Task FloatFormatting_MatchesTheVirtualMachineOnRandomDoubles()
    {
        Random random = new(20261202);
        StringBuilder source = new("export fun main() {\n");
        for (int index = 0; index < 1500; index++)
        {
            double value = (index % 3) switch
            {
                0 => (random.NextDouble() - 0.5) * Math.Pow(10, random.Next(-30, 30)),
                1 => BitConverter.Int64BitsToDouble(random.NextInt64()),
                _ => Math.Round(random.NextDouble() * 100000) / 1000 + 0.0005
            };
            if (!double.IsFinite(value))
                value = 1.5;
            string literal = PlainDecimal(Math.Abs(value));
            string written = value < 0 ? "-" + literal : literal;
            source.Append("    print(").Append(written).Append(", (").Append(written).Append(").toFixed(")
                .Append(random.Next(0, 21)).Append("));\n");
        }
        source.Append("}\n");
        VmRun vm = RunVmPrints(source.ToString());
        Assert.Null(vm.Error);
        NodeRun js = await RunJsMain(Compile(source.ToString()));
        Assert.True(js.ExitCode == 0, js.Error);
        Assert.Equal(vm.Output, js.Output);
    }

    /// <summary>A double's exact shortest decimal without an exponent (Froglet has no exponent literals).</summary>
    private static string PlainDecimal(double value)
    {
        string round = value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        int e = round.IndexOf('E');
        if (e < 0)
            return round.Contains('.') ? round : round + ".0";
        string mantissa = round[..e].Replace(".", "");
        int exponent = int.Parse(round[(e + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        int point = exponent + 1;
        return point <= 0
            ? "0." + new string('0', -point) + mantissa
            : point >= mantissa.Length
                ? mantissa + new string('0', point - mantissa.Length) + ".0"
                : mantissa[..point] + "." + mantissa[point..];
    }

    private const string DecodeRecords = """
        include std.json as json;

        record Item { name: String, price: Float, tags: List<String>, note: String? }
        record Order { id: Int, items: List<Item>, paid: Bool, extra: Map<String, Int>, raw: Json?, parent: Order? }

        fun show(order: Order): String {
            var out = str(order.id) + " " + str(order.paid) + " " + str(order.items.length);
            for (item in order.items) {
                out = out + " | " + item.name + " " + str(item.price) + " " + str(item.tags) + " " + (item.note ?? "-");
            }
            const raw = order.raw;
            var parentText = "none";
            const parent = order.parent;
            if (parent != null) {
                const known: Order = parent;
                parentText = str(known.id);
            }
            return out + " " + str(order.extra) + " raw " + (if (raw == null) "none" else raw.text) +
                " parent " + parentText;
        }

        """;

    /// <summary>
    /// json.decode&lt;T&gt; reads records, lists, maps, optional members, Ints, Floats, Bools, Strings and Json values the
    /// same on both runtimes, from text and from a Json already parsed.
    /// </summary>
    [Fact]
    public async Task JsonDecode_ReadsTypedValuesAsTheVirtualMachine() => await AssertSamePrints(DecodeRecords +
        """
        export fun main() {
            const text = "{\"id\": 42, \"paid\": true, \"items\": [{\"name\": \"pen\", \"price\": 1.5, \"tags\": [\"a\", \"b\"]}, {\"name\": \"ink\", \"price\": 2, \"tags\": [], \"note\": \"blue\", \"unknown\": [1]}], \"extra\": {\"x\": 1, \"y\": -2}, \"raw\": \"kept\", \"parent\": {\"id\": 1, \"paid\": false, \"items\": [], \"extra\": {}, \"parent\": null}}";
            print(show(json.decode<Order>(text)));
            print(json.decode<List<Float>>("[1, 2.5, -0, 1e3, -1.5E-7, 123456789012345678901234567890]"));
            print(json.decode<Map<String, String>>("{\"b\": \"x\", \"a\": \"y\", \"b\": \"z\"}"));
            print(json.decode<List<List<Int>>>("[[1, 2], [], [-9223372036854775808, 9223372036854775807]]"));
            print(json.decode<List<Int?>>("[1, null, 3]"), json.decode<Bool>("false"), json.decode<String>("\"\\u00e9\\ud83d\\ude00\""));
            const items = json.parse(text).get("items");
            if (items != null) {
                const list = json.decode<List<Item>>(items);
                print(list.length, list[1].name, list[1].note ?? "-");
            }
            print(json.decode<Int?>("null") ?? -1, json.decode<Json>("[1, 2]").length, json.decode<Float>("7"));
        }
        """);

    [Theory]
    [InlineData("{\"id\": 1, \"paid\": true, \"items\": [{\"name\": \"pen\", \"price\": \"cheap\", \"tags\": []}], \"extra\": {}}")]
    [InlineData("{\"id\": 1.5, \"paid\": true, \"items\": [], \"extra\": {}}")]
    [InlineData("{\"id\": 9223372036854775808, \"paid\": true, \"items\": [], \"extra\": {}}")]
    [InlineData("{\"id\": 1, \"items\": [], \"extra\": {}}")]
    [InlineData("{\"id\": 1, \"paid\": \"true\", \"items\": [], \"extra\": {}}")]
    [InlineData("{\"id\": 1, \"paid\": true, \"items\": [], \"extra\": {\"a b\": \"x\"}}")]
    [InlineData("[1, 2]")]
    [InlineData("null")]
    [InlineData("{\"id\": 1, \"paid\": true, \"items\": [{\"name\": \"pen\", \"price\": 1, \"tags\": [1]}], \"extra\": {}}")]
    [InlineData("{\"id\": 1, \"paid\": true, \"items\": [], \"extra\": {}, \"parent\": {\"id\": 2, \"paid\": true, \"items\": {}, \"extra\": {}}}")]
    [InlineData("{\"id\": 1, \"paid\": true, \"items\": [], \"extra\": {}} trailing")]
    public async Task JsonDecode_FailsAsTheVirtualMachineNamingWhere(string text)
    {
        string source = DecodeRecords + "export fun main() {\n    print(\"before\");\n    print(show(json.decode<Order>(" +
            "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"" + ")));\n}\n";
        VmRun vm = RunVmPrints(source);
        Assert.NotNull(vm.Error);
        NodeRun js = await RunJsMain(Compile(source));
        Assert.Equal(vm.Output, js.Output);
        // Text that is not JSON at all is json.parse's FLET3303, worded by each runtime's reader (System.Text.Json on
        // the virtual machine); the decoder's own messages are the same everywhere.
        if (vm.Error!.Code == "FLET3303")
            Assert.StartsWith("FLET3303: Not JSON: ", js.Error);
        else
            Assert.Equal(vm.Error.Code + ": " + vm.Error.Message, js.Error.TrimEnd('\n', '\r'));
    }

    [Fact]
    public void JsonDecode_RefusesTypesItCannotRead()
    {
        foreach ((string type, string code) in (ReadOnlySpan<(string, string)>)[
                     ("Set<Int>", "FLET3306"), ("Any", "FLET3306"), ("Pair<Int>", "FLET3306"), ("Map<Int, Int>", "FLET3306")])
        {
            FletCompilationResult result = FletCompilation.Create(
                "include std.json as json;\nrecord Pair<T> { a: T }\nexport fun main() { print(json.decode<" + type + ">(\"1\")); }\n")
                .Compile(new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
                    .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule()).Build());
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
        }
    }

    /// <summary>
    /// json.encode&lt;T&gt;'s program (a copy of Froglet.Tests' <c>JsonEncodeTests.Program</c>, which pins what the
    /// virtual machine answers and runs it on the IL tier and the C library), without its <c>main</c>.
    /// </summary>
    private const string EncodeProgram = """
        include std.json as json;

        record Spark { values: List<Float?>, label: String? }
        record Row { name: String, count: Int, ok: Bool, ratio: Float, sparks: List<Spark>, tags: Map<String, String>, raw: Json?, next: Row? }
        record Nest { inner: Nest? }
        record Node { name: String, children: List<Node> }

        fun same(a: String, b: String): String {
            if (a == b) { return "same"; }
            return "differs: " + a + " / " + b;
        }

        fun nextName(r: Row): String {
            const n = r.next;
            if (n == null) { return "-"; }
            const known: Row = n;
            return known.name;
        }

        fun power(halvings: Int): Float {
            var x = 1.0;
            var i = 0;
            while (i < halvings) { x = x / 2.0; i += 1; }
            return x;
        }

        export fun nest(levels: Int): String {
            var n: Nest? = null;
            var i = 0;
            while (i < levels) { n = Nest(inner: n); i += 1; }
            const text = json.encode<Nest?>(n);
            return str(text.length) + " " + same(text, json.encode<Nest?>(json.decode<Nest?>(text)));
        }

        export fun cycle(): String {
            const none: List<Node> = [];
            const kids: List<Node> = [];
            const a = Node(name: "a", children: kids);
            a.children.add(Node(name: "b", children: none));
            a.children.add(a);
            return json.encode<Node>(a);
        }

        export fun report(): String {
            var out: List<String> = [];
            var huge = 1.0;
            var k = 0;
            while (k < 400) { huge = huge * 10.0; k += 1; }
            const nan = huge - huge;
            const odd = json.decode<String>("\"tab\\tnew\\nline \\\\ \\\"q\\\" \\u0001\\u001f \\u00e9\\ud83d\\ude00 \\u2028\"");
            var tags: Map<String, String> = {};
            tags["z"] = odd;
            tags["a"] = "plain";
            tags[odd] = "key";
            const noSparks: List<Spark> = [];
            const noTags: Map<String, String> = {};
            const inner = Row(name: "inner", count: -5, ok: false, ratio: 0.1, sparks: noSparks, tags: noTags, raw: null, next: null);
            const values: List<Float?> = [1.5, null, 0.1, -0.0, huge, -huge, nan, 100000000000000000000.0, 0.00001, 123456789.125];
            const noValues: List<Float?> = [];
            const sparks: List<Spark> = [Spark(values: values, label: null), Spark(values: noValues, label: "s")];
            const row = Row(name: "row", count: 9223372036854775807, ok: true, ratio: 2.0, sparks: sparks, tags: tags,
                raw: json.parse(" [1, 2.50, -12.5e1, 9007199254740993, 1e400, {\"k\": null, \"k\": true, \"e\": {}}, \"\\u00e9\", false] "),
                next: inner);
            const text = json.encode<Row>(row);
            out.add(text);
            out.add(same(text, json.encode(row)));
            const back = json.decode<Row>(text);
            out.add(same(text, json.encode<Row>(back)));
            out.add(str(back.count) + " " + str(back.ratio) + " " + back.tags[odd] + " " + nextName(back) + " " +
                str(back.sparks[0].values.length));
            out.add(json.encode<Int>(-5) + " " + json.encode(42) + " " + json.encode<Float>(2.0) + " " + json.encode(-0.0) +
                " " + json.encode<Float>(nan) + " " + json.encode<Float>(huge));
            out.add(json.encode<Bool>(true) + " " + json.encode(false) + " " + json.encode<String?>(null) + " " +
                json.encode<Int?>(7));
            const optionals: List<Float?> = [null, 1.25];
            const ints: List<Int> = [];
            const counts: Map<String, Int> = {};
            out.add(json.encode<List<Float?>>(optionals) + " " + json.encode<List<Int>>(ints) + " " +
                json.encode<Map<String, Int>>(counts));
            const one: List<Int> = [1, 2];
            const three: List<Int> = [3];
            const nested: List<List<Int>> = [one, ints, three];
            const holes: List<Int?> = [null, 1];
            var byName: Map<String, List<Int?>> = {};
            byName["x"] = holes;
            out.add(json.encode<List<List<Int>>>(nested) + " " + json.encode<Map<String, List<Int?>>>(byName));
            out.add(json.encode(odd));
            out.add(json.encode(json.parse("{\"b\": [true, null, 1e400, \"x\"], \"a\": {}, \"b\": 0.5}")));
            out.add(json.encode<Json>(json.parse("  \"s\"  ")) + " " + json.encode<Json?>(null));
            const small = power(25);
            const tiny = power(958);
            const powers: List<Float> = [small, -small, tiny, -tiny, power(1074), power(1022)];
            out.add(json.encode<List<Float>>(powers));
            var mismatches = 0;
            var x: Float = 0.1;
            var i = 0;
            while (i < 2000) {
                x = x * 1.37 + 0.0001;
                if (x > 1000000000000.0) { x = x / 3333333333333.7; }
                const y: Float = 0.0 - x / (i + 1);
                if (json.decode<Float>(json.encode(x)) != x) { mismatches += 1; }
                if (json.decode<Float>(json.encode(y)) != y) { mismatches += 1; }
                i += 1;
            }
            for (p in [25, 958, 1074, 1022, 1000, 3]) {
                if (json.decode<Float>(json.encode(power(p))) != power(p)) { mismatches += 1; }
                if (json.decode<Float>(json.encode(0.0 - power(p))) != 0.0 - power(p)) { mismatches += 1; }
            }
            out.add("float mismatches " + str(mismatches));
            const canonical = "{\"name\":\"n\",\"count\":1,\"ok\":false,\"ratio\":1E+20,\"sparks\":[{\"values\":[null,0.5],\"label\":null}],\"tags\":{\"k\":\"v\"},\"raw\":{\"a\":[1,2]},\"next\":null}";
            out.add(same(canonical, json.encode(json.decode<Row>(canonical))));
            out.add(nest(255));
            var joined = "";
            for (line in out) { joined = joined + line + "\n"; }
            return joined;
        }

        """;

    /// <summary>
    /// json.encode&lt;T&gt; writes records, optional fields, lists of optional Floats, maps in their order, Json as it
    /// is, escaped Strings, NaN and the infinities as null, Floats that read back, the same text on both runtimes.
    /// </summary>
    [Fact]
    public async Task JsonEncode_WritesAsTheVirtualMachine() =>
        await AssertSamePrints(EncodeProgram + "export fun main() {\n    print(report());\n}\n");

    /// <summary>Past 256 levels, a cycle included, both runtimes fail with the same FLET2010.</summary>
    [Theory]
    [InlineData("nest(256)")]
    [InlineData("cycle()")]
    public async Task JsonEncode_FailsPastTheDepthBoundAsTheVirtualMachine(string call)
    {
        string source = EncodeProgram + "export fun main() {\n    print(nest(255));\n    print(" + call + ");\n}\n";
        VmRun vm = RunVmPrints(source);
        Assert.Equal("FLET2010", vm.Error?.Code);
        Assert.Equal("json.encode: the value is nested deeper than 256 levels.", vm.Error!.Message);
        NodeRun js = await RunJsMain(Compile(source));
        Assert.Equal("2554 same\n", vm.Output);
        Assert.Equal(vm.Output, js.Output);
        Assert.Equal(vm.Error.Code + ": " + vm.Error.Message, js.Error.TrimEnd('\n', '\r'));
    }

    [Fact]
    public async Task Json_ReadsAsTheNativeRuntimeDoes() => await AssertSamePrintsJs(
        """
        include std.json as json;
        export fun main() {
            const v = json.parse("{\"b\": 1, \"a\": [true, null, \"x\\u00e9\\ud83d\\ude00\", -12.5e1, 9007199254740993], \"b\": 2, \"10\": {}}");
            print(v.keys(), v.get("b").int, v.get("a").length, v.has("c"), v.get("c") == null);
            for (item in v.get("a").items()) {
                print(item.text, item.int, item.bool, item.isNull, item.isString, item.isNumber, item.length);
            }
            print(json.quote("a\"b\\c\n"), v.get("10").isObject, v.get("10").length, v.at(0) == null);
        }
        """,
        """
        [b, a, 10] 2 5 false true
        true 0 true false false false 0
        null 0 false true false false 0
        xé😀 0 false false true false 4
        -12.5e1 -125 false false false true 0
        9007199254740993 9007199254740993 false false false true 0
        "a\"b\\c\n" true 0 true

        """);

    // json.tryParse on the web answers as the virtual machine and the C backend do (CLibraryTests): null where parse
    // fails with FLET3303, the document otherwise; parse given the same text still fails.
    [Fact]
    public async Task Json_TryParseAnswersNullWhereParseFails() => await AssertSamePrintsJs(
        """
        include std.json as json;
        fun tries(text: String): Int {
            const value = json.tryParse(text);
            if (value == null) { return -1; }
            const read: Json = value;
            return read.length;
        }
        export fun main() {
            for (text in ["[1,2,3]", "", "not json", "[1 2]", "{\"a\": 1} x", "null"]) { print(tries(text)); }
            var deep = "0";
            var index = 0;
            while (index < 257) {
                deep = "[" + deep + "]";
                index += 1;
            }
            print(tries(deep));
            print(json.tryParse("[1,") == null);
            print(json.parse("[1,2]").length);
        }
        """,
        """
        3
        -1
        -1
        -1
        -1
        0
        -1
        true
        2

        """);

    private static async Task AssertSamePrintsJs(string source, string expected)
    {
        NodeRun js = await RunJsMain(Compile(source));
        Assert.True(js.ExitCode == 0, js.Error);
        Assert.Equal(expected.ReplaceLineEndings("\n"), js.Output.ReplaceLineEndings("\n"));
    }

    // ───────────────────────────── harness ─────────────────────────────

    // ───────────────────────────── std.trace: the performance timeline ─────────────────────────────

    private const string TraceLogic = """
        include std.trace as trace;

        export fun main(): String {
            trace.mark("start");
            trace.mark("loaded", "42 rows");
            var total = 0;
            trace.measure("sum", fun() {
                for (i in 0..4) { total += i; }
                trace.measure("inner", fun() {
                    if (total > 0) { return; }
                    total = -1;
                });
            });
            return str(total) + " " + str(trace.report("why"));
        }

        export fun fails(index: Int): Int {
            var found = 0;
            trace.measure("fails", fun() {
                var items: List<Int> = [1];
                found = items[index];
            });
            return found;
        }
        """;

    /// <summary>
    /// trace.mark is <c>performance.mark(name, { detail })</c>, trace.measure a mark and a <c>performance.measure</c>
    /// from its start to its end, reached on every way out of the block (an early return, a failure), nested in order;
    /// trace.report answers false (a page has no black box). Recorded through a stand-in performance whose clock ticks
    /// once per read, so the order and the bounds are exact.
    /// </summary>
    [Fact]
    public async Task Trace_MarksAndMeasuresInThePerformanceTimeline()
    {
        string js = Compile(TraceLogic);
        Assert.Contains("const $tr=", js);
        NodeRun run = await RunModule(js, """
            const log=[];let clock=0;
            Object.defineProperty(globalThis,"performance",{configurable:true,value:{
              now(){return ++clock},
              mark(n,o){log.push("mark "+n+(o?" |"+o.detail:""))},
              measure(n,o){log.push("measure "+n+" "+o.start+"-"+o.end)}}});
            log.push("main "+m.main());
            try{m.fails(5)}catch(e){log.push("error "+e.code)}
            log.push("fails "+m.fails(0));
            process.stdout.write(log.join("\n"));
            """);
        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal("""
            mark start |
            mark loaded |42 rows
            mark sum
            mark inner
            measure inner 2-3
            measure sum 1-4
            main 6 false
            mark fails
            measure fails 5-6
            error FLET2501
            mark fails
            measure fails 7-8
            fails 1
            """.ReplaceLineEndings("\n"), run.Output.ReplaceLineEndings("\n"));
    }

    /// <summary>A page never throws because of tracing: without performance, or with one whose calls all throw.</summary>
    [Fact]
    public async Task Trace_NeverThrowsWhateverThePerformanceObject()
    {
        string js = Compile(TraceLogic);
        NodeRun run = await RunModule(js, """
            const out=[];
            const each=()=>{try{out.push(m.main())}catch(e){out.push("threw "+e)}};
            Object.defineProperty(globalThis,"performance",{configurable:true,value:undefined});
            each();
            Object.defineProperty(globalThis,"performance",{configurable:true,value:{
              now(){throw new Error("now")},mark(){throw new Error("mark")},measure(){throw new Error("measure")}}});
            each();
            Object.defineProperty(globalThis,"performance",{configurable:true,get(){throw new Error("getter")}});
            each();
            Object.defineProperty(globalThis,"performance",{configurable:true,value:{mark:1}});
            each();
            process.stdout.write(out.join("\n"));
            """);
        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal("6 false\n6 false\n6 false\n6 false", run.Output.ReplaceLineEndings("\n"));
    }

    /// <summary>Node's own performance timeline takes the marks and the measures, with the mark's detail.</summary>
    [Fact]
    public async Task Trace_ReachesTheRealPerformanceTimeline()
    {
        NodeRun run = await RunModule(Compile(TraceLogic), """
            m.main();
            const marks=performance.getEntriesByType("mark").map(e=>e.name+(e.detail?"|"+e.detail:"")).sort();
            const measures=performance.getEntriesByType("measure").map(e=>e.name).sort();
            process.stdout.write(marks.join(",")+" / "+measures.join(","));
            """);
        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal("inner,loaded|42 rows,start,sum / inner,sum", run.Output);
    }

    /// <summary>
    /// trace.plot is a mark whose detail is the value, trace.frame a mark named "frame" or by its own name; neither
    /// throws without a performance object.
    /// </summary>
    [Fact]
    public async Task Trace_PlotsAndFramesAreMarks()
    {
        string js = Compile("""
            include std.trace as trace;

            export fun main(): Int {
                trace.plot("speed", 2.5);
                trace.plot("count", 3);
                trace.frame();
                trace.frame("physics");
                return 1;
            }
            """);
        NodeRun run = await RunModule(js, """
            const log=[];
            Object.defineProperty(globalThis,"performance",{configurable:true,value:{
              mark(n,o){log.push("mark "+n+(o?" |"+o.detail:""))}}});
            log.push("main "+m.main());
            Object.defineProperty(globalThis,"performance",{configurable:true,value:undefined});
            log.push("main "+m.main());
            process.stdout.write(log.join("\n"));
            """);
        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal("mark speed |2.5\nmark count |3\nmark frame\nmark physics\nmain 1\nmain 1", run.Output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Trace_IsLinkedOnlyWhenTheLogicTraces()
    {
        Assert.DoesNotContain("$tr", Compile(File.ReadAllText(Path.Combine(WEB, "counter", "logic.flet"))));
        // The web build keeps measure's native: no compiler-written function, no defer (which it refuses).
        Assert.DoesNotContain("__trace_measure", Compile(TraceLogic));
    }

    private static string Compile(string source)
    {
        FletWebCompilationResult result = FletWebCompiler.CompileSource(source);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        return result.JavaScript!;
    }

    private static async Task AssertSamePrints(string source, string? expectedError = null)
    {
        VmRun vm = RunVmPrints(source);
        Assert.Equal(expectedError, vm.Error?.Code);
        NodeRun js = await RunJsMain(Compile(source));
        Assert.Equal(vm.Output, js.Output);
        if (expectedError is null)
            Assert.True(js.ExitCode == 0, js.Error);
        else
            Assert.StartsWith(expectedError + ":", js.Error);
    }

    private static VmRun RunVmPrints(string source)
    {
        using StringWriter output = new() { NewLine = "\n" };
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule()).Build();
        FletCompilationResult compiled = FletCompilation.Create(source).Compile(host);
        Assert.True(compiled.IsSuccess, string.Join("\n", compiled.Diagnostics));
        using FletVirtualMachine vm = new(compiled.Module!, host);
        FletExecutionResult execution = vm.Execute();
        if (execution.IsSuccess)
            execution = vm.InvokeFunction("main");
        return new(output.ToString(), execution.Error);
    }

    private static List<string> RunVmCalls(string source, IEnumerable<(string Function, object[] Arguments)> calls)
    {
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        FletCompilationResult compiled = FletCompilation.Create(source).Compile(host);
        Assert.True(compiled.IsSuccess, string.Join("\n", compiled.Diagnostics));
        using FletVirtualMachine vm = new(compiled.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        List<string> results = [];
        foreach ((string function, object[] arguments) in calls)
        {
            FletValue[] values = arguments.Select(argument => argument switch
            {
                long number => FletValue.FromInteger(number),
                string text => FletValue.FromString(text),
                _ => throw new ArgumentException("An argument is an Int (long) or a String.")
            }).ToArray();
            FletExecutionResult result = vm.InvokeFunction(function, values);
            results.Add(result.IsSuccess ? result.Value.AsString() : "error " + result.Error!.Code);
        }
        return results;
    }

    private static async Task<List<string>> RunJsCalls(string module, IEnumerable<(string Function, object[] Arguments)> calls)
    {
        StringBuilder script = new();
        script.Append("const out=[];const call=(f,...a)=>{try{out.push(String(m[f](...a)))}catch(e){out.push(\"error \"+e.code)}};\n");
        foreach ((string function, object[] arguments) in calls)
        {
            script.Append("call(").Append(JsonSerializer.Serialize(function));
            foreach (object argument in arguments)
                script.Append(',').Append(JsonSerializer.Serialize(argument));
            script.Append(");\n");
        }
        script.Append("process.stdout.write(JSON.stringify(out));\n");
        NodeRun run = await RunModule(module, script.ToString());
        Assert.True(run.ExitCode == 0, run.Error);
        return JsonSerializer.Deserialize<List<string>>(run.Output)!;
    }

    private static Task<NodeRun> RunJsMain(string module) => RunModule(module,
        """
        try { m.main(); } catch (e) {
            process.stderr.write((typeof e?.code === "string" ? e.message : "Uncoded JavaScript error: " + e) + "\n");
            process.exitCode = 1;
        }
        """);

    /// <summary>The module written to a file and imported as <c>m</c> by <paramref name="script"/>.</summary>
    private static async Task<NodeRun> RunModule(string module, string script)
    {
        string folder = Directory.CreateTempSubdirectory("froglet-web-").FullName;
        try
        {
            string path = Path.Combine(folder, "module.mjs");
            await File.WriteAllTextAsync(path, module, new UTF8Encoding(false));
            string harness = $"import * as m from {JsonSerializer.Serialize(new Uri(path).AbsoluteUri)};\n" + script;
            return await RunNode(["--input-type=module", "-"], harness);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task<NodeRun> RunNode(IEnumerable<string> arguments, string? input)
    {
        ProcessStartInfo start = new("node")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        start.Environment.Remove("NODE_OPTIONS");
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Node.js.");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException("The web build's tests require Node.js (node on PATH).", exception);
        }
        using (process)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
            Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                if (input is not null)
                    await process.StandardInput.WriteAsync(input.AsMemory(), timeout.Token);
                process.StandardInput.Close();
                await process.WaitForExitAsync(timeout.Token);
                return new(await stdout, await stderr, process.ExitCode);
            }
            finally
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
        }
    }

    private sealed record VmRun(string Output, FletRuntimeError? Error);

    private sealed record NodeRun(string Output, string Error, int ExitCode);
}
