using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The codec abstraction the networking layer uses: <c>"Json"</c> (the HTTP module's JSON and its typed
/// inverse), <c>"Binary"</c> (Apache Fory XLang) and <c>"Raw"</c>, behind one interface, on the VM and on IL.
/// </summary>
public sealed class CodecTests
{
    private static IReadOnlyList<string> Run(string source) => ForyTestRunner.Lines(ForyTestRunner.RunBoth(source));

    [Fact]
    public void EveryCodec_RoundTripsTheSameValue()
    {
        IReadOnlyList<string> lines = Run("""
            record Point { x: Float, y: Float }
            enum Shape { Dot, Circle(Float), Rect(Float, Float) }
            enum Color { Red, Green }
            record Scene { name: String, points: List<Point>, shapes: List<Shape>, color: Color, note: String?, counts: Map<String, Int> }
            Map<String, Int> counts = { frogs: 3 };
            Scene scene = Scene(name: "pond", points: [Point(x: 1.0, y: 2.5)],
                shapes: [Shape.Dot, Shape.Circle(1.5), Shape.Rect(2.0, 3.0)], color: Color.Green, note: null, counts: counts);
            for (name in ["Json", "Binary"]) {
                List<UInt8> bytes = codec.toBytes(name, scene);
                print(name, codec.contentType(name), codec.fromBytes<Scene>(name, bytes));
            }
            List<UInt8> json = codec.toBytes("Json", scene);
            print(codec.fromBytes<String>("Raw", json));
            List<UInt8> raw = codec.toBytes("Raw", "frog");
            print(raw, codec.fromBytes<String>("Raw", raw), codec.fromBytes<List<UInt8>>("Raw", raw));
            """);
        Assert.Equal("Json application/json Ok(Scene(pond, [Point(1, 2.5)], [Dot, Circle(1.5), Rect(2, 3)], Green, null, {frogs: 3}))",
            lines[0]);
        Assert.Equal("Binary application/vnd.apache.fory.xlang Ok(Scene(pond, [Point(1, 2.5)], [Dot, Circle(1.5), Rect(2, 3)], Green, null, {frogs: 3}))",
            lines[1]);
        // The HTTP module's JSON, with payload variants externally tagged.
        Assert.Equal("""Ok({"name":"pond","points":[{"x":1,"y":2.5}],"shapes":["Dot",{"Circle":1.5},{"Rect":[2,3]}],"color":"Green","note":null,"counts":{"frogs":3}})""",
            lines[2]);
        Assert.Equal("[102, 114, 111, 103] Ok(frog) Ok([102, 114, 111, 103])", lines[3]);
    }

    [Fact]
    public void JsonDecoding_IsTypedAndSaysWhatIsWrong()
    {
        IReadOnlyList<string> lines = Run("""
            record Point { x: Float, y: Int32 }
            fun show(result: Result<Point, Error>): String {
                return match (result) { Ok(point) => "ok ${point}", Err(error) => "${error.code} ${error.message}" };
            }
            print(show(codec.fromBytes<Point>("Json", codec.toBytes("Raw", "{\"x\": 1.5, \"y\": 2}"))));
            print(show(codec.fromBytes<Point>("Json", codec.toBytes("Raw", "{\"x\": 1.5}"))));
            print(show(codec.fromBytes<Point>("Json", codec.toBytes("Raw", "{\"x\": \"a\", \"y\": 2}"))));
            print(show(codec.fromBytes<Point>("Json", codec.toBytes("Raw", "{\"x\": 1, \"y\": 3000000000}"))));
            print(show(codec.fromBytes<Point>("Json", codec.toBytes("Raw", "{\"x\": 1, "))));
            print(codec.fromBytes<Any>("Json", codec.toBytes("Raw", "{\"a\": [1, 2.5, \"s\", null, true], \"b\": {}}")));
            """);
        Assert.Equal("ok Point(1.5, 2)", lines[0]);
        Assert.Equal("FLET3302 JSON at $: Point needs the property \"y\".", lines[1]);
        Assert.Equal("FLET3302 JSON at $.x: expected a number for Float.", lines[2]);
        Assert.Equal("FLET3302 JSON at $.y: 3000000000 does not fit in Int32.", lines[3]);
        Assert.StartsWith("FLET3302 Invalid JSON:", lines[4]);
        Assert.Equal("Ok({a: [1, 2.5, s, null, true], b: {}})", lines[5]);
    }

    [Fact]
    public void RawCodec_HoldsBytesAndUtf8Only()
    {
        IReadOnlyList<string> lines = Run("""
            List<UInt8> invalid = [255, 254];
            print(codec.fromBytes<String>("Raw", invalid));
            """);
        Assert.StartsWith("Err(", lines[0]);
        Assert.Contains("not valid UTF-8", lines[0]);
    }

    [Fact]
    public void AnUnknownCodec_IsARuntimeError()
    {
        StringWriter output = new();
        Froglet.Hosting.FletHost host = ForyTestRunner.CreateHost(output);
        Froglet.Compilation.FletCompilationResult compilation = Froglet.Compilation.FletCompilation.Create("""
            print(codec.toBytes("Xml", 1));
            """).Compile(host);
        Assert.True(compilation.IsSuccess);
        Froglet.Runtime.FletExecutionResult result = new Froglet.Runtime.FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.False(result.IsSuccess);
        Assert.Equal("FLET3303", result.Error!.Code);
        Assert.Contains("\"Json\", \"Binary\", \"Raw\"", result.Error.Message);
    }

    [Fact]
    public void BinaryCodec_SharesTheWireNamesForySets()
    {
        IReadOnlyList<string> lines = Run("""
            record Point { x: Int, y: Int }
            fory.registerId<Point>(42);
            print(codec.toBytes("Binary", Point(x: 1, y: 2)), fory.encode(Point(x: 1, y: 2)));
            """);
        Assert.Equal("[1, 255, 27, 42, 2, 4] [1, 255, 27, 42, 2, 4]", lines[0]);
    }
}
