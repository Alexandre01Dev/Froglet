using Froglet.ProjectSystem;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>fory.encode</c> and <c>fory.decode&lt;T&gt;</c> from Froglet programs, every program run on the virtual
/// machine and on typed IL (which must not fall back) with identical output.
/// </summary>
public sealed class ForyRoundTripTests
{
    private static IReadOnlyList<string> Run(string source) => ForyTestRunner.Lines(ForyTestRunner.RunBoth(source));

    [Fact]
    public void EveryScalarType_RoundTripsAtItsLimits()
    {
        IReadOnlyList<string> lines = Run("""
            Bool flag = true;
            Int8 i8 = -128;
            Int16 i16 = -32768;
            Int32 i32 = -2147483648;
            Int i64 = 9223372036854775807;
            Int lowest = -9223372036854775807 - 1;
            UInt8 u8 = 255;
            UInt16 u16 = 65535;
            UInt32 u32 = 4294967295;
            UInt64 u64 = 9223372036854775807;
            Float32 f32 = 1.5;
            Float f64 = -0.1;
            String text = "frog 🐸 é";
            String empty = "";
            print(fory.decode<Bool>(fory.encode(flag)));
            print(fory.decode<Int8>(fory.encode(i8)), fory.decode<Int16>(fory.encode(i16)));
            print(fory.decode<Int32>(fory.encode(i32)), fory.decode<Int>(fory.encode(i64)));
            print(fory.decode<Int>(fory.encode(lowest)));
            print(fory.decode<UInt8>(fory.encode(u8)), fory.decode<UInt16>(fory.encode(u16)));
            print(fory.decode<UInt32>(fory.encode(u32)), fory.decode<UInt64>(fory.encode(u64)));
            print(fory.decode<Float32>(fory.encode(f32)), fory.decode<Float>(fory.encode(f64)));
            print(fory.decode<String>(fory.encode(text)), fory.decode<String>(fory.encode(empty)));
            """);
        Assert.Equal(
        [
            "Ok(true)",
            "Ok(-128) Ok(-32768)",
            "Ok(-2147483648) Ok(9223372036854775807)",
            "Ok(-9223372036854775808)",
            "Ok(255) Ok(65535)",
            "Ok(4294967295) Ok(9223372036854775807)",
            "Ok(1.5) Ok(-0.1)",
            "Ok(frog 🐸 é) Ok()"
        ], lines);
    }

    // The root of a message is the header byte, NOT_NULL_VALUE_FLAG, the type id, then the data: an Int32 is a
    // VARINT32 (id 5) of ZigZag 0xFFFFFFFF, an Int a VARINT64 (id 7), a Float a FLOAT64 (id 20), a String
    // STRING (id 21) with its UTF-8 header.
    [Fact]
    public void ScalarMessages_AreTheSpecificationsBytes()
    {
        IReadOnlyList<string> lines = Run("""
            Int32 small = -2147483648;
            print(fory.encode(small));
            print(fory.encode(300));
            print(fory.encode(1.5));
            print(fory.encode("abc"));
            print(fory.encode(true));
            UInt16 port = 8080;
            print(fory.encode(port));
            """);
        Assert.Equal(
        [
            "[1, 255, 5, 255, 255, 255, 255, 15]",
            "[1, 255, 7, 216, 4]",
            "[1, 255, 20, 0, 0, 0, 0, 0, 0, 248, 63]",
            "[1, 255, 21, 14, 97, 98, 99]",
            "[1, 255, 1, 1]",
            "[1, 255, 10, 144, 31]"
        ], lines);
    }

    [Fact]
    public void Duration_IsSecondsThenNanoseconds()
    {
        IReadOnlyList<string> lines = Run("""
            Duration wait = 1500ms;
            List<UInt8> bytes = fory.encode(wait);
            print(bytes);
            print(fory.decode<Duration>(bytes));
            """);
        // DURATION (37): varint64 seconds ZigZag(1) = 2, int32 nanoseconds 500 000 000 = 0x1DCD6500.
        Assert.Equal("[1, 255, 37, 2, 0, 101, 205, 29]", lines[0]);
        Assert.Equal("Ok(1.5)", lines[1]);
    }

    [Fact]
    public void TypedListsOfNumbers_ArePrimitiveArraysCopiedInBulk()
    {
        IReadOnlyList<string> lines = Run("""
            List<Int> ints = [1, -2, 3];
            List<Float> floats = [1.5, -2.0];
            List<Int32> int32s = [7, -7];
            List<Float32> float32s = [0.5];
            List<Bool> flags = [true, false];
            List<UInt8> bytes = [0, 127, 255];
            List<Int16> shorts = [-1];
            print(fory.encode(ints));
            print(fory.encode(floats));
            print(fory.encode(bytes));
            print(fory.decode<List<Int>>(fory.encode(ints)), fory.decode<List<Float>>(fory.encode(floats)));
            print(fory.decode<List<Int32>>(fory.encode(int32s)), fory.decode<List<Float32>>(fory.encode(float32s)));
            print(fory.decode<List<Bool>>(fory.encode(flags)), fory.decode<List<UInt8>>(fory.encode(bytes)));
            print(fory.decode<List<Int16>>(fory.encode(shorts)));
            List<Int> none = [];
            print(fory.encode(none), fory.decode<List<Int>>(fory.encode(none)));
            """);
        // INT64_ARRAY (47): 24 bytes; FLOAT64_ARRAY (56): 16 bytes; BINARY (41): 3 bytes.
        Assert.Equal("[1, 255, 47, 24, 1, 0, 0, 0, 0, 0, 0, 0, 254, 255, 255, 255, 255, 255, 255, 255, 3, 0, 0, 0, 0, 0, 0, 0]",
            lines[0]);
        Assert.Equal("[1, 255, 56, 16, 0, 0, 0, 0, 0, 0, 248, 63, 0, 0, 0, 0, 0, 0, 0, 192]", lines[1]);
        Assert.Equal("[1, 255, 41, 3, 0, 127, 255]", lines[2]);
        Assert.Equal("Ok([1, -2, 3]) Ok([1.5, -2])", lines[3]);
        Assert.Equal("Ok([7, -7]) Ok([0.5])", lines[4]);
        Assert.Equal("Ok([true, false]) Ok([0, 127, 255])", lines[5]);
        Assert.Equal("Ok([-1])", lines[6]);
        Assert.Equal("[1, 255, 47, 0] Ok([])", lines[7]);
    }

    [Fact]
    public void ListsSetsAndMaps_RoundTrip()
    {
        IReadOnlyList<string> lines = Run("""
            List<String> words = ["frog", "toad", ""];
            List<String?> holes = ["a", null, "c"];
            List<Int> hole = [];
            List<List<Int>> grid = [[1, 2], hole, [3]];
            Set<String> pond = Set<String>();
            pond.add("lily");
            pond.add("reed");
            Map<String, Int> ages = { treefrog: 3, bullfrog: 7 };
            Map<Int, String> names = { 1: "one", 2: "two" };
            Map<String, Int?> maybe = { known: 1, unknown: null };
            List<Float> flat = [];
            Map<String, List<Float>> series = { a: [1.0, 2.0], b: flat };
            print(fory.decode<List<String>>(fory.encode(words)));
            print(fory.decode<List<String?>>(fory.encode(holes)));
            print(fory.decode<List<List<Int>>>(fory.encode(grid)));
            print(fory.decode<Set<String>>(fory.encode(pond)));
            print(fory.decode<Map<String, Int>>(fory.encode(ages)));
            print(fory.decode<Map<Int, String>>(fory.encode(names)));
            print(fory.decode<Map<String, Int?>>(fory.encode(maybe)));
            print(fory.decode<Map<String, List<Float>>>(fory.encode(series)));
            Map<String, Int> nothing = {};
            print(fory.encode(nothing), fory.decode<Map<String, Int>>(fory.encode(nothing)));
            """);
        Assert.Equal(
        [
            "Ok([frog, toad, ])",
            "Ok([a, null, c])",
            "Ok([[1, 2], [], [3]])",
            "Ok(Set{lily, reed})",
            "Ok({treefrog: 3, bullfrog: 7})",
            "Ok({1: one, 2: two})",
            "Ok({known: 1, unknown: null})",
            "Ok({a: [1, 2], b: []})",
            "[1, 255, 24, 0] Ok({})"
        ], lines);
    }

    // A root List of Strings: LIST (22), length 2, elements header 0x08 (same type, not declared to the peer),
    // the element type STRING (21) once, then each element's data.
    [Fact]
    public void RootList_WritesItsElementTypeOnce()
    {
        IReadOnlyList<string> lines = Run("""
            List<String> words = ["a", "bc"];
            print(fory.encode(words));
            List<String?> holes = ["a", null];
            print(fory.encode(holes));
            """);
        Assert.Equal("[1, 255, 22, 2, 8, 21, 6, 97, 10, 98, 99]", lines[0]);
        // 0x0A = same type | has null; each element is preceded by NOT_NULL (255) or NULL (253).
        Assert.Equal("[1, 255, 22, 2, 10, 21, 255, 6, 97, 253]", lines[1]);
    }

    [Fact]
    public void Records_RoundTripWithNestedValuesNullsAndAny()
    {
        IReadOnlyList<string> lines = Run("""
            fun failed<T>(result: Result<T, Error>): Bool { return match (result) { Ok(value) => false, Err(error) => true }; }
            record Point { x: Float, y: Float }
            record Frog { name: String, sizeCm: Int32, home: Point, nickname: String?, spots: List<Point>, tags: Set<String>, extra: Any }
            Set<String> tags = Set<String>();
            tags.add("green");
            Frog frog = Frog(name: "Kermit", sizeCm: 9, home: Point(x: 1.0, y: 2.5), nickname: null,
                spots: [Point(x: 0.0, y: 0.0), Point(x: -1.0, y: 3.0)], tags: tags, extra: 42);
            Frog other = frog with { nickname: "K", extra: "text" };
            Frog third = frog with { extra: [1, "two", 3.0] };
            print(fory.decode<Frog>(fory.encode(frog)));
            print(fory.decode<Frog>(fory.encode(other)));
            print(fory.decode<Frog>(fory.encode(third)));
            print(failed(fory.decode<Frog>(fory.encode(frog))));
            List<Frog> frogs = [frog, other];
            print(fory.decode<List<Frog>>(fory.encode(frogs)));
            """);
        Assert.Equal("Ok(Frog(Kermit, 9, Point(1, 2.5), null, [Point(0, 0), Point(-1, 3)], Set{green}, 42))", lines[0]);
        Assert.Equal("Ok(Frog(Kermit, 9, Point(1, 2.5), K, [Point(0, 0), Point(-1, 3)], Set{green}, text))", lines[1]);
        Assert.Equal("Ok(Frog(Kermit, 9, Point(1, 2.5), null, [Point(0, 0), Point(-1, 3)], Set{green}, [1, two, 3]))", lines[2]);
        Assert.Equal("false", lines[3]);
        Assert.Equal("Ok([Frog(Kermit, 9, Point(1, 2.5), null, [Point(0, 0), Point(-1, 3)], Set{green}, 42), " +
            "Frog(Kermit, 9, Point(1, 2.5), K, [Point(0, 0), Point(-1, 3)], Set{green}, text)])", lines[4]);
    }

    // A record's message, derived by hand: header 0x01, NOT_NULL 0xFF, NAMED_STRUCT (29), namespace "" (length 0,
    // encoding UTF8), type name "Point" (4 bytes << 1 = 8, FIRST_TO_LOWER_SPECIAL = 3, bytes BD C8 6C C0), then the
    // fields in the specification's order: the two FLOAT64 by name (x, y), then the String.
    [Fact]
    public void RecordMessage_IsTheSpecificationsLayout()
    {
        IReadOnlyList<string> lines = Run("""
            record Point { y: Float, label: String, x: Float }
            print(fory.encode(Point(y: -2.0, label: "frog", x: 1.5)));
            """);
        Assert.Equal("[1, 255, 29, 0, 0, 8, 3, 189, 200, 108, 192, 0, 0, 0, 0, 0, 0, 248, 63, " +
            "0, 0, 0, 0, 0, 0, 0, 192, 18, 102, 114, 111, 103]", lines[0]);
    }

    // Field order: non-nullable primitives first — fixed width before varint, wider before narrower, then type id,
    // then name — then nullable primitives, then everything else by name.
    [Fact]
    public void RecordFields_FollowTheSpecificationsOrder()
    {
        IReadOnlyList<string> lines = Run("""
            record Mixed { name: String, count: Int, ratio: Float, small: Int8, flag: Bool, wide: Int32, maybe: Int?, half: Float32 }
            fory.registerId<Mixed>(7);
            print(fory.encode(Mixed(name: "n", count: 1, ratio: 2.0, small: 3, flag: true, wide: 4, maybe: 5, half: 0.5)));
            """);
        // STRUCT (27) #7; ratio (FLOAT64, 8 bytes), half (FLOAT32, 4), flag (BOOL id 1) then small (INT8 id 2),
        // then the varints count (VARINT64 8) and wide (VARINT32 4); then the nullable maybe (flag + varint);
        // then name.
        Assert.Equal("[1, 255, 27, 7, 0, 0, 0, 0, 0, 0, 0, 64, 0, 0, 0, 63, 1, 3, 2, 8, 255, 10, 6, 110]", lines[0]);
    }

    [Fact]
    public void Enums_RoundTripAsEnumsAndUnions()
    {
        IReadOnlyList<string> lines = Run("""
            enum Color { Red, Green, Blue }
            enum Shape { Dot, Circle(Float), Rect(Float, Float), Labelled(String, Int32?) }
            enum Tree { Leaf(Int), Node(Tree, Tree) }
            record Paint { color: Color, shape: Shape, backup: Color? }
            print(fory.encode(Color.Blue));
            print(fory.decode<Color>(fory.encode(Color.Green)));
            List<Shape> shapes = [Shape.Dot, Shape.Circle(2.5), Shape.Rect(1.0, 3.0), Shape.Labelled("x", null)];
            print(fory.decode<List<Shape>>(fory.encode(shapes)));
            Tree tree = Tree.Node(Tree.Leaf(1), Tree.Node(Tree.Leaf(2), Tree.Leaf(3)));
            print(fory.decode<Tree>(fory.encode(tree)));
            print(fory.decode<Paint>(fory.encode(Paint(color: Color.Red, shape: Shape.Circle(1.0), backup: null))));
            print(fory.decode<Paint>(fory.encode(Paint(color: Color.Red, shape: Shape.Dot, backup: Color.Blue))));
            """);
        // NAMED_ENUM (26), namespace "", "Color" (FIRST_TO_LOWER_SPECIAL), then ordinal 2.
        Assert.Equal("[1, 255, 26, 0, 0, 8, 3, 137, 203, 116, 64, 2]", lines[0]);
        Assert.Equal("Ok(Green)", lines[1]);
        Assert.Equal("Ok([Dot, Circle(2.5), Rect(1, 3), Labelled(x, null)])", lines[2]);
        Assert.Equal("Ok(Node(Leaf(1), Node(Leaf(2), Leaf(3))))", lines[3]);
        Assert.Equal("Ok(Paint(Red, Circle(1), null))", lines[4]);
        Assert.Equal("Ok(Paint(Red, Dot, Blue))", lines[5]);
    }

    // A union case: NAMED_UNION (35), its names, the case id (the variant's ordinal), then the case value in full.
    [Fact]
    public void UnionMessage_CarriesTheCaseIdThenAFullValue()
    {
        IReadOnlyList<string> lines = Run("""
            enum Shape { Dot, Circle(Float) }
            fory.registerId<Shape>(3);
            print(fory.encode(Shape.Circle(1.5)));
            print(fory.encode(Shape.Dot));
            """);
        // TYPED_UNION (34) #3, case 1, NOT_NULL, FLOAT64 (20), 1.5.
        Assert.Equal("[1, 255, 34, 3, 1, 255, 20, 0, 0, 0, 0, 0, 0, 248, 63]", lines[0]);
        // Case 0 carries nothing: NULL_FLAG.
        Assert.Equal("[1, 255, 34, 3, 0, 253]", lines[1]);
    }

    [Fact]
    public void Registration_ChangesTheWireNameAndIsChecked()
    {
        IReadOnlyList<string> lines = Run("""
            fun failed<T>(result: Result<T, Error>): Bool { return match (result) { Ok(value) => false, Err(error) => true }; }
            record Point { x: Int, y: Int }
            fory.register<Point>("demo", "Point");
            List<UInt8> named = fory.encode(Point(x: 1, y: 2));
            print(named);
            print(fory.decode<Point>(named));
            fory.registerId<Point>(100);
            List<UInt8> numbered = fory.encode(Point(x: 1, y: 2));
            print(numbered);
            print(fory.decode<Point>(numbered));
            print(failed(fory.decode<Point>(named)));
            """);
        // namespace "demo" in LOWER_SPECIAL (4 chars, 3 bytes: length 3 << 1 = 6, encoding 1, then
        // 0 | 00011 d | 00100 e | 01100 m | 01110 o | 000 = 0C 8C 70), then "Point" as before.
        Assert.Equal("[1, 255, 29, 6, 1, 12, 140, 112, 8, 3, 189, 200, 108, 192, 2, 4]", lines[0]);
        Assert.Equal("Ok(Point(1, 2))", lines[1]);
        Assert.Equal("[1, 255, 27, 100, 2, 4]", lines[2]);
        Assert.Equal("Ok(Point(1, 2))", lines[3]);
        Assert.Equal("true", lines[4]);
    }

    [Fact]
    public void DecodeFailures_AreErrValues()
    {
        IReadOnlyList<string> lines = Run("""
            fun failed<T>(result: Result<T, Error>): Bool { return match (result) { Ok(value) => false, Err(error) => true }; }
            record Point { x: Int, y: Int }
            record Line { a: Int, b: Int }
            List<UInt8> line = fory.encode(Line(a: 1, b: 2));
            Result<Point, Error> wrong = fory.decode<Point>(line);
            print(failed(wrong));
            match (wrong) {
                Ok(point) => print("unexpected", point),
                Err(error) => print(error.code)
            }
            List<UInt8> empty = [];
            List<UInt8> headerOnly = [1, 255];
            List<UInt8> guideHeader = [2, 255, 7, 0, 9];
            print(failed(fory.decode<Int>(empty)), failed(fory.decode<Int>(headerOnly)), failed(fory.decode<Int>(guideHeader)));
            Int16 big = 300;
            print(failed(fory.decode<Int8>(fory.encode(big))), fory.decode<Int16>(fory.encode(big)));
            List<UInt8> nullMessage = [1, 253];
            print(failed(fory.decode<String>(fory.encode(1))), failed(fory.decode<Point>(nullMessage)), fory.decode<Point?>(nullMessage));
            List<UInt8> trailing = [1, 255, 7, 2, 0];
            print(failed(fory.decode<Int>(trailing)));
            List<UInt8> guide = [2, 255, 7, 2];
            print(fory.decode<Int>(guide));
            """);
        Assert.Equal(
        [
            "true",
            "FLET3302",
            "true true true",
            "true Ok(300)",
            "true true Ok(null)",
            "true",
            "Ok(1)"
        ], lines);
    }

    [Fact]
    public void DynamicValues_DecodeFromTheTypeTheMessageNames()
    {
        IReadOnlyList<string> lines = Run("""
            record Point { x: Int, y: Int }
            Map<String, Any> bag = { n: 1, f: 2.5, s: "three", l: [1, 2], p: Point(x: 1, y: 2), m: { k: true } };
            var back = fory.decode<Any>(fory.encode(bag));
            print(back);
            Result<Point, Error> inferred = fory.decode(fory.encode(Point(x: 3, y: 4)));
            print(inferred);
            """);
        Assert.Equal("Ok({n: 1, f: 2.5, s: three, l: [1, 2], p: Point(1, 2), m: {k: true}})", lines[0]);
        Assert.Equal("Ok(Point(3, 4))", lines[1]);
    }

    [Fact]
    public void SchemaHash_ChangesWithTheSchemaOnly()
    {
        string first = ForyTestRunner.RunBoth("""
            record Point { x: Float, y: Float }
            print(fory.schemaHash<Point>(), fory.schemaHash<List<Point>>(), fory.schemaHash<Int>());
            """);
        string again = ForyTestRunner.RunBoth("""
            record Point { x: Float, y: Float }
            fun unrelated(): Int { return 1; }
            print(fory.schemaHash<Point>(), fory.schemaHash<List<Point>>(), fory.schemaHash<Int>());
            """);
        string retyped = ForyTestRunner.RunBoth("""
            record Point { x: Float, y: Float32 }
            print(fory.schemaHash<Point>(), fory.schemaHash<List<Point>>(), fory.schemaHash<Int>());
            """);
        string renamed = ForyTestRunner.RunBoth("""
            record Point { x: Float, y: Float }
            fory.register<Point>("geo", "Point");
            print(fory.schemaHash<Point>(), fory.schemaHash<List<Point>>(), fory.schemaHash<Int>());
            """);
        string[] a = first.Trim().Split(' ');
        Assert.Equal(first, again);
        string[] b = retyped.Trim().Split(' ');
        string[] c = renamed.Trim().Split(' ');
        Assert.NotEqual(a[0], b[0]);
        Assert.NotEqual(a[1], b[1]);
        Assert.Equal(a[2], b[2]);
        Assert.NotEqual(a[0], c[0]);
        Assert.NotEqual(a[0], a[1]);
    }

    [Fact]
    public void EncodeFailures_AreRuntimeErrors()
    {
        StringWriter output = new();
        Froglet.Hosting.FletHost host = ForyTestRunner.CreateHost(output);
        Froglet.Compilation.FletCompilationResult compilation = Froglet.Compilation.FletCompilation.Create("""
            List<Any> loop = [];
            loop.add(loop);
            print(fory.encode(loop));
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        Froglet.Runtime.FletExecutionResult result = new Froglet.Runtime.FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.False(result.IsSuccess);
        Assert.Equal("FLET3301", result.Error!.Code);
        Assert.Contains("contains itself", result.Error.Message);

        Assert.Equal("FLET3301", RunFailing("""
            record Point { x: Int }
            record Line { a: Int }
            fory.registerId<Point>(1);
            fory.registerId<Line>(1);
            """));
    }

    private static string RunFailing(string source)
    {
        StringWriter output = new();
        Froglet.Hosting.FletHost host = ForyTestRunner.CreateHost(output);
        Froglet.Compilation.FletCompilationResult compilation = Froglet.Compilation.FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        Froglet.Runtime.FletExecutionResult result = new Froglet.Runtime.FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.False(result.IsSuccess);
        return result.Error!.Code;
    }

    [Fact]
    public void TheIncludeFormAndTheExplicitTypeArgument_BothWork()
    {
        IReadOnlyList<string> lines = Run("""
            include fory;
            record Point { x: Int, y: Int }
            List<UInt8> bytes = encode(Point(x: 5, y: 6));
            print(decode<Point>(bytes), fory.decode<Point>(bytes));
            """);
        Assert.Equal("Ok(Point(5, 6)) Ok(Point(5, 6))", lines[0]);
    }

    [Fact]
    public void TheExample_RunsOnBothTiers()
    {
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Examples", "fory", "messages.flet"));
        IReadOnlyList<string> lines = Run(source);
        Assert.Equal("schema hash true", lines[0]);
        Assert.StartsWith("Join(Player(7, Kat, Vec2(1.5, -3), 100, Blue)) - ", lines[1]);
        Assert.StartsWith("Move(7, Vec2(2, -2.5)) - ", lines[2]);
        Assert.StartsWith("Chat(Kat, ribbit) - ", lines[3]);
        Assert.StartsWith("Leave(7) - ", lines[4]);
        Assert.Equal("FLET3302", lines[5]);
    }

    // Regression: under a project manifest that auto-includes only std, `fory.decode<T>(…)` was "Unknown type
    // 'fory.decode'" even after `include fory;`. An included module is now reachable qualified, and a module
    // the source never brought in stays out of reach.
    [Fact]
    public void UnderAProjectManifest_IncludedModulesAreReachableQualified()
    {
        string directory = Path.Combine(Path.GetTempPath(), "fory-governed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, $"{FletProjectManifest.DefaultFileName}"), "include std\n");
            string included = Path.Combine(directory, "included.flet");
            File.WriteAllText(included, """
                include fory;
                include codec;
                record Point { x: Int }
                print(fory.decode<Point>(fory.encode(Point(x: 1))), codec.contentType("Binary"));
                """);
            string missing = Path.Combine(directory, "missing.flet");
            File.WriteAllText(missing, """
                record Point { x: Int }
                print(fory.decode<Point>(fory.encode(Point(x: 1))));
                """);

            StringWriter output = new();
            Froglet.Hosting.FletHost host = ForyTestRunner.CreateHost(output);
            Froglet.Compilation.FletCompilationResult good =
                Froglet.Compilation.FletCompilation.Create(File.ReadAllText(included), included).Compile(host);
            Assert.True(good.IsSuccess, string.Join(Environment.NewLine, good.Diagnostics));
            Assert.True(new Froglet.Runtime.FletVirtualMachine(good.Module!, host).Execute().IsSuccess);
            Assert.Equal("Ok(Point(1)) application/vnd.apache.fory.xlang", output.ToString().Trim());

            Froglet.Compilation.FletCompilationResult bad =
                Froglet.Compilation.FletCompilation.Create(File.ReadAllText(missing), missing).Compile(host);
            Assert.False(bad.IsSuccess);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
