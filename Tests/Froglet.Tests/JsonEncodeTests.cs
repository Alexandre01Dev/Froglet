using System.Text.Json;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>json.encode&lt;T&gt;(value)</c> (std.json, FletJsonEncodeSynthesis): typed values written as JSON text that
/// <c>json.decode&lt;T&gt;</c> reads back and a JSON reader accepts, the same on the virtual machine and the typed IL
/// tier. The C library runs the same program in <c>CLibraryTests.JsonEncodeWritesAsTheVirtualMachine</c>, the web build
/// in <c>JsonEncode_WritesAsTheVirtualMachine</c> (Froglet.Js.Tests, which holds a copy of <see cref="Program"/>).
/// </summary>
public sealed class JsonEncodeTests
{
    /// <summary>
    /// Records with optional fields, lists of optional Floats, maps in their order, Json passed through, Strings with
    /// escapes, NaN and the infinities, the two powers of two "G" writes short, round trips both ways, the depth bound
    /// and a cycle.
    /// </summary>
    internal const string Program = """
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

        export fun main() {
            print(report());
        }
        """;

    /// <summary>What <see cref="Program"/>'s <c>report</c> answers (U+2028 written as <c>{LS}</c>).</summary>
    internal static readonly string Report = """
        {"name":"row","count":9223372036854775807,"ok":true,"ratio":2,"sparks":[{"values":[1.5,null,0.1,-0,null,null,null,1E+20,1E-05,123456789.125],"label":null},{"values":[],"label":"s"}],"tags":{"z":"tab\tnew\nline \\ \"q\" \u0001\u001f é😀 {LS}","a":"plain","tab\tnew\nline \\ \"q\" \u0001\u001f é😀 {LS}":"key"},"raw":[1,2.50,-12.5e1,9007199254740993,1e400,{"k":true,"e":{}},"é",false],"next":{"name":"inner","count":-5,"ok":false,"ratio":0.1,"sparks":[],"tags":{},"raw":null,"next":null}}
        same
        same
        9223372036854775807 2 key inner 10
        -5 42 2 -0 null null
        true false null 7
        [null,1.25] [] {}
        [[1,2],[],[3]] {"x":[null,1]}
        "tab\tnew\nline \\ \"q\" \u0001\u001f é😀 {LS}"
        {"b":0.5,"a":{}}
        "s" null
        [2.9802322387695312E-08,-2.9802322387695312E-08,4.1045368012983762E-289,-4.1045368012983762E-289,5E-324,2.2250738585072014E-308]
        float mismatches 0
        same
        2554 same

        """.ReplaceLineEndings("\n").Replace("{LS}", "\u2028", StringComparison.Ordinal);

    internal const string DeepMessage = "json.encode: the value is nested deeper than 256 levels.";

    private static FletHost Host() => new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
        .Build();

    private static FletCompilationResult CompileProgram(FletHost host, string source = Program)
    {
        FletCompilationResult compilation = FletCompilation.Create(source, "encode.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        return compilation;
    }

    [Fact]
    public void EncodeWritesJsonThatReadsBackOnTheVirtualMachine()
    {
        FletHost host = Host();
        using FletVirtualMachine vm = new(CompileProgram(host).Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        FletExecutionResult report = vm.InvokeFunction("report");
        Assert.True(report.IsSuccess, report.Error?.ToString());
        string text = report.Value.AsString();
        Assert.Equal(Report, text);

        // Every line written by encode alone is JSON to a strict reader (RFC 8259: no NaN, no Infinity).
        string[] lines = text.Split('\n');
        foreach (int index in (int[])[0, 8, 9, 11])
            using (JsonDocument.Parse(lines[index])) { }
        foreach (string part in lines[4].Split(' ').Concat(lines[5].Split(' ')).Concat(lines[6].Split(' ')))
            using (JsonDocument.Parse(part)) { }
        using JsonDocument row = JsonDocument.Parse(lines[0]);
        Assert.Equal("tab\tnew\nline \\ \"q\" \u0001\u001f é😀 \u2028", row.RootElement.GetProperty("tags").GetProperty("z").GetString());

        FletExecutionResult deep = vm.InvokeFunction("nest", [FletValue.FromInteger(256)]);
        Assert.Equal("FLET2010", deep.Error?.Code);
        Assert.Equal(DeepMessage, deep.Error?.Message);
        FletExecutionResult cycle = vm.InvokeFunction("cycle");
        Assert.Equal("FLET2010", cycle.Error?.Code);
        Assert.Equal(DeepMessage, cycle.Error?.Message);
    }

    [Theory]
    [InlineData("report", -1)]
    [InlineData("nest", 255)]
    [InlineData("nest", 256)]
    [InlineData("cycle", -1)]
    public void EncodeOnTheTypedIlTierWritesAsTheVirtualMachine(string function, long argument)
    {
        FletValue[] arguments = argument < 0 ? [] : [FletValue.FromInteger(argument)];
        FletHost vmHost = Host();
        using FletVirtualMachine vm = new(CompileProgram(vmHost).Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);
        FletExecutionResult expected = vm.InvokeFunction(function, arguments);

        FletHost ilHost = Host();
        FletIlModuleCompilationResult il = new FletIlCompiler(CompileProgram(ilHost).Module!, ilHost).CompileModule(function);
        Assert.True(il.IsSuccess, il.FailureReason);
        using FletIlCompiledModule module = il.Module!;
        module.Initialize();
        FletExecutionResult actual = module.InvokeFunction(function, arguments);

        Assert.Equal(expected.IsSuccess, actual.IsSuccess);
        if (expected.IsSuccess)
        {
            Assert.Equal(expected.Value.AsString(), actual.Value.AsString());
        }
        else
        {
            Assert.Equal(expected.Error!.Code, actual.Error?.Code);
            Assert.Equal(expected.Error.Message, actual.Error?.Message);
        }
    }

    [Theory]
    [InlineData("json.encode<Set<Int>>(s)")]
    [InlineData("json.encode<Any>(1)")]
    [InlineData("json.encode<Pair<Int>>(p)")]
    [InlineData("json.encode<Map<Int, Int>>(m)")]
    [InlineData("json.encode<Shape>(Shape(f: fun() { }))")]
    [InlineData("json.encode(xs)")]
    [InlineData("json.encode(maybe)")]
    public void EncodeRefusesTypesItCannotWrite(string call)
    {
        string source = """
            include std.json as json;
            record Pair<T> { a: T }
            record Shape { f: fun(): Void }
            record Point { x: Int }
            export fun main() {
                const s: Set<Int> = Set();
                const p = Pair<Int>(a: 1);
                const m: Map<Int, Int> = {};
                const xs: List<Point> = [];
                const maybe: Point? = null;
                print(CALL);
            }
            """.Replace("CALL", call, StringComparison.Ordinal);
        FletCompilationResult result = FletCompilation.Create(source).Compile(Host());
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET3306");
    }

    [Fact]
    public void EncodeChecksTheValueAgainstTheTypeWritten()
    {
        FletCompilationResult result = FletCompilation.Create("""
            include std.json as json;
            record Point { x: Int }
            export fun main() { print(json.encode<Point>("not a point")); }
            """).Compile(Host());
        Assert.False(result.IsSuccess);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Code == "FLET3306");
    }
}
