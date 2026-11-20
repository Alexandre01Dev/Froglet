using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>extern</c> functions: Froglet calling C libraries — and through the C ABI, anything that exports C
/// symbols — checked the only way that means anything for an FFI: the same program is run by the virtual
/// machine, by the typed IL tier and as a native binary, and all three must give the same answer, bit for bit.
/// </summary>
/// <remarks>
/// <para>
/// The libraries are libm, which every platform has, and a small C library this fixture compiles with the
/// system C compiler, exporting a function for each shape that is easy to get wrong across an ABI: narrow
/// signed and unsigned integers that must be extended, <c>float</c> next to <c>double</c>, <c>bool</c>, a
/// <c>void</c> function, and more arguments than any platform passes in registers, so some cross on the
/// stack — packed by natural size on arm64 macOS, in 8-byte slots elsewhere.
/// </para>
/// <para>
/// Without a C compiler the tests that need one return early, as the C backend's own tests do; the libm
/// differential between the virtual machine and the IL tier still runs.
/// </para>
/// </remarks>
public sealed class ExternFunctionTests(ExternFunctionTests.TestLibrary library)
    : IClassFixture<ExternFunctionTests.TestLibrary>
{
    // Each program is a whole module whose `kernel(iterations)` the three backends run.
    public static TheoryData<string, long> Programs => new()
    {
        // libm: the three functions everyone reaches for, one of them under a Froglet name of its own.
        {
            """
            extern "m" fun cos(x: Float): Float
            extern "m" fun pow(base: Float, exponent: Float): Float
            extern "m" fun root(x: Float): Float as "sqrt"
            fun kernel(iterations: Int): Float {
                Float total = 0.0;
                Float x = 0.0;
                Int index = 0;
                while (index < iterations) {
                    total = total + cos(x) * pow(x, 2.0) + root(x + 1.0);
                    x = x + 0.125;
                    index += 1;
                }
                return total;
            }
            """, 40
        },
        // 64-bit integers and a Bool result, in a loop so the address is resolved once and reused.
        {
            """
            extern "frogtest" fun ft_mul_i64(a: Int, b: Int): Int
            extern "frogtest" fun ft_is_even(value: Int): Bool
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int index = 0;
                while (index < iterations) {
                    if (ft_is_even(index)) { total += ft_mul_i64(index, 3); }
                    else { total -= index; }
                    index += 1;
                }
                return total;
            }
            """, 25
        },
        // float next to double: a float passed or returned as a double would be a different number.
        {
            """
            extern "frogtest" fun ft_scale_f32(value: Float32, factor: Float32): Float32
            extern "frogtest" fun ft_blend(a: Float, b: Float32, weight: Float): Float
            fun kernel(iterations: Int): Float {
                Float32 value = 1.5;
                Float32 factor = 1.25;
                Float total = 0.0;
                Int index = 0;
                while (index < iterations) {
                    value = ft_scale_f32(value, factor);
                    total = ft_blend(total, value, 0.5);
                    index += 1;
                }
                return total;
            }
            """, 12
        },
        // A void function and one with no parameters: state kept on the native side between calls.
        {
            """
            extern "frogtest" fun ft_reset(): Void
            extern "frogtest" fun ft_bump(by: Int)
            extern "frogtest" fun ft_counter(): Int
            fun kernel(iterations: Int): Int {
                ft_reset();
                Int index = 0;
                while (index < iterations) {
                    ft_bump(index * 2 + 1);
                    index += 1;
                }
                return ft_counter();
            }
            """, 30
        },
        // A Bool going in: C's one-byte bool, 0 or 1.
        {
            """
            extern "frogtest" fun ft_select(flag: Bool, whenTrue: Int, whenFalse: Int): Int
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int index = 0;
                while (index < iterations) {
                    total += ft_select(index % 3 == 0, index, 1);
                    index += 1;
                }
                return total;
            }
            """, 20
        },
        // Lists cross as a pointer and a length: read by the library, and written by it.
        {
            """
            extern "frogtest" fun ft_fill_squares(values: List<Int>): Int
            extern "frogtest" fun ft_sum_i64(values: List<Int>): Int
            extern "frogtest" fun ft_count_true(flags: List<Bool>): Int
            fun kernel(iterations: Int): Int {
                List<Int> values = [];
                Int index = 0;
                while (index < iterations) { values.add(0); index += 1; }
                Int filled = ft_fill_squares(values);
                List<Bool> flags = [true, false, true, true];
                return ft_sum_i64(values) * 100 + filled * 10 + ft_count_true(flags) + values[2];
            }
            """, 9
        },
        {
            """
            extern "frogtest" fun ft_sum_f64(values: List<Float>): Float
            extern "frogtest" fun ft_halve_all(values: List<Float>)
            fun kernel(iterations: Int): Float {
                List<Float> values = [0.5, 1.5, 2.25];
                Int index = 0;
                while (index < iterations) { values.add(0.75); index += 1; }
                ft_halve_all(values);
                return ft_sum_f64(values) + values[0];
            }
            """, 5
        },
        // Records by value as C structs. Two doubles is a homogeneous aggregate — passed and returned in
        // floating-point registers on arm64 and SSE registers on x64 — and the record is declared after the
        // externs that use it.
        {
            """
            extern "frogtest" fun ft_vec2_add(a: Vec2, b: Vec2): Vec2
            extern "frogtest" fun ft_vec2_dot(a: Vec2, b: Vec2): Float
            record Vec2 { x: Float, y: Float }
            fun kernel(iterations: Int): Float {
                var position = Vec2(x: 0.0, y: 1.0);
                var velocity = Vec2(x: 0.5, y: -0.25);
                Int index = 0;
                while (index < iterations) {
                    position = ft_vec2_add(position, velocity);
                    index += 1;
                }
                return ft_vec2_dot(position, velocity) + position.x;
            }
            """, 16
        },
        // Twenty-four bytes of mixed fields, a bool among them: too large for registers, so it is returned
        // through a hidden pointer, and on Windows passed through a hidden copy.
        {
            """
            record Item { id: Int, weight: Float, active: Bool }
            extern "frogtest" fun ft_item_bump(item: Item, by: Int): Item
            extern "frogtest" fun ft_item_score(item: Item): Int
            fun kernel(iterations: Int): Int {
                var item = Item(id: iterations, weight: 1.5, active: true);
                Int index = 0;
                while (index < 3) {
                    item = ft_item_bump(item, index + 1);
                    index += 1;
                }
                Int bonus = 0;
                if (item.weight > 10.0) { bonus = 500; }
                return ft_item_score(item) + bonus;
            }
            """, 7
        },
        // An empty list: the length is zero and the library must not touch the pointer.
        {
            """
            extern "frogtest" fun ft_sum_i64(values: List<Int>): Int
            fun kernel(iterations: Int): Int {
                List<Int> values = [];
                return ft_sum_i64(values) + iterations;
            }
            """, 3
        },
    };

    [Theory]
    [MemberData(nameof(Programs))]
    public void AnExternCallGivesTheSameAnswerOnEveryBackend(string source, long argument)
    {
        bool needsTestLibrary = source.Contains("\"frogtest\"", StringComparison.Ordinal);
        if (needsTestLibrary && library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile(source, host);

        string vm = RunOnVirtualMachine(module, host, argument);
        Assert.StartsWith("ok ", vm);
        Assert.Equal(vm, RunOnIl(module, host, argument));

        if (library.Compiler is null)
            return;
        Assert.Equal(vm, RunNatively(module, host, argument));
    }

    [Fact]
    public void ManyArgumentsSomeOnTheStackCrossTheBoundaryIntact()
    {
        // Ten integers of every width and sign and two floating-point values: more integer arguments than
        // any supported ABI has registers for, so the last ones are passed on the stack, where arm64 macOS
        // packs them by their natural size and every other platform gives each an 8-byte slot.
        if (library.LibraryPath is null)
            return;

        const string source = """
            extern "frogtest" fun ft_mix(a: Int8, b: Int16, c: Int32, d: Int, e: UInt8, f: UInt16, g: UInt32, h: Float32, i: Float, j: Bool, k: Int8, l: UInt16): Float
            fun kernel(iterations: Int): Float {
                Int8 a = -7;
                Int16 b = -300;
                Int32 c = -70000;
                UInt8 e = 250;
                UInt16 f = 65000;
                UInt32 g = 4000000000;
                Float32 h = 0.375;
                Int8 k = -128;
                UInt16 l = 1;
                return ft_mix(a, b, c, iterations, e, f, g, h, 2.5, iterations > 2, k, l);
            }
            """;
        FletHost host = library.CreateHost();
        BytecodeModule module = Compile(source, host);

        string vm = RunOnVirtualMachine(module, host, 5);
        Assert.Equal(FormatFloat(-7 - 300 - 70000 + 5 + 250 + 65000 + 4000000000.0 + 0.375 + 2.5 + 1 - 128 + 1), vm);
        Assert.Equal(vm, RunOnIl(module, host, 5));
        if (library.Compiler is not null)
            Assert.Equal(vm, RunNatively(module, host, 5));
    }

    [Fact]
    public void NarrowResultsAreExtendedAsTheirCTypeSays()
    {
        // A uint8_t of 255 is 255 and an int8_t of 0x80 is -128: a result read at the wrong width or with the
        // wrong extension is the classic FFI bug, and it only shows on values with the top bit set.
        if (library.LibraryPath is null)
            return;

        const string source = """
            extern "frogtest" fun ft_low_byte(value: UInt32): UInt8
            extern "frogtest" fun ft_negate_i8(value: Int8): Int8
            extern "frogtest" fun ft_swap_u16(value: UInt16): UInt16
            extern "frogtest" fun ft_add_i32(a: Int32, b: Int32): Int32
            fun kernel(iterations: Int): Int {
                UInt32 word = 4294967295;
                Int8 small = 127;
                UInt16 half = 65280;
                Int32 big = 2147483000;
                Int32 more = 600;
                Int low = ft_low_byte(word);
                Int negated = ft_negate_i8(small);
                Int swapped = ft_swap_u16(half);
                Int wrapped = ft_add_i32(big, more);
                return low * 1000000 + negated * 10000 + swapped + wrapped - iterations;
            }
            """;
        FletHost host = library.CreateHost();
        BytecodeModule module = Compile(source, host);

        // 255 * 1000000 + (-127) * 10000 + 0x00FF + (2147483000 + 600 wrapped in int32_t) - 1.
        long expected = 255L * 1000000 + -127L * 10000 + 0xFF + unchecked(2147483000 + 600) - 1;
        string vm = RunOnVirtualMachine(module, host, 1);
        Assert.Equal($"ok {expected}", vm);
        Assert.Equal(vm, RunOnIl(module, host, 1));
        if (library.Compiler is not null)
            Assert.Equal(vm, RunNatively(module, host, 1));
    }

    [Theory]
    [InlineData(5L, "ok 6")]
    [InlineData(3000000000L, "error FLET2005")]
    public void AnArgumentOutsideItsCTypeIsTheContractErrorNotAWrappedValue(long argument, string expected)
    {
        // An Int handed to an int32_t parameter is range-checked, never truncated: the virtual machine fails
        // the parameter contract with FLET2005, and the native binary checks the narrowing before the call
        // and fails with the same code. (The IL tier's checked conversion reports FLET2003 for every
        // exact-width contract, extern or not, so it is left out of the error case here.)
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "frogtest" fun ft_add_i32(a: Int32, b: Int32): Int32
            fun kernel(iterations: Int): Int { return ft_add_i32(iterations, 1); }
            """, host);

        Assert.Equal(expected, RunOnVirtualMachine(module, host, argument));
        if (expected.StartsWith("ok", StringComparison.Ordinal))
            Assert.Equal(expected, RunOnIl(module, host, argument));
        if (library.Compiler is not null)
            Assert.Equal(expected, RunNatively(module, host, argument));
    }

    [Fact]
    public void AnExternIsAFunctionValueAndTakesNamedArguments()
    {
        // An extern is an ordinary Froglet function whose body is the native call, so everything a function
        // can do it does: named arguments, defaults bound at the call site, and being passed as a value.
        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "m" fun pow(base: Float, exponent: Float = 2.0): Float
            fun apply(operation: fun(Float, Float): Float, value: Float): Float { return operation(value, 3.0); }
            fun kernel(iterations: Int): Float {
                return pow(exponent: 0.5, base: 16.0) + pow(3.0) + apply(pow, 2.0);
            }
            """, host);

        Assert.Equal(FormatFloat(4.0 + 9.0 + 8.0), RunOnVirtualMachine(module, host, 1));
        Assert.Equal(FormatFloat(4.0 + 9.0 + 8.0), RunOnIl(module, host, 1));
    }

    [Fact]
    public void ExternsNeedTheHostToAllowNativeLibraries()
    {
        // The host is the process a library is loaded into, so it is the host that has to opt in.
        FletHost strict = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        Assert.False(strict.AllowsNativeLibraries);

        FletCompilationResult result = FletCompilation
            .Create("extern \"m\" fun cos(x: Float): Float\nvar y = cos(0.0);", "strict.flet")
            .Compile(strict);

        Diagnostics.Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET1850", diagnostic.Code);
        Assert.Contains("AllowNativeLibraries", diagnostic.Message);
    }

    [Fact]
    public void AProjectHasToListEveryNativeLibraryItLoads()
    {
        // The project half of the opt-in: a dependency cannot start loading native code without the project
        // naming the library in froglet.fletproj.
        string directory = Directory.CreateTempSubdirectory("froglet-extern-project").FullName;
        try
        {
            string sourcePath = Path.Combine(directory, "main.flet");
            File.WriteAllText(sourcePath, "extern \"m\" fun cos(x: Float): Float\nvar y = cos(0.0);");
            File.WriteAllText(Path.Combine(directory, "froglet.fletproj"), "include std\n");
            FletHost host = library.CreateHost();

            FletCompilationResult refused = FletCompilation.Create(File.ReadAllText(sourcePath), sourcePath)
                .Compile(host);
            Diagnostics.Diagnostic diagnostic = Assert.Single(refused.Diagnostics);
            Assert.Equal("FLET1851", diagnostic.Code);
            Assert.Contains("native m", diagnostic.Message);

            File.WriteAllText(Path.Combine(directory, "froglet.fletproj"), "include std\nnative m\n");
            FletCompilationResult accepted = FletCompilation.Create(File.ReadAllText(sourcePath), sourcePath)
                .Compile(host);
            Assert.True(accepted.IsSuccess, string.Join(Environment.NewLine, accepted.Diagnostics));
            Assert.Equal(["m"], accepted.Manifest!.NativeLibraries);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("extern \"m\" fun f(x: String): Float", "FLET1852")]
    [InlineData("extern \"m\" fun f(x: Float): String", "FLET1852")]
    [InlineData("extern \"m\" fun f(x: Float?): Float", "FLET1852")]
    [InlineData("extern \"m\" fun f(x): Float", "FLET1852")]
    [InlineData("extern \"m\" fun f(x: List<Int32>): Float", "FLET1852")]
    [InlineData("extern \"m\" fun f(x: Float): List<Float>", "FLET1852")]
    [InlineData("extern \"m\" fun f(ref x: Float): Float", "FLET1855")]
    [InlineData("record Named { name: String }\nextern \"m\" fun f(x: Named): Float", "FLET1852")]
    [InlineData("record P { x: Float }\nrecord Q { p: P }\nextern \"m\" fun f(x: Float): Q", "FLET1852")]
    [InlineData("record E { }\nextern \"m\" fun f(x: E): Float", "FLET1852")]
    [InlineData("extern \"\" fun f(x: Float): Float", "FLET1853")]
    [InlineData("extern \"m\" fun f(x: Float): Float as \"not-a-symbol\"", "FLET1853")]
    [InlineData("extern \"m\" fun f(x: Float): Float { return x; }", "FLET1854")]
    [InlineData("fun outer() {\n    extern \"m\" fun f(x: Float): Float\n}", "FLET1854")]
    [InlineData("extern \"m\" fun a(x: Float): Float as \"cos\"\nextern \"m\" fun b(x: Float32): Float32 as \"cos\"", "FLET1856")]
    public void AnExternTheBackendsCouldNotAgreeOnIsACompileError(string source, string code)
    {
        FletCompilationResult result = FletCompilation.Create(source, "invalid.flet").Compile(library.CreateHost());

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    [Fact]
    public void ExternIsAContextualKeywordSoExistingNamesStillWork()
    {
        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            fun kernel(iterations: Int): Int {
                Int extern = iterations * 2;
                return extern + 1;
            }
            """, host);
        Assert.Equal("ok 7", RunOnVirtualMachine(module, host, 3));
    }

    [Fact]
    public void AMissingLibraryOrSymbolIsARuntimeErrorNotACrash()
    {
        // Resolution is lazy, so a program that declares an extern it never calls runs anywhere; the call is
        // where a missing library or symbol becomes a Froglet error, with the same code on both backends.
        FletHost host = library.CreateHost();
        BytecodeModule missingLibrary = Compile("""
            extern "froglet_no_such_library" fun nothing(x: Int): Int
            fun kernel(iterations: Int): Int { return nothing(iterations); }
            """, host);
        Assert.Equal("error FLET3102", RunOnVirtualMachine(missingLibrary, host, 1));
        Assert.Equal("error FLET3102", RunOnIl(missingLibrary, host, 1));

        BytecodeModule missingSymbol = Compile("""
            extern "m" fun froglet_no_such_symbol(x: Float): Float
            fun kernel(iterations: Int): Float { return froglet_no_such_symbol(1.0); }
            """, host);
        Assert.Equal("error FLET3103", RunOnVirtualMachine(missingSymbol, host, 1));
        Assert.Equal("error FLET3103", RunOnIl(missingSymbol, host, 1));

        BytecodeModule unused = Compile("""
            extern "froglet_no_such_library" fun nothing(x: Int): Int
            fun kernel(iterations: Int): Int { return iterations + 1; }
            """, host);
        Assert.Equal("ok 2", RunOnVirtualMachine(unused, host, 1));
    }

    [Fact]
    public void AModuleRunOnAHostThatDoesNotAllowNativeCodeFailsWithACode()
    {
        // Compiled where native libraries are allowed, executed where they are not: the runtime refuses at
        // the call rather than trusting the compiler's earlier check.
        FletHost permissive = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "m" fun cos(x: Float): Float
            fun kernel(iterations: Int): Float { return cos(0.0); }
            """, permissive);
        FletHost strict = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();

        Assert.Equal("error FLET3101", RunOnVirtualMachine(module, strict, 1));
        Assert.Equal("error FLET3101", RunOnIl(module, strict, 1));
    }

    [Fact]
    public void TheCBackendDeclaresEachSymbolOnceAndReportsWhatToLink()
    {
        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "m" fun cos(x: Float): Float
            extern "m" fun cosine(x: Float): Float as "cos"
            extern "frogtest" fun ft_mul_i64(a: Int, b: Int): Int
            fun kernel(iterations: Int): Int {
                Float c = cos(0.0) + cosine(0.0);
                return ft_mul_i64(iterations, 2);
            }
            """, host);

        FletCCompilationResult emitted = new FletCCompiler(module, host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Equal(1, CountOccurrences(emitted.Source!, "double cos(double);"));
        Assert.Contains("int64_t ft_mul_i64(int64_t, int64_t);", emitted.Source);
        Assert.Equal(["m", "frogtest"], emitted.NativeLibraries);

        IReadOnlyList<string> link = host.NativeLibraries!.GetLinkerArguments(emitted.NativeLibraries);
        Assert.Equal("-lm", link[0]);
        if (library.LibraryPath is not null)
            Assert.Equal(library.LibraryPath, link[1]);
    }

    [Fact]
    public void ARecordPassedToANativeFunctionIsNeverAllocatedNatively()
    {
        // The record crosses as its value struct, built from the fields a virtual record is held in and read
        // back into fields on return, so a loop advancing a position through a C function allocates nothing.
        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            record Vec2 { x: Float, y: Float }
            extern "frogtest" fun ft_vec2_add(a: Vec2, b: Vec2): Vec2
            fun kernel(iterations: Int): Float {
                var position = Vec2(x: 0.0, y: 0.0);
                Int index = 0;
                while (index < iterations) {
                    position = ft_vec2_add(position, Vec2(x: 1.0, y: 2.0));
                    index += 1;
                }
                return position.x + position.y;
            }
            """, host);

        FletCCompilationResult emitted = new FletCCompiler(module, host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Contains("flet_record_0_value ft_vec2_add(flet_record_0_value, flet_record_0_value);", emitted.Source);
        Assert.DoesNotContain("froglet_record_new", emitted.Source);
    }

    [Fact]
    public void ALogicalLibraryNameIsProbedByThePlatformsConventions()
    {
        FletNativeLibraries libraries = new FletHostBuilder()
            .AllowNativeLibraries(options => options.AddSearchDirectory("/opt/frog/lib"))
            .Build()
            .NativeLibraries!;

        IReadOnlyList<string> candidates = libraries.GetCandidates("sqlite3");
        string expected = OperatingSystem.IsWindows() ? "sqlite3.dll"
            : OperatingSystem.IsMacOS() ? "libsqlite3.dylib"
            : "libsqlite3.so";
        Assert.Equal(Path.Combine(Path.GetFullPath("/opt/frog/lib"), expected), candidates[0]);
        Assert.Contains(expected, candidates);
        Assert.Single(libraries.GetCandidates("m"));
        Assert.Equal(Path.GetFullPath("/tmp/libx.so"), libraries.GetCandidates("libx.so", "/tmp")[0]);
    }

    private static int CountOccurrences(string text, string value)
    {
        int count = 0;
        for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static BytecodeModule Compile(string source, FletHost host)
    {
        FletCompilationResult compilation = FletCompilation.Create(source, "extern.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    private static string FormatFloat(double value) => $"ok f{BitConverter.DoubleToUInt64Bits(value):X16}";

    private static string Format(FletValue value) => value.Kind switch
    {
        FletValueKind.Integer => $"ok {value.AsInteger()}",
        FletValueKind.Float => FormatFloat(value.AsFloat()),
        FletValueKind.Bool => $"ok b{(value.AsBoolean() ? 1 : 0)}",
        _ => $"ok {value.Kind}"
    };

    private static string RunOnVirtualMachine(BytecodeModule module, FletHost host, long argument)
    {
        using FletVirtualMachine machine = new(module, host);
        FletExecutionResult initialization = machine.Execute();
        if (!initialization.IsSuccess)
            return $"error {initialization.Error?.Code}";
        FletExecutionResult call = machine.InvokeFunction("kernel", [FletValue.FromInteger(argument)]);
        return call.IsSuccess ? Format(call.Value) : $"error {call.Error?.Code}";
    }

    private static string RunOnIl(BytecodeModule module, FletHost host, long argument)
    {
        FletIlCompilationResult compiled = new FletIlCompiler(module, host).CompileFunction("kernel");
        Assert.True(compiled.IsSuccess, compiled.FailureReason);
        try
        {
            object? result = compiled.Function!.Invoke(argument);
            return result switch
            {
                long integer => $"ok {integer}",
                double number => FormatFloat(number),
                bool flag => $"ok b{(flag ? 1 : 0)}",
                _ => $"ok {result}"
            };
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            return $"error {IlDynamicOperations.GetExceptionValue(exception.InnerException).AsError().Code}";
        }
    }

    private string RunNatively(BytecodeModule module, FletHost host, long argument)
    {
        FletCCompilationResult emitted = new FletCCompiler(module, host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());

        string returnType = module.Functions.First(function => function.Name == "kernel").ReturnTypeName switch
        {
            "Float" => "double",
            "Bool" => "bool",
            _ => "int64_t"
        };
        string print = returnType switch
        {
            "double" => """
                uint64_t bits; memcpy(&bits, &result, sizeof bits);
                printf("ok f%016llX", (unsigned long long)bits);
                """,
            "bool" => "printf(\"ok b%d\", result ? 1 : 0);",
            _ => "printf(\"ok %lld\", (long long)result);"
        };

        string work = Directory.CreateTempSubdirectory("froglet-extern-c").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "kernel.c"), emitted.Source!);
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                #include <stdlib.h>
                #include <string.h>
                {{returnType}} {{emitted.EntryPointName}}(int64_t, FrogletStatus *);
                int main(int argc, char **argv) {
                    (void)argc;
                    FrogletStatus status = FROGLET_OK;
                    {{returnType}} result = {{emitted.EntryPointName}}(atoll(argv[1]), &status);
                    if (froglet_live_cells != 0) {
                        printf("leaked %llu", (unsigned long long)froglet_live_cells);
                        return 0;
                    }
                    froglet_pool_drain();
                    if (status.code != NULL) {
                        printf("error %s", status.code);
                        return 0;
                    }
                    {{print}}
                    return 0;
                }
                """);

            string binary = Path.Combine(work, "kernel");
            List<string> arguments =
            [
                "-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g",
                "-fsanitize=address,undefined", "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                Path.Combine(work, "kernel.c"), Path.Combine(work, "froglet-rt.c"),
                Path.Combine(work, "main.c"), "-o", binary
            ];
            // What the unit calls decides what it links: -lm for libm, the test library's own file.
            arguments.AddRange(host.NativeLibraries!.GetLinkerArguments(emitted.NativeLibraries));
            arguments.Add("-lm");
            (int exitCode, string _, string error) build = TestLibrary.Execute(library.Compiler!, arguments, work);
            Assert.True(build.exitCode == 0,
                $"The emitted C did not compile:{Environment.NewLine}{build.error}{Environment.NewLine}{emitted.Source}");

            (int exitCode, string output, string error) run = TestLibrary.Execute(binary, [argument.ToString()], work);
            Assert.True(run.exitCode == 0, $"The native binary failed:{Environment.NewLine}{run.error}");
            return run.output.Trim();
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temporary directory is not a test failure.
            }
        }
    }

    /// <summary>
    /// The native library under test, compiled once per test run with the system C compiler — the C side of
    /// the boundary written as any C library would be, with nothing Froglet-specific in it.
    /// </summary>
    public sealed class TestLibrary : IDisposable
    {
        private const string Source = """
            #include <stdbool.h>
            #include <stddef.h>
            #include <stdint.h>

            #if defined(_WIN32)
            #define FT_EXPORT __declspec(dllexport)
            #else
            #define FT_EXPORT __attribute__((visibility("default")))
            #endif

            FT_EXPORT int32_t ft_add_i32(int32_t a, int32_t b) { return (int32_t)((uint32_t)a + (uint32_t)b); }
            FT_EXPORT int64_t ft_mul_i64(int64_t a, int64_t b) { return a * b; }
            FT_EXPORT bool ft_is_even(int64_t value) { return value % 2 == 0; }
            FT_EXPORT uint8_t ft_low_byte(uint32_t value) { return (uint8_t)(value & 0xFFu); }
            FT_EXPORT int8_t ft_negate_i8(int8_t value) { return (int8_t)-value; }
            FT_EXPORT uint16_t ft_swap_u16(uint16_t value) { return (uint16_t)((value << 8) | (value >> 8)); }
            FT_EXPORT float ft_scale_f32(float value, float factor) { return value * factor; }
            FT_EXPORT double ft_blend(double a, float b, double weight) { return a * (1.0 - weight) + (double)b * weight; }
            FT_EXPORT int64_t ft_select(bool flag, int64_t when_true, int64_t when_false) {
                return flag ? when_true : when_false;
            }

            static int64_t counter;
            FT_EXPORT void ft_reset(void) { counter = 0; }
            FT_EXPORT void ft_bump(int64_t by) { counter += by; }
            FT_EXPORT int64_t ft_counter(void) { return counter; }

            FT_EXPORT double ft_mix(int8_t a, int16_t b, int32_t c, int64_t d, uint8_t e, uint16_t f, uint32_t g,
                                    float h, double i, bool j, int8_t k, uint16_t l) {
                return (double)a + b + c + (double)d + e + f + (double)g + h + i + (j ? 1 : 0) + k + l;
            }

            FT_EXPORT int64_t ft_fill_squares(int64_t *values, size_t count) {
                for (size_t index = 0; index < count; index++) values[index] = (int64_t)(index * index);
                return (int64_t)count;
            }
            FT_EXPORT int64_t ft_sum_i64(const int64_t *values, size_t count) {
                int64_t total = 0;
                for (size_t index = 0; index < count; index++) total += values[index];
                return total;
            }
            FT_EXPORT int64_t ft_count_true(const bool *flags, size_t count) {
                int64_t total = 0;
                for (size_t index = 0; index < count; index++) total += flags[index] ? 1 : 0;
                return total;
            }
            FT_EXPORT double ft_sum_f64(const double *values, size_t count) {
                double total = 0.0;
                for (size_t index = 0; index < count; index++) total += values[index];
                return total;
            }
            FT_EXPORT void ft_halve_all(double *values, size_t count) {
                for (size_t index = 0; index < count; index++) values[index] /= 2.0;
            }

            typedef struct { double x; double y; } ft_vec2;
            FT_EXPORT ft_vec2 ft_vec2_add(ft_vec2 a, ft_vec2 b) { ft_vec2 sum = { a.x + b.x, a.y + b.y }; return sum; }
            FT_EXPORT double ft_vec2_dot(ft_vec2 a, ft_vec2 b) { return a.x * b.x + a.y * b.y; }

            typedef struct { int64_t id; double weight; bool active; } ft_item;
            FT_EXPORT ft_item ft_item_bump(ft_item item, int64_t by) {
                item.id += by;
                item.weight *= 2.0;
                item.active = !item.active;
                return item;
            }
            FT_EXPORT int64_t ft_item_score(ft_item item) { return item.id * 10 + (item.active ? 1 : 0); }
            """;

        private readonly string _directory;

        public TestLibrary()
        {
            Compiler = FindCCompiler();
            _directory = Directory.CreateTempSubdirectory("froglet-extern-lib").FullName;
            if (Compiler is null)
                return;

            string fileName = OperatingSystem.IsWindows() ? "frogtest.dll"
                : OperatingSystem.IsMacOS() ? "libfrogtest.dylib"
                : "libfrogtest.so";
            string path = Path.Combine(_directory, fileName);
            File.WriteAllText(Path.Combine(_directory, "frogtest.c"), Source);
            List<string> arguments =
            [
                "-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-shared", "-fPIC",
                Path.Combine(_directory, "frogtest.c"), "-o", path
            ];
            // The binary that links it records this name and loads it from there when it runs.
            if (OperatingSystem.IsMacOS())
                arguments.AddRange(["-install_name", path]);
            (int exitCode, string _, string error) = Execute(Compiler, arguments, _directory);
            if (exitCode != 0)
                throw new InvalidOperationException($"The test library did not compile:{Environment.NewLine}{error}");
            LibraryPath = path;
        }

        /// <summary>The system C compiler, or null when the machine has none.</summary>
        public string? Compiler { get; }

        /// <summary>The compiled library, or null without a C compiler.</summary>
        public string? LibraryPath { get; }

        /// <summary>A host that allows native libraries and maps the test library's logical name to its file.</summary>
        public FletHost CreateHost() => new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AllowNativeLibraries(options =>
            {
                if (LibraryPath is not null)
                    options.Map("frogtest", LibraryPath);
            })
            .Build();

        public void Dispose()
        {
            // The library stays loaded in this process for its lifetime, as every native library does, so on
            // Windows its file cannot be deleted; a leftover temporary directory is not a failure.
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        internal static (int ExitCode, string Output, string Error) Execute(
            string file, IEnumerable<string> arguments, string workingDirectory)
        {
            ProcessStartInfo info = new(file)
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (string argument in arguments)
                info.ArgumentList.Add(argument);

            using Process process = Process.Start(info)
                ?? throw new InvalidOperationException($"'{file}' could not be started.");
            Task<string> error = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, output, error.Result);
        }

        private static string? FindCCompiler()
        {
            foreach (string candidate in (string[])["clang", "gcc", "cc"])
            {
                try
                {
                    if (Execute(candidate, ["--version"], Path.GetTempPath()).ExitCode == 0)
                        return candidate;
                }
                catch (Exception exception) when (
                    exception is System.ComponentModel.Win32Exception or InvalidOperationException
                        or FileNotFoundException)
                {
                    // Not installed, or not executable here; try the next one.
                }
            }

            return null;
        }
    }
}
