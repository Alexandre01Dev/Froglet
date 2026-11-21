using System.Reflection;
using System.Text.RegularExpressions;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The standard-library globals of FROGLET_SPEC.md §13. Every behaviour is run on the virtual machine and on typed
/// IL and held to the same output and the same error code; the IL tier must lower each program rather than fall
/// back. Values reach the functions both typed (a parameter, a typed local) and dynamic (through <c>Any</c>), so
/// each IL form — the direct typed call and the boxing helper — meets the same edge cases.
/// </summary>
public sealed partial class StandardFunctionTests
{
    /// <summary>NaN and the infinities, which no literal spells: 1e30 to the eleventh overflows.</summary>
    private const string SpecialFloats = """
        var big = 1000000000000000000000000000000.0
        var inf = big * big * big * big * big * big * big * big * big * big * big
        var nan = inf - inf
        var anyNan: Any = nan
        var anyInf: Any = inf

        """;

    // ---------------------------------------------------------------------------------------------------
    // Int
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Int_TruncatesTowardZero_TypedAndDynamic()
    {
        AssertSameOnVmAndIl("""
            fun typed(x: Float): Int { return Int(x) }
            fun dynamic(x: Any): Int { return Int(x) }
            Float32 single = 2.75
            Int32 narrow = -7
            UInt8 octet = 255
            print(typed(2.7), typed(-2.7), typed(-0.0), typed(-0.9), typed(0.9999999999999999))
            print(dynamic(2.7), dynamic(-2.7), dynamic(-0.0), dynamic(42))
            print(Int(single), Int(narrow), Int(octet), Int(9223372036854775807))
            print(typed(9223372036854774784.0), typed(-9223372036854775808.0))
            print(typeOf(Int(2.5)), typeOf(Int(narrow)))
            """,
            """
            2 -2 0 0 0
            2 -2 0 42
            2 -7 255 9223372036854775807
            9223372036854774784 -9223372036854775808
            Int Int

            """);
    }

    [Fact]
    public void Int_HasNoValueForNaNInfinitiesOrValuesOutsideInt64()
    {
        // 9223372036854775807.0 is the double 2^63, just above Int64; -9223372036854777856.0 is the first double
        // below -2^63. Both fail, typed and dynamic, with the same code and message on both backends.
        AssertSameOnVmAndIl(SpecialFloats + """
            fun typed(x: Float) {
                try { print(Int(x)) } catch (e) { print(e.code, e.message) }
            }
            fun dynamic(x: Any) {
                try { print(Int(x)) } catch (e) { print(e.code, e.message) }
            }
            for (value in [nan, inf, -inf, 9223372036854775807.0, -9223372036854777856.0]) {
                typed(value)
                dynamic(value)
            }
            """,
            """
            FLET2009 Cannot convert NaN to Int.
            FLET2009 Cannot convert NaN to Int.
            FLET2009 Cannot convert Infinity to Int.
            FLET2009 Cannot convert Infinity to Int.
            FLET2009 Cannot convert -Infinity to Int.
            FLET2009 Cannot convert -Infinity to Int.
            FLET2009 Cannot convert 9.223372036854776E+18 to Int: it is outside the Int range -9223372036854775808..9223372036854775807.
            FLET2009 Cannot convert 9.223372036854776E+18 to Int: it is outside the Int range -9223372036854775808..9223372036854775807.
            FLET2009 Cannot convert -9.223372036854778E+18 to Int: it is outside the Int range -9223372036854775808..9223372036854775807.
            FLET2009 Cannot convert -9.223372036854778E+18 to Int: it is outside the Int range -9223372036854775808..9223372036854775807.

            """);
    }

    [Fact]
    public void Int_OfNaN_EndsTheProgramWithFLET2009()
    {
        AssertSameOnVmAndIl(SpecialFloats + """
            print("before")
            print(Int(nan))
            print("after")
            """,
            "before\n",
            "FLET2009");
    }

    [Fact]
    public void Int_OfDynamicNonNumber_IsFLET3002()
    {
        AssertSameOnVmAndIl("""
            var text: Any = "42"
            try { print(Int(text)) } catch (e) { print(e.code, e.message) }
            var flag: Any = true
            try { print(Float(flag)) } catch (e) { print(e.code, e.message) }
            """,
            """
            FLET3002 Int expects a number, but received 'String'.
            FLET3002 Float expects a number, but received 'Bool'.

            """);
    }

    [Fact]
    public void Int_OfUInt64AboveInt64_FailsOnTypedIl()
    {
        // The VM cannot hold such a UInt64 at all (§5), so this is the one Int case only typed IL can meet.
        Func<ulong, long> convert = CompileTypedFunction(
                "fun convert(x: UInt64): Int { return Int(x) }",
                "convert")
            .CreateDelegate<Func<ulong, long>>();

        Assert.Equal(9223372036854775807L, convert(9223372036854775807UL));
        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(
            () => convert(9223372036854775808UL));
        Assert.Equal(
            "FLET2009: Cannot convert 9223372036854775808 to Int: it is outside the Int range " +
            "-9223372036854775808..9223372036854775807.",
            failure.Message);
    }

    // ---------------------------------------------------------------------------------------------------
    // Float
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Float_ConvertsEveryNumberAndTypesAsFloat()
    {
        AssertSameOnVmAndIl(SpecialFloats + """
            var n: Number = 3
            Float fromNumber = Float(n)
            Int32 narrow = 7
            UInt8 octet = 200
            Float32 single = 0.5
            fun typed(x: Int): Float { return Float(x) }
            fun dynamic(x: Any): Float { return Float(x) }
            print(fromNumber / 2, typed(3) / 2, dynamic(3) / 2, Float(narrow) / 2, Float(octet), Float(single))
            print(Float(-0.0), Float(nan), Float(inf), Float(-inf), dynamic(anyNan), dynamic(anyInf))
            print(typed(9007199254740993), typed(9223372036854775807), typed(-9223372036854775807 - 1))
            print(typeOf(Float(3)), typeOf(Float(n)), typeOf(dynamic(3)))
            """,
            """
            1.5 1.5 1.5 3.5 200 0.5
            -0 NaN Infinity -Infinity NaN Infinity
            9007199254740992 9.223372036854776E+18 -9.223372036854776E+18
            Float Float Float

            """);
    }

    [Fact]
    public void Float_OfUInt64_IsExactOnTypedIl()
    {
        Func<ulong, double> convert = CompileTypedFunction(
                "fun convert(x: UInt64): Float { return Float(x) }",
                "convert")
            .CreateDelegate<Func<ulong, double>>();

        Assert.Equal(18446744073709551615.0, convert(ulong.MaxValue));
        Assert.Equal(9223372036854775808.0, convert(9223372036854775808UL));
    }

    [Fact]
    public void Conversions_HaveExactStaticTypes()
    {
        // The reason these exist: Number cannot be assigned to Float, and Float never converts to Int implicitly.
        Assert.Contains("FLET1215", TypeSystemTestKit.CompileErrors("var n: Number = 3\nFloat f = n"));
        Assert.Contains("FLET1215", TypeSystemTestKit.CompileErrors("Float x = 2.5\nInt i = x"));
        TypeSystemTestKit.Compile("""
            var n: Number = 3
            Float f = Float(n)
            Int i = Int(2.5)
            Int j = Int(n)
            Float g = Float(i) + f
            """);

        TypeSystemTestKit.AssertOnlyError("""print(Int("42"))""", "FLET1216");
        TypeSystemTestKit.AssertOnlyError("print(Float(true))", "FLET1216");
        TypeSystemTestKit.AssertOnlyError("print(Int(250ms))", "FLET1216");
        TypeSystemTestKit.AssertOnlyError("var x: Int? = 1\nprint(Int(x))", "FLET1216");
        TypeSystemTestKit.AssertOnlyError("print(Int(1, 2))", "FLET1205");
    }

    // ---------------------------------------------------------------------------------------------------
    // String
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void String_IsTheDisplayConversionOfStr()
    {
        AssertSameOnVmAndIl(SpecialFloats + """
            record Point { x: Int, y: Int }
            class Tag {
                fun toString(): String { return "<tag>" }
            }
            var values: List<Any> = [1, -0.0, 2.5, nan, inf, -inf, "text", true, [1, 2], {a: 1}, Point(x: 1, y: 2), Tag()]
            for (value in values) {
                print(String(value), String(value) == str(value))
            }
            String typed = String(42)
            print(typed + "!")
            """,
            """
            1 true
            -0 true
            2.5 true
            NaN true
            Infinity true
            -Infinity true
            text true
            true true
            [1, 2] true
            {a: 1} true
            Point(1, 2) true
            <tag> true
            42!

            """);
    }

    // ---------------------------------------------------------------------------------------------------
    // typeOf
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void TypeOf_ReportsTheRuntimeRepresentation()
    {
        AssertSameOnVmAndIl(SpecialFloats + """
            record Point { x: Int, y: Int }
            enum Shape { Circle(Float), Empty }
            class Enemy { }
            type UserId = Int
            Int32 narrow = 1
            UInt8 octet = 2
            Float32 single = 0.5
            Int? missing = null
            Int? present = 3
            ReadList<Int> view = [1, 2]
            Duration wait = 250ms
            var f = fun(x: Int): Int => x
            print(typeOf(null), typeOf(true), typeOf(1), typeOf(narrow), typeOf(octet), typeOf(1.5), typeOf(single))
            print(typeOf(nan), typeOf(-0.0), typeOf("s"), typeOf(missing), typeOf(present), typeOf(UserId(7)))
            print(typeOf([1]), typeOf(view), typeOf({a: 1}), typeOf(Set<Int>()), typeOf(Deque<Int>()))
            print(typeOf(PriorityQueue<Int>()), typeOf(Point(x: 1, y: 2)), typeOf(Shape.Empty), typeOf(Shape.Circle(1.0)))
            print(typeOf(Ok(1)), typeOf(Err("no")), typeOf(Enemy()), typeOf(f), typeOf(Error("x")), typeOf(wait), typeOf(3px))
            """,
            """
            Null Bool Int Int Int Float Float
            Float Float String Null Int Int
            List List Map Set Deque
            PriorityQueue Point Shape Shape
            Result Result Enemy Function Error Float Length

            """);
    }

    // ---------------------------------------------------------------------------------------------------
    // len
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Len_IsLengthForEveryStringAndCollection()
    {
        AssertSameOnVmAndIl("""
            var set = Set<Int>()
            set.add(1)
            set.add(2)
            set.add(1)
            var deque = Deque<String>()
            deque.pushBack("a")
            var queue = PriorityQueue<String>()
            queue.push("job", 1)
            ReadList<Int> view = [1, 2, 3]
            String smile = "a😀"
            print(len(""), len("frog"), len(smile), smile.length, len([]), len([1, 2, 3]), len({}), len({a: 1, b: 2}))
            print(len(Set<Int>()), len(set), len(Deque<Int>()), len(deque), len(PriorityQueue<Int>()), len(queue), len(view))
            var anything: Any = [1, 2]
            print(len(anything))
            var notCounted: Any = 3.5
            try { print(len(notCounted)) } catch (e) { print(e.code, e.message) }
            """,
            """
            0 4 3 3 0 3 0 2
            0 2 0 1 0 1 3
            2
            FLET3002 len expects a String or a collection, but received 'Float'.

            """);

        TypeSystemTestKit.AssertOnlyError("print(len(3))", "FLET1216");
        TypeSystemTestKit.AssertOnlyError("var xs: List<Int>? = [1]\nprint(len(xs))", "FLET1216");
        TypeSystemTestKit.Compile("Int count = len([1, 2])");
    }

    // ---------------------------------------------------------------------------------------------------
    // range
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Range_HoldsExactlyWhatTheRangeLoopVisits()
    {
        AssertSameOnVmAndIl("""
            fun loop(start: Int, end: Int, step: Int): List<Int> {
                List<Int> values = []
                for (i in start..end step step) { values.add(i) }
                return values
            }
            var cases = [[0, 5, 1], [5, 0, -2], [0, -5, -2], [3, 3, 1], [5, 0, 1], [0, 5, -1], [-3, 4, 3], [10, 0, -10]]
            for (bounds in cases) {
                List<Int> made = range(bounds[0], bounds[1], bounds[2])
                print(made, str(made) == str(loop(bounds[0], bounds[1], bounds[2])))
            }
            print(range(0, 4), range(2, -2, -1))
            List<Int> grown = range(0, 2)
            grown.add(9)
            print(grown, len(range(0, 1000)), range(0, 10, 3)[-1])
            print(range(-9223372036854775807 - 1, -9223372036854775807 + 1), range(9223372036854775806, 9223372036854775807))
            print(range(0, 9223372036854775807, 4611686018427387904))
            """,
            """
            [0, 1, 2, 3, 4] true
            [5, 3, 1] true
            [0, -2, -4] true
            [] true
            [] true
            [] true
            [-3, 0, 3] true
            [10] true
            [0, 1, 2, 3] [2, 1, 0, -1]
            [0, 1, 9] 1000 9
            [-9223372036854775808, -9223372036854775807] [9223372036854775806]
            [0, 4611686018427387904]

            """);
    }

    [Fact]
    public void Range_ReportsTheRangeLoopErrors()
    {
        AssertSameOnVmAndIl("""
            var zero = 0
            try { print(range(0, 5, zero)) } catch (e) { print(e.code, e.message) }
            var bound: Any = 2.5
            try { print(range(0, bound)) } catch (e) { print(e.code, e.message) }
            """,
            """
            FLET2505 A range step cannot be zero.
            FLET2005 Expected a value of type 'Int', found 'Float'.

            """);

        TypeSystemTestKit.AssertOnlyError("print(range(0, 5, 0))", "FLET1221");
        TypeSystemTestKit.AssertOnlyError("print(range(0, 2.5))", "FLET1220");
        TypeSystemTestKit.AssertOnlyError("print(range(0))", "FLET1205");
        Assert.Contains(
            "FLET5004",
            CompileWithRealTimeEvent("on game.update(dt) { var values = range(0, 3) }"));
    }

    // ---------------------------------------------------------------------------------------------------
    // min and max
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void MinMax_OfTwoNumbers_TypedAndDynamic()
    {
        AssertSameOnVmAndIl(SpecialFloats + """
            fun ints(a: Int, b: Int): String { return "${min(a, b)} ${max(a, b)} ${typeOf(min(a, b))}" }
            fun floats(a: Float, b: Float): String { return "${min(a, b)} ${max(a, b)}" }
            fun mixed(a: Int, b: Float): String { return "${min(a, b)} ${max(a, b)} ${typeOf(min(a, b))}" }
            fun dynamic(a: Any, b: Any): String { return "${min(a, b)} ${max(a, b)} ${typeOf(min(a, b))}" }
            Int32 small = -4
            UInt8 octet = 200
            print(ints(3, -2), ints(-9223372036854775807 - 1, 9223372036854775807))
            print(floats(1.5, -2.5), floats(nan, 1.0), floats(1.0, nan), floats(inf, -inf))
            print(floats(0.0, -0.0), floats(-0.0, 0.0))
            print(mixed(1, 2.5), mixed(3, 2.5), mixed(0, -0.0))
            print(dynamic(1, 2), dynamic(1, 2.5), dynamic(nan, 1), dynamic(0.0, -0.0))
            print(min(small, 3), max(octet, octet), min(small, octet), typeOf(min(octet, octet)))
            """,
            """
            -2 3 Int -9223372036854775808 9223372036854775807 Int
            -2.5 1.5 NaN NaN NaN NaN -Infinity Infinity
            -0 0 -0 0
            1 2.5 Float 2.5 3 Float -0 0 Float
            1 2 Int 1 2.5 Float NaN NaN Float -0 0 Float
            -4 200 -4 Int

            """);
    }

    [Fact]
    public void MinMax_TakeThePromotedStaticType()
    {
        TypeSystemTestKit.Compile("""
            Int a = min(1, 2)
            Float b = max(1, 2.5)
            Int32 x = 3
            Int32 c = min(x, x)
            var n: Number = 1
            Number d = max(n, 2)
            Float e = clamp(1, 0.0, 2)
            Int f = min([3, 1, 2])
            """);
        TypeSystemTestKit.AssertOnlyError("Int a = min(1, 2.5)", "FLET1215");
        TypeSystemTestKit.AssertOnlyError("Int a = clamp(1, 0.0, 2)", "FLET1215");
        TypeSystemTestKit.AssertOnlyError("""print(min(1, "2"))""", "FLET1216");
        TypeSystemTestKit.AssertOnlyError("print(max(true, 1))", "FLET1216");
        TypeSystemTestKit.AssertOnlyError("print(min(3))", "FLET1216");
        TypeSystemTestKit.AssertOnlyError("""print(max(["a"]))""", "FLET1216");
        TypeSystemTestKit.AssertOnlyError("print(min({a: 1}))", "FLET1216");
        TypeSystemTestKit.AssertOnlyError("print(min(PriorityQueue<Int>()))", "FLET1216");
        TypeSystemTestKit.AssertOnlyError("print(min(1, 2, 3))", "FLET1205");
    }

    [Fact]
    public void MinMax_OfACollection_FoldInIterationOrder()
    {
        AssertSameOnVmAndIl(SpecialFloats + """
            var set = Set<Float>()
            set.add(2.5)
            set.add(-1.5)
            var deque = Deque<Int>()
            deque.pushBack(4)
            deque.pushFront(9)
            ReadList<Int> view = [7, 3, 5]
            List<Float> withNan = [1.0, nan, 3.0]
            List<Float> zeros = [0.0, -0.0]
            var anyList: Any = [2, 8]
            print(min([3, 1, 2]), max([3, 1, 2]), min(set), max(set), min(deque), max(deque), min(view), max(view))
            print(min(withNan), max(withNan), min(zeros), max(zeros), min([inf, 1.0]), max([5]), min(anyList))
            print(min([1, 2.5]), typeOf(min([1, 2.5])), max([3, 2.5]), typeOf(max([3, 2.5])))
            """,
            """
            1 3 -1.5 2.5 4 9 3 7
            NaN NaN -0 0 1 5 2
            1 Float 3 Float

            """);
    }

    [Fact]
    public void MinMax_OfAnEmptyCollection_IsFLET2507()
    {
        AssertSameOnVmAndIl("""
            List<Int> empty = []
            try { print(min(empty)) } catch (e) { print(e.code, e.message) }
            try { print(max(Set<Float>())) } catch (e) { print(e.code, e.message) }
            try { print(min(Deque<Int>())) } catch (e) { print(e.code, e.message) }
            var notNumbers: Any = ["a", "b"]
            try { print(max(notNumbers)) } catch (e) { print(e.code, e.message) }
            var map: Any = {a: 1}
            try { print(min(map)) } catch (e) { print(e.code, e.message) }
            var text: Any = "z"
            try { print(max(text, 1)) } catch (e) { print(e.code, e.message) }
            """,
            """
            FLET2507 min() requires a non-empty collection.
            FLET2507 max() requires a non-empty collection.
            FLET2507 min() requires a non-empty collection.
            FLET3002 max expects a collection of numbers, but it holds a 'String'.
            FLET3002 min with one argument expects a List, Set or Deque of numbers, but received 'Map'.
            FLET3002 max expects two numbers or one List, Set or Deque of numbers, but received 'String' and 'Int'.

            """);

        AssertSameOnVmAndIl("""
            List<Int> empty = []
            print(max(empty))
            """,
            string.Empty,
            "FLET2507");
    }

    // ---------------------------------------------------------------------------------------------------
    // clamp
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Clamp_IsMinOfMaxWithOrderedBounds()
    {
        AssertSameOnVmAndIl(SpecialFloats + """
            fun ints(v: Int, lo: Int, hi: Int): Int { return clamp(v, lo, hi) }
            fun floats(v: Float, lo: Float, hi: Float): Float { return clamp(v, lo, hi) }
            fun dynamic(v: Any, lo: Any, hi: Any): Any { return clamp(v, lo, hi) }
            Int32 narrow = 12
            print(ints(5, 0, 3), ints(-5, 0, 3), ints(2, 0, 3), ints(4, 4, 4), ints(9223372036854775807, 0, 10))
            print(floats(1.5, 0.0, 1.0), floats(-1.5, 0.0, 1.0), floats(nan, 0.0, 1.0), floats(inf, 0.0, 1.0))
            print(floats(-0.0, 0.0, 1.0), floats(0.0, -1.0, -0.0), floats(-inf, -inf, inf))
            print(dynamic(5, 0, 3), dynamic(5, 0.0, 3), typeOf(dynamic(5, 0, 3)), typeOf(dynamic(5, 0.0, 3)))
            print(clamp(narrow, 0, 10), typeOf(clamp(narrow, 0, 10)), clamp(1, 0.5, 2))
            """,
            """
            3 0 2 4 10
            1 0 NaN 1
            0 -0 -Infinity
            3 3 Int Float
            10 Int 1

            """);
    }

    [Fact]
    public void Clamp_WithBoundsOutOfOrderOrNaN_IsFLET3002()
    {
        AssertSameOnVmAndIl(SpecialFloats + """
            fun ints(v: Int, lo: Int, hi: Int) {
                try { print(clamp(v, lo, hi)) } catch (e) { print(e.code, e.message) }
            }
            fun floats(v: Float, lo: Float, hi: Float) {
                try { print(clamp(v, lo, hi)) } catch (e) { print(e.code, e.message) }
            }
            fun dynamic(v: Any, lo: Any, hi: Any) {
                try { print(clamp(v, lo, hi)) } catch (e) { print(e.code, e.message) }
            }
            Int32 low = 5
            Int32 high = 1
            ints(1, 5, 0)
            floats(1.0, 2.5, 0.5)
            floats(1.0, nan, 2.0)
            floats(1.0, 0.0, nan)
            dynamic(1, 5, 0)
            dynamic(1, anyNan, 2)
            try { print(clamp(3, low, high)) } catch (e) { print(e.code, e.message) }
            var text: Any = "x"
            dynamic(text, 0, 1)
            """,
            """
            FLET3002 clamp requires minimum <= maximum, neither of them NaN, but received 5 and 0.
            FLET3002 clamp requires minimum <= maximum, neither of them NaN, but received 2.5 and 0.5.
            FLET3002 clamp requires minimum <= maximum, neither of them NaN, but received NaN and 2.
            FLET3002 clamp requires minimum <= maximum, neither of them NaN, but received 0 and NaN.
            FLET3002 clamp requires minimum <= maximum, neither of them NaN, but received 5 and 0.
            FLET3002 clamp requires minimum <= maximum, neither of them NaN, but received NaN and 2.
            FLET3002 clamp requires minimum <= maximum, neither of them NaN, but received 5 and 1.
            FLET3002 clamp expects three numbers, but received 'String', 'Int' and 'Int'.

            """);

        TypeSystemTestKit.AssertOnlyError("""print(clamp("a", 0, 1))""", "FLET1216");
    }

    [Fact]
    public void MinMaxClampAndInt_InExactWidths()
    {
        // Typed parameters keep each value in its exact width on typed IL, so the direct calls for Int32,
        // UInt32 (two UInt8s promote to it), UInt64 and Float32 run; the Float32 values are exact in 32 bits.
        AssertSameOnVmAndIl(SpecialFloats + """
            fun i32(a: Int32, b: Int32, c: Int32): String {
                return "${min(a, b)} ${max(a, b)} ${clamp(a, b, c)} ${typeOf(min(a, b))} ${Int(a)}"
            }
            fun u8(a: UInt8, b: UInt8, c: UInt8): String { return "${min(a, b)} ${max(a, b)} ${clamp(a, b, c)} ${Float(a)}" }
            fun u64(a: UInt64, b: UInt64, c: UInt64): String {
                return "${min(a, b)} ${max(a, b)} ${clamp(a, b, c)} ${Int(a)} ${Float(b)}"
            }
            fun f32(a: Float32, b: Float32, c: Float32): String {
                return "${min(a, b)} ${max(a, b)} ${clamp(a, b, c)} ${Int(a)} ${Float(b)} ${typeOf(min(a, b))}"
            }
            fun i32Bad(a: Int32, b: Int32, c: Int32) {
                try { print(clamp(a, b, c)) } catch (e) { print(e.code, e.message) }
            }
            fun f32Bad(a: Float32, b: Float32, c: Float32) {
                try { print(clamp(a, b, c)) } catch (e) { print(e.code, e.message) }
            }
            fun f32Int(a: Float32) {
                try { print(Int(a)) } catch (e) { print(e.code, e.message) }
            }
            print(i32(5, -3, 2), "|", u8(200, 100, 150), "|", u64(5, 1, 3))
            print(f32(2.75, -1.25, 0.5), "|", f32(-0.0, 0.0, 0.0))
            i32Bad(1, 5, 0)
            f32Bad(1.0, 2.5, 0.5)
            f32Bad(1.0, nan, 2.0)
            f32Int(nan)
            f32Int(inf)
            """,
            """
            -3 5 2 Int 5 | 100 200 150 200 | 1 5 3 5 1
            -1.25 2.75 0.5 2 -1.25 Float | -0 0 0 0 0 Float
            FLET3002 clamp requires minimum <= maximum, neither of them NaN, but received 5 and 0.
            FLET3002 clamp requires minimum <= maximum, neither of them NaN, but received 2.5 and 0.5.
            FLET3002 clamp requires minimum <= maximum, neither of them NaN, but received NaN and 2.
            FLET2009 Cannot convert NaN to Int.
            FLET2009 Cannot convert Infinity to Int.

            """);
    }

    // ---------------------------------------------------------------------------------------------------
    // panic and assert
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Panic_EndsTheProgramWithFLET2010()
    {
        AssertSameOnVmAndIl("""
            fun check(x: Int): Int {
                if (x >= 0) { return x }
                panic("negative input ${x}")
            }
            print(check(4))
            print(check(-1))
            """,
            "4\n",
            "FLET2010");
    }

    [Fact]
    public void Panic_IsNeverTyped_RunsCleanup_AndCanBeCaught()
    {
        AssertSameOnVmAndIl("""
            fun pick(ok: Bool): Int {
                var value = if (ok) 7 else panic("not ok")
                return value + 1
            }
            fun guarded() {
                defer print("deferred")
                try {
                    panic("inner")
                } finally {
                    print("finally")
                }
            }
            print(pick(true))
            try { print(pick(false)) } catch (e) { print(e.code, e.message) }
            try { guarded() } catch (e) { print(e.code, e.message) }
            var message: Any = 5
            try { panic(message) } catch (e) { print(e.code) }
            """,
            """
            8
            FLET2010 not ok
            finally
            deferred
            FLET2010 inner
            FLET2005

            """);

        TypeSystemTestKit.AssertOnlyError("panic(42)", "FLET1216");
        TypeSystemTestKit.AssertOnlyError("panic()", "FLET1205");
    }

    [Fact]
    public void Assert_FailsWithFLET2011_AndEvaluatesItsMessageOnlyThen()
    {
        AssertSameOnVmAndIl("""
            var built = 0
            fun describe(x: Int): String {
                built += 1
                return "x is ${x}"
            }
            fun check(x: Int) {
                assert(x > 0, describe(x))
            }
            check(1)
            check(2)
            print("messages built:", built)
            try { check(-3) } catch (e) { print(e.code, e.message) }
            print("messages built:", built)
            try { assert(1 > 2) } catch (e) { print(e.code, e.message) }
            var condition: Any = 1
            try { assert(condition) } catch (e) { print(e.code, e.message) }
            assert(true)
            print(assert(true))
            """,
            """
            messages built: 0
            FLET2011 x is -3
            messages built: 1
            FLET2011 Assertion failed
            FLET2005 Expected a value of type 'Bool', found 'Int'.
            null

            """);

        AssertSameOnVmAndIl("""
            print("start")
            assert(len([]) == 1, "the list is empty")
            print("unreachable")
            """,
            "start\n",
            "FLET2011");

        TypeSystemTestKit.AssertOnlyError("assert(1)", "FLET1216");
        TypeSystemTestKit.AssertOnlyError("assert(true, 3)", "FLET1216");
    }

    // ---------------------------------------------------------------------------------------------------
    // Resolution, real-time and allocation
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void SourceDeclarationsShadowTheStandardFunctions()
    {
        AssertSameOnVmAndIl("""
            include std as standard
            fun len(x: Int): Int { return 42 }
            fun min(a: String, b: String): String { return a + b }
            Float qualified = standard.min(1, 2.5)
            print(len(1), min("a", "b"), max(1, 2), qualified, standard.len("abc"), standard.Int(2.5))
            try { standard.panic("qualified") } catch (e) { print(e.code, e.message) }
            """,
            "42 ab 2 1 3 2\nFLET2010 qualified\n");
    }

    [Fact]
    public void ImportedSourceFunctionsShadowTheStandardFunctions()
    {
        using TypeSystemTestKit.TemporaryProject project = new();
        string entry = project.Write("main.flet", """
            import lib.math.{ clamp, max };
            print(clamp(5, 0, 3), max(1, 2), min(1, 2))
            """);
        project.Write("lib/math.flet", """
            export fun clamp(value: Int, low: Int, high: Int): String { return "source clamp" }
            export fun max(a: Int, b: Int): String { return "source max" }
            """);

        AssertSameOnVmAndIl(File.ReadAllText(entry), "source clamp source max 1\n", path: entry);
    }

    [Fact]
    public void RealTimeCallbacks_AcceptTheNonAllocatingFunctions()
    {
        IReadOnlyList<string> codes = CompileWithRealTimeEvent("""
            var total = 0
            var xs = [1, 2, 3]
            on game.update(dt) {
                total += Int(dt * 10.0) + min(1, 2) + max(xs) + clamp(total, 0, 100) + len(xs)
                assert(total >= 0)
                var kind = typeOf(dt)
            }
            """);
        Assert.Empty(codes);
    }

    [Fact]
    public void TypedIl_StandardFunctionsAllocateNothingPerIteration()
    {
        FletIlCompiledFunction function = CompileTypedFunction("""
            fun kernel(n: Int, text: String): Int {
                Int total = 0
                Int i = 0
                Float32 half = 0.5
                while (i < n) {
                    Float x = Float(i) * 0.75
                    total += Int(x) + min(i, 3) + max(i, 2) + clamp(i, 0, 10) + Int(min(x, 2.5))
                    total += len(text) + Int(Float(half) * 2.0) + Int(clamp(x, 0.0, 1.0))
                    i += 1
                }
                return total
            }
            """,
            "kernel");
        Func<long, string, long> kernel = function.CreateDelegate<Func<long, string, long>>();
        for (int warmup = 0; warmup < 3; warmup++)
        {
            kernel(1_000, "frog");
            kernel(3_000, "frog");
        }

        long shortBytes = MeasureAllocatedBytes(() => kernel(1_000, "frog"));
        long longBytes = MeasureAllocatedBytes(() => kernel(3_000, "frog"));

        Assert.Equal(0, shortBytes);
        Assert.Equal(0, longBytes);
    }

    // ---------------------------------------------------------------------------------------------------
    // Harness
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Runs a program on the VM and on typed IL and holds both to the same output and error code. The IL tier
    /// must lower the whole module: a standard function is never a reason to fall back.
    /// </summary>
    private static void AssertSameOnVmAndIl(
        string source,
        string expectedOutput,
        string? expectedErrorCode = null,
        string path = "standard.flet")
    {
        string expected = expectedOutput.ReplaceLineEndings("\n");
        (string vmOutput, string? vmError) = RunOnVm(source, path);
        Assert.Equal(expected, vmOutput);
        Assert.Equal(expectedErrorCode, vmError);

        (string ilOutput, string? ilError) = RunOnIl(source, path);
        Assert.Equal(vmOutput, ilOutput);
        Assert.Equal(vmError, ilError);
    }

    private static (string Output, string? ErrorCode) RunOnVm(string source, string path)
    {
        StringWriter output = new();
        FletHost host = TypeSystemTestKit.CreateHost(output);
        FletCompilationResult compilation = TypeSystemTestKit.Compile(source, host, path);
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult result = vm.Execute();
        return (output.ToString().ReplaceLineEndings("\n"), result.Error?.Code);
    }

    private static (string Output, string? ErrorCode) RunOnIl(string source, string path)
    {
        StringWriter output = new();
        FletHost host = TypeSystemTestKit.CreateHost(output);
        FletCompilationResult compilation = TypeSystemTestKit.Compile(source, host, path);
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, $"The typed IL tier fell back: {il.Reason}");

        using FletIlCompiledModule module = il.Module!;
        string? errorCode = null;
        try
        {
            module.Initialize();
        }
        catch (Exception exception)
        {
            Exception root = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
            Match code = ErrorCodePattern().Match(root.Message);
            Assert.True(code.Success, $"The IL tier failed without a Froglet error code: {root}");
            errorCode = code.Value;
        }
        return (output.ToString().ReplaceLineEndings("\n"), errorCode);
    }

    private static FletIlCompiledFunction CompileTypedFunction(string source, string functionName)
    {
        FletHost host = TypeSystemTestKit.CreateHost(TextWriter.Null);
        FletCompilationResult compilation = TypeSystemTestKit.Compile(source, host);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileFunction(functionName);
        Assert.True(il.IsSuccess, $"The typed IL tier fell back: {il.Reason}");
        return il.Function!;
    }

    private static IReadOnlyList<string> CompileWithRealTimeEvent(string source)
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new TestGameFletModule())
            .Build();
        return FletCompilation.Create(source, "realtime.flet").Compile(host).Diagnostics
            .Select(diagnostic => diagnostic.Code)
            .ToArray();
    }

    private static long MeasureAllocatedBytes(Action action)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [GeneratedRegex("^FLET\\d{4}")]
    private static partial Regex ErrorCodePattern();
}
