using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Enum and Result values held as their enum objects by the IL tier, with a scalar payload of Ok, Err or a generic
/// variant held as that scalar: the same output and error codes as the virtual machine, the refined compilation
/// kept, values built elsewhere accepted at the boundary, and an Ok(Int) as small as C#'s.
/// </summary>
public sealed class IlEnumRepresentationTests
{
    /// <summary>
    /// Every scalar a specialized payload holds, on both variants of Result and on a generic enum: built, passed,
    /// returned, propagated by <c>?</c>, matched with literal and nested patterns, compared and displayed.
    /// </summary>
    [Theory]
    [InlineData("""
        fun half(value: Int): Result<Int, String> {
            if (value % 2 == 1) { return Err("odd " + str(value)); }
            return Ok(value / 2);
        }
        fun quarter(value: Int): Result<Int, String> {
            var h = half(value)?;
            return half(h);
        }
        Int total = 0;
        Int i = 0;
        while (i < 40) {
            match (quarter(i)) {
                Ok(0) => { total += 100; },
                Ok(value) => { if (value > 3) { total += value; } else { total -= 1; } },
                Err(message) => { total += message.length; }
            }
            i += 1;
        }
        print(str(total));
        print(str(quarter(8)) + " " + str(quarter(6)) + " " + str(quarter(8) == Ok(2)) + " " + str(quarter(6) == half(3)));
        """)]
    [InlineData("""
        fun ratio(a: Int, b: Int): Result<Float, Bool> {
            if (b == 0) { return Err(a > 0); }
            return Ok(a / b);
        }
        fun flag(x: Int): Result<Bool, Float> {
            if (x < 0) { return Err(x * 0.5); }
            return Ok(x % 2 == 0);
        }
        fun word(x: Int): Result<String, Int> {
            if (x > 5) { return Err(x); }
            return Ok("w" + str(x));
        }
        fun widened(x: Int): Result<Float, String> { return Ok(x); }
        Float sum = 0.0;
        Int i = -3;
        while (i < 8) {
            match (ratio(i, i % 3)) { Ok(r) => { sum += r; }, Err(positive) => { if (positive) { sum += 10.0; } } }
            match (flag(i)) { Ok(even) => { if (even) { sum += 1.0; } }, Err(half) => { sum += half; } }
            match (word(i)) { Ok(text) => { sum += text.length; }, Err(n) => { sum += n; } }
            i += 1;
        }
        print(str(sum));
        print(str(ratio(1, 0)) + " " + str(flag(-4)) + " " + str(word(9)) + " " + str(widened(3)));
        print(str(word(2) == Ok("w2")) + " " + str(flag(2) == Ok(true)) + " " + str(ratio(3, 0) == Err(true)));
        """)]
    [InlineData("""
        enum Maybe<T> { Some(T), Nothing }
        enum Shape { Circle(Int), Square(Int) }
        fun pickInt(x: Int): Maybe<Int> {
            if (x % 3 == 0) { return Maybe.Nothing; }
            return Maybe.Some(x * 7);
        }
        fun pickText(x: Int): Maybe<String> {
            if (x % 2 == 0) { return Maybe.Nothing; }
            return Maybe.Some("t" + str(x));
        }
        fun pickFloat(x: Int): Maybe<Float> { return Maybe.Some(x * 1.5); }
        fun pickFlag(x: Int): Maybe<Bool> { return Maybe.Some(x > 2); }
        fun shaped(x: Int): Result<Shape, String> {
            if (x == 0) { return Err("none"); }
            if (x % 2 == 0) { return Ok(Shape.Square(x)); }
            return Ok(Shape.Circle(x));
        }
        Int total = 0;
        Int i = 0;
        while (i < 12) {
            match (pickInt(i)) { Maybe.Some(v) => { total += v; }, Maybe.Nothing => { total += 1; } }
            match (pickText(i)) { Maybe.Some(t) => { total += t.length; }, Maybe.Nothing => { } }
            match (pickFloat(i)) { Maybe.Some(f) => { if (f > 3.0) { total += 2; } }, Maybe.Nothing => { } }
            match (pickFlag(i)) { Maybe.Some(true) => { total += 5; }, Maybe.Some(other) => { if (!other) { total -= 1; } }, Maybe.Nothing => { } }
            match (shaped(i % 5)) {
                Ok(Shape.Circle(r)) => { total += r; },
                Ok(other) => { total += str(other).length; },
                Err(message) => { total += message.length; }
            }
            i += 1;
        }
        print(str(total));
        print(str(pickInt(4)) + " " + str(pickText(3)) + " " + str(pickFloat(2)) + " " + str(pickFlag(1)) + " " + str(shaped(3)));
        """)]
    [InlineData("""
        fun maybe(x: Int): Result<Int?, String> {
            if (x == 0) { return Ok(null); }
            return Ok(x);
        }
        fun text(x: Int): Result<String?, Int> {
            if (x == 0) { return Ok(null); }
            return Ok("v" + str(x));
        }
        Int total = 0;
        Int i = 0;
        while (i < 4) {
            match (maybe(i)) { Ok(v) => { total += v ?? 50; }, Err(m) => { total += m.length; } }
            match (text(i)) { Ok(t) => { if (t == null) { total += 7; } else { total += 1; } }, Err(n) => { total += n; } }
            i += 1;
        }
        print(str(total) + " " + str(maybe(0)) + " " + str(text(0)));
        """)]
    public void ScalarPayloads_AgreeWithTheVm(string source) => IlTypedRepresentationTests.AssertSameAsVm(source);

    /// <summary>
    /// The errors a contract or a pattern raises keep their codes: a dynamic payload that breaks the Result contract
    /// on return or on a parameter, a value of another enum of the same shape.
    /// </summary>
    [Theory]
    [InlineData("""
        fun loose(flag: Bool): Any {
            if (flag) { return 3; }
            return "three";
        }
        fun wrap(flag: Bool): Result<Int, String> { return Ok(loose(flag)); }
        print(str(wrap(true)));
        print(str(wrap(false)));
        """, "FLET2005")]
    [InlineData("""
        fun loose(flag: Bool): Any {
            if (flag) { return Ok(3); }
            return Ok("three");
        }
        fun take(value: Result<Int, String>): Int {
            return match (value) { Ok(v) => v, Err(m) => m.length };
        }
        print(str(take(loose(true))));
        print(str(take(loose(false))));
        """, "FLET2005")]
    [InlineData("""
        enum Light { Red, Green }
        enum Signal { Red, Green }
        fun go(light: Light): Bool { return match (light) { Light.Green => true, Light.Red => false }; }
        fun pick(flag: Bool): Any {
            if (flag) { return Light.Green; }
            return Signal.Green;
        }
        print(str(go(pick(true))));
        print(str(go(pick(false))));
        """, "FLET2005")]
    public void PayloadsAndContracts_FailLikeTheVm(string source, string code)
    {
        (_, string? vmCode) = RunVm(source);
        Assert.Equal(code, vmCode);
        IlTypedRepresentationTests.AssertSameAsVm(source);
    }

    /// <summary>
    /// Enum and Result values the host builds in the virtual machine's form, passed to functions the IL tier holds
    /// as enum objects: accepted by name as the virtual machine accepts them, matched through the general path,
    /// and refused with the virtual machine's code when the payload breaks the contract.
    /// </summary>
    [Fact]
    public void HostBuiltValues_CrossTheBoundaryLikeTheVm()
    {
        const string source = """
            enum Shape { Circle(Int), Rect(Int, Int), Empty }
            fun area(shape: Shape): Int {
                return match (shape) {
                    Shape.Circle(r) => 3 * r * r,
                    Shape.Rect(w, h) => w * h,
                    Shape.Empty => 0
                };
            }
            fun total(value: Result<Int, String>): Result<Int, String> {
                var v = unwrap(value)?;
                return Ok(v + 1);
            }
            fun unwrap(value: Result<Int, String>): Result<Int, String> { return value; }
            fun describe(value: Result<Int, String>): String {
                return match (value) { Ok(v) => "ok " + str(v), Err(m) => "err " + m };
            }
            fun grow(shape: Shape): Shape {
                return match (shape) {
                    Shape.Circle(r) => Shape.Circle(r + 1),
                    _ => shape
                };
            }
            print(str(area(Shape.Empty)), str(grow(Shape.Empty)), str(total(Ok(1))), describe(Err("e")));
            """;
        FletValue[][] calls =
        [
            [FletValue.FromEnum("Shape", "Circle", [FletValue.FromInteger(3)])],
            [FletValue.FromEnum("Shape", "Rect", [FletValue.FromInteger(4), FletValue.FromInteger(5)])],
            [FletValue.FromEnum("Shape", "Empty", [])],
        ];
        foreach (FletValue[] arguments in calls)
        {
            AssertSameCall(source, "area", arguments);
            AssertSameCall(source, "grow", arguments);
        }
        AssertSameCall(source, "describe", [FletValue.FromEnum("Result", "Ok", [FletValue.FromInteger(41)])]);
        AssertSameCall(source, "describe", [FletValue.FromEnum("Result", "Err", [FletValue.FromString("no")])]);
        AssertSameCall(source, "total", [FletValue.FromEnum("Result", "Ok", [FletValue.FromInteger(41)])]);
        AssertSameCall(source, "total", [FletValue.FromEnum("Result", "Err", [FletValue.FromString("no")])]);
        AssertSameCall(source, "describe", [FletValue.FromEnum("Result", "Ok", [FletValue.FromString("x")])],
            expectedCode: "FLET2005");
        AssertSameCall(source, "area", [FletValue.FromEnum("Other", "Circle", [FletValue.FromInteger(3)])],
            expectedCode: "FLET2005");
    }

    /// <summary>An overflow computing a scalar payload raises the virtual machine's overflow error.</summary>
    [Fact]
    public void OverflowInsideAPayload_FailsLikeTheVm()
    {
        const string source = """
            fun twice(value: Int): Result<Int, String> { return Ok(value * 2); }
            fun grown(value: Int): Result<Int, String> {
                var doubled = twice(value)?;
                return Ok(doubled + value);
            }
            print(str(twice(1)), str(grown(1)));
            """;
        AssertSameCall(source, "twice", [FletValue.FromInteger(4)]);
        AssertSameCall(source, "grown", [FletValue.FromInteger(5)]);
        AssertSameCall(source, "twice", [FletValue.FromInteger(long.MaxValue)], expectedCode: "FLET2003");
        AssertSameCall(source, "grown", [FletValue.FromInteger(4611686018427387903)], expectedCode: "FLET2003");
    }

    /// <summary>
    /// The Result kernel of the benchmark suite: an Ok(Int) and an Err(String) are one small object each, the
    /// payload held as a long or a string, where the general variant class wraps a whole dynamic value.
    /// </summary>
    [Fact]
    public void ScalarResults_AllocateOneSmallObjectEach()
    {
        const string source = """
            fun parse(value: Int): Result<Int, String> {
                if (value % 10 == 0) { return Err("multiple of ten"); }
                return Ok(value * 2);
            }
            fun combine(a: Int, b: Int): Result<Int, String> {
                var left = parse(a)?;
                var right = parse(b)?;
                return Ok(left + right);
            }
            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    match (combine(index % 97, index % 89)) {
                        Ok(value) => { checksum += value; },
                        Err(message) => { checksum += message.length; }
                    }
                    index += 1;
                }
                return checksum;
            }
            """;
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileFunction("kernel");
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        Assert.Null(FletIlCompiler.LastRefinementFailure);
        Func<long, long> kernel = il.Function!.CreateDelegate<Func<long, long>>();
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal(vm.InvokeFunction("kernel", [FletValue.FromInteger(10000)]).Value.AsInteger(), kernel(10000));
        kernel(20000);
        long before = GC.GetAllocatedBytesForCurrentThread();
        kernel(10000);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        // At most three Results per iteration, each 24 bytes; the general class would take 40.
        Assert.True(allocated <= 10000 * 3 * 24 + 1024, $"10000 iterations allocated {allocated} bytes.");
    }

    private static void AssertSameCall(string source, string function, FletValue[] arguments, string? expectedCode = null)
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        FletExecutionResult expected = vm.InvokeFunction(function, arguments);

        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        Assert.Null(FletIlCompiler.LastRefinementFailure);
        using FletIlCompiledModule module = il.Module!;
        module.Initialize();
        FletExecutionResult actual = module.InvokeFunction(function, arguments);

        Assert.Equal(expectedCode, expected.IsSuccess ? null : expected.Error!.Code);
        Assert.True(expected.IsSuccess == actual.IsSuccess,
            $"{function}({string.Join(", ", arguments.ToArray())}): the VM gives {Describe(expected)}, the IL {Describe(actual)}.");
        if (expected.IsSuccess)
            Assert.Equal(expected.Value.ToString(), actual.Value.ToString());
        else
            Assert.Equal(expected.Error!.Code, actual.Error!.Code);
    }

    private static string Describe(FletExecutionResult result) =>
        result.IsSuccess ? result.Value.ToString() : result.Error!.ToString();

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true).Build();

    private static (string Output, string? Code) RunVm(string source)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult result = vm.Execute();
        return (output.ToString(), result.IsSuccess ? null : result.Error!.Code);
    }
}
