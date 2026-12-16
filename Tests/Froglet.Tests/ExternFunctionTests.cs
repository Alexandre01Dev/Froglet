using Froglet.ProjectSystem;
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
        // An extern overload set: one Froglet name over three C symbols, chosen by the arguments' types.
        {
            """
            record Vec2 { x: Float, y: Float }
            extern "frogtest" fun combine(a: Vec2, b: Vec2): Float as "ft_vec2_dot"
            extern "frogtest" fun combine(a: Int, b: Int): Int as "ft_mul_i64"
            extern "frogtest" fun combine(flag: Bool, whenTrue: Int, whenFalse: Int): Int as "ft_select"
            fun kernel(iterations: Int): Float {
                var v = Vec2(x: 1.5, y: 2.0);
                Int product = combine(iterations, 3);
                Int selected = combine(iterations % 2 == 0, 10, 20);
                return combine(v, v) + product + selected;
            }
            """, 7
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
        // A List<Float32> is a float array natively, the shape a vertex buffer has: written by the library,
        // then iterated, indexed and assigned in Froglet. The values are exact in float, so the virtual
        // machine (which keeps a Float32 as a double) and the float-storing backends agree bit for bit.
        {
            """
            extern "frogtest" fun ft_fill_ramp_f32(values: List<Float32>, step: Float32)
            extern "frogtest" fun ft_sum_f32(values: List<Float32>): Float
            fun kernel(iterations: Int): Float {
                List<Float32> values = [0.0, 0.0];
                Int index = 0;
                while (index < iterations) { values.add(0.5); index += 1; }
                ft_fill_ramp_f32(values, 0.25);
                Float total = 0.0;
                for (value in values) { total = total + value; }
                Float32 third = values[3];
                values[0] = third;
                if (values[1] < 0.3) { total = total + 1000.0; }
                return total * 100.0 + ft_sum_f32(values) + values[0];
            }
            """, 6
        },
        // A List<UInt8> is a byte buffer: a literal, appends in a loop, the library rewriting every byte, and
        // the bytes read back, compared and searched at their own width.
        {
            """
            extern "frogtest" fun ft_invert_u8(bytes: List<UInt8>)
            extern "frogtest" fun ft_sum_u8(bytes: List<UInt8>): Int
            fun kernel(iterations: Int): Int {
                List<UInt8> bytes = [0, 1, 254, 255];
                Int index = 0;
                while (index < iterations) { bytes.add(200); index += 1; }
                ft_invert_u8(bytes);
                UInt8 first = bytes[0];
                Int total = 0;
                for (value in bytes) { total += value; }
                if (bytes[0] > 254) {
                    if (bytes.contains(55)) { total += 1000000; }
                }
                return ft_sum_u8(bytes) * 10000 + total + first + bytes.indexOf(55) * 7;
            }
            """, 5
        },
        // The other integer widths as arrays: int16_t and int32_t elements, negative ones among them.
        {
            """
            extern "frogtest" fun ft_sum_i32(values: List<Int32>): Int
            extern "frogtest" fun ft_negate_i16(values: List<Int16>)
            fun kernel(iterations: Int): Int {
                List<Int32> wide = [-2147483648, 2147483647, -7];
                List<Int16> narrow = [-32768, 300, 1];
                Int16 step = -2;
                Int index = 0;
                while (index < iterations) { narrow.add(step); index += 1; }
                ft_negate_i16(narrow);
                Int total = 0;
                for (value in narrow) { total += value; }
                Int16 last = narrow[narrow.length - 1];
                return ft_sum_i32(wide) + total * 1000 + last;
            }
            """, 4
        },
        // Records of exact-width fields are the C structs a renderer passes: four bytes of colour, three
        // floats of a vector, passed and returned by value and read as numbers afterwards.
        {
            """
            record Color { r: UInt8, g: UInt8, b: UInt8, a: UInt8 }
            record Vec3f { x: Float32, y: Float32, z: Float32 }
            extern "frogtest" fun ft_color_mix(a: Color, b: Color): Color
            extern "frogtest" fun ft_color_pack(color: Color): UInt32
            extern "frogtest" fun ft_vec3f_cross(a: Vec3f, b: Vec3f): Vec3f
            extern "frogtest" fun ft_vec3f_dot(a: Vec3f, b: Vec3f): Float32
            fun kernel(iterations: Int): Int {
                var mixed = ft_color_mix(Color(r: 255, g: 0, b: iterations, a: 128), Color(r: 1, g: 255, b: 20, a: 64));
                var axis = ft_vec3f_cross(Vec3f(x: 1.0, y: 0.0, z: 0.0), Vec3f(x: 0.0, y: 2.0, z: 0.5));
                Int packed = ft_color_pack(mixed);
                Int bonus = 0;
                if (axis.z > 1.5) {
                    if (mixed.a == 96) { bonus = 7; }
                }
                Float32 dot = ft_vec3f_dot(axis, Vec3f(x: 4.0, y: 1.0, z: 1.0));
                Int scaled = 0;
                if (dot < 0.0) { scaled = 1; }
                return packed + mixed.r * 1000 + mixed.b + bonus + scaled;
            }
            """, 10
        },
        // A list of exact-width records is an array of the C structs, element by element.
        {
            """
            record Color { r: UInt8, g: UInt8, b: UInt8, a: UInt8 }
            extern "frogtest" fun ft_color_pack(color: Color): UInt32
            fun brighten(color: Color): Color { return color with { r: 255 }; }
            fun kernel(iterations: Int): Int {
                List<Color> palette = [];
                Int index = 0;
                while (index < iterations) {
                    UInt8 shade = index * 10;
                    palette.add(Color(r: shade, g: shade, b: 3, a: 255));
                    index += 1;
                }
                Int total = 0;
                for (color in palette) { total += ft_color_pack(brighten(color)) % 1000003; }
                return total + palette[2].g;
            }
            """, 8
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
        // the parameter contract with FLET2005, and the typed IL tier and the native binary check the
        // narrowing before the call and fail with the same code.
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "frogtest" fun ft_add_i32(a: Int32, b: Int32): Int32
            fun kernel(iterations: Int): Int { return ft_add_i32(iterations, 1); }
            """, host);

        Assert.Equal(expected, RunOnVirtualMachine(module, host, argument));
        Assert.Equal(expected, RunOnIl(module, host, argument));
        if (library.Compiler is not null)
            Assert.Equal(expected, RunNatively(module, host, argument));
    }

    [Theory]
    [InlineData(10L, "ok")]
    [InlineData(300L, "error FLET2005")]
    public void AnExactWidthFieldOutOfRangeIsTheContractErrorNatively(long argument, string expected)
    {
        // A UInt8 field is a uint8_t natively, so 300 must fail the field's contract with the virtual
        // machine's FLET2005 before the struct is built, never wrap to 44 on its way to the library.
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            record Color { r: UInt8, g: UInt8, b: UInt8, a: UInt8 }
            extern "frogtest" fun ft_color_pack(color: Color): UInt32
            fun kernel(iterations: Int): Int { return ft_color_pack(Color(r: iterations, g: 1, b: 2, a: 3)); }
            """, host);

        string vm = RunOnVirtualMachine(module, host, argument);
        Assert.StartsWith(expected, vm);
        if (library.Compiler is not null)
            Assert.Equal(vm, RunNatively(module, host, argument));
    }

    [Fact]
    public void AUInt64TheVirtualMachineCannotHoldIsAnOverflowOnEveryBackend()
    {
        // The library writes UINT64_MAX into a List<UInt64>. A Froglet integer is 64 signed bits, so the
        // virtual machine reports FLET2003 when the list is copied back, and the native binary checks the
        // same elements after the call rather than carry a value no other backend could.
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "frogtest" fun ft_fill_u64(values: List<UInt64>, value: Int)
            fun kernel(iterations: Int): Int {
                List<UInt64> values = [1, 2, 3];
                ft_fill_u64(values, iterations);
                return values.length;
            }
            """, host);

        Assert.Equal("ok 3", RunOnVirtualMachine(module, host, 5));
        Assert.Equal("ok 3", RunOnIl(module, host, 5));
        Assert.Equal("error FLET2003", RunOnVirtualMachine(module, host, -1));
        Assert.Equal("error FLET2003", RunOnIl(module, host, -1));
        if (library.Compiler is null)
            return;
        Assert.Equal("ok 3", RunNatively(module, host, 5));
        Assert.Equal("error FLET2003", RunNatively(module, host, -1));
    }

    [Fact]
    public void AByteListBesideScalarArgumentsGetsWhatTheLibraryWrites()
    {
        // A List<UInt8> held at its own width goes to the library as its own array, with scalars after it and
        // before it: every element is the value the library wrote, and the sum is the bytes', not the count's.
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "frogtest" fun ft_fill_u8(bytes: List<UInt8>, value: UInt8)
            extern "frogtest" fun ft_scale_sum_u8(factor: Int, bytes: List<UInt8>): Int
            fun kernel(iterations: Int): Int {
                List<UInt8> bytes = [1, 2, 3, 4, 5];
                Int before = ft_scale_sum_u8(10, bytes);
                ft_fill_u8(bytes, iterations);
                Int first = bytes[0];
                Int last = bytes[4];
                return before * 1000000 + ft_scale_sum_u8(2, bytes) * 1000 + first * 10 + last;
            }
            """, host);

        // before 15 * 10 = 150; after five 9s, 45 * 2 = 90; first and last 9.
        Assert.Equal("ok 150090099", RunOnVirtualMachine(module, host, 9));
        Assert.Equal("ok 150090099", RunOnIl(module, host, 9));
        if (library.Compiler is null)
            return;
        Assert.Equal("ok 150090099", RunNatively(module, host, 9));
    }

    [Theory]
    [InlineData(200L, "ok 201")]
    [InlineData(300L, "error FLET2005")]
    public void AListElementOutsideItsCTypeIsTheContractErrorNotAWrappedByte(long argument, string expected)
    {
        // `add` stores 300 in a List<UInt8> on the virtual machine, and the list's contract does not look at
        // element widths, so the width is checked where each element becomes a uint8_t: FLET2005, as for a
        // scalar argument, rather than the 44 a cast would hand the library.
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "frogtest" fun ft_sum_u8(bytes: List<UInt8>): Int
            fun kernel(iterations: Int): Int {
                List<UInt8> bytes = [1];
                bytes.add(iterations);
                return ft_sum_u8(bytes);
            }
            """, host);

        Assert.Equal(expected, RunOnVirtualMachine(module, host, argument));
        Assert.Equal(expected, RunOnIl(module, host, argument));
    }

    [Theory]
    [InlineData("UInt8", "ft_sum_u8", "fun ft_sum_u8(bytes: List<UInt8>): Int", -1L, "ok 0")]
    [InlineData("UInt8", "ft_sum_u8", "fun ft_sum_u8(bytes: List<UInt8>): Int", 256L, "ok 0")]
    [InlineData("Int16", "ft_negate_i16", "fun ft_negate_i16(values: List<Int16>)", 32768L, "ok 0")]
    [InlineData("Int16", "ft_negate_i16", "fun ft_negate_i16(values: List<Int16>)", -32768L, "ok 4")]
    [InlineData("Int32", "ft_sum_i32", "fun ft_sum_i32(values: List<Int32>): Int", -2147483649L, "ok 0")]
    [InlineData("Int32", "ft_sum_i32", "fun ft_sum_i32(values: List<Int32>): Int", 2147483647L, "ok 4")]
    public void AnIntListIsCheckedElementByElementAndTheFirstMisfitIsNamed(
        string elementType, string function, string signature, long misfit, string fits)
    {
        // An Int list crosses in one copy per width; the range is still each element's, and the first element
        // outside it is the error, with its own index and value: here the third of five, after two that fit.
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile($$"""
            extern "frogtest" {{signature}}
            fun kernel(iterations: Int): Int {
                List<{{elementType}}> values = [1, 2];
                values.add(iterations);
                values.add(iterations);
                values.add(3);
                {{function}}(values);
                return values.length - 1;
            }
            """, host);

        using FletVirtualMachine machine = new(module, host);
        Assert.True(machine.Execute().IsSuccess);
        FletExecutionResult call = machine.InvokeFunction("kernel", [FletValue.FromInteger(misfit)]);
        if (fits == "ok 4")
        {
            Assert.True(call.IsSuccess, call.Error?.ToString());
            Assert.Equal(fits, RunOnIl(module, host, misfit));
            return;
        }
        Assert.False(call.IsSuccess);
        Assert.Equal("FLET2005", call.Error!.Code);
        Assert.Equal(
            $"Extern function '{function}' was given a 'List<{elementType}>' whose element 2 is {misfit}, " +
            "outside its C type.",
            call.Error.Message);
        Assert.Equal("error FLET2005", RunOnIl(module, host, misfit));
    }

    [Fact]
    public void AnIntListWrittenBackByTheLibraryKeepsItsVersion()
    {
        // What the library writes through the pointer is not a Froglet mutation: an iteration that was over
        // the list when the call was made goes on without FLET3001, on the bulk read-back as element by element.
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "frogtest" fun ft_negate_i16(values: List<Int16>)
            fun kernel(iterations: Int): Int {
                List<Int16> values = [1, -2, 300];
                Int total = 0;
                for (value in values) {
                    ft_negate_i16(values);
                    total = total * 1000 + value + 500;
                }
                return total * 10 + iterations;
            }
            """, host);

        string vm = RunOnVirtualMachine(module, host, 7);
        Assert.Equal("ok 5015028007", vm);
        Assert.Equal(vm, RunOnIl(module, host, 7));
    }

    [Fact]
    public void ABoolALibraryWroteAsAnyNonZeroByteIsTrueAndCrossesBackAsOne()
    {
        // A List<Bool> held as bools is handed to the library as it is. What the library writes there must still
        // read as a Froglet Bool, and cross the next call as the 1 a C bool is, as when it was copied element by
        // element. (Natively the list is the C array itself, so the byte stays 2: C leaves that to the library.)
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "frogtest" fun ft_mark_flags(flags: List<Bool>)
            extern "frogtest" fun ft_count_ones(flags: List<Bool>): Int
            fun kernel(iterations: Int): Int {
                List<Bool> flags = [false, false, false, false, false, false];
                ft_mark_flags(flags);
                Int total = 0;
                for (flag in flags) { if (flag == true) { total += 1; } }
                if (flags[0] == flags[3]) { total += 10; }
                if (flags.contains(true)) { total += 100; }
                return total + flags.indexOf(true) * 1000 + ft_count_ones(flags) * 10000;
            }
            """, host);

        Assert.Equal("ok 20112", RunOnVirtualMachine(module, host, 1));
        Assert.Equal("ok 20112", RunOnIl(module, host, 1));
    }

    [Fact]
    public void EveryBoolListOfOneCallIsReadBackAsBools()
    {
        // Two lists held as bools in one call are both handed over as they are, and both are read back as Bools.
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "frogtest" fun ft_mark_both(first: List<Bool>, second: List<Bool>)
            extern "frogtest" fun ft_count_ones(flags: List<Bool>): Int
            fun kernel(iterations: Int): Int {
                List<Bool> first = [false, false, false, false];
                List<Bool> second = [false, false, false];
                ft_mark_both(first, second);
                return ft_count_ones(first) * 10 + ft_count_ones(second);
            }
            """, host);

        Assert.Equal("ok 21", RunOnVirtualMachine(module, host, 1));
        Assert.Equal("ok 21", RunOnIl(module, host, 1));
    }

    [Fact]
    public void WhatALibraryWritesInAListBeingIteratedIsNotAMutation()
    {
        // The library writes the list's own array, which moves no version: the loop goes on, and each element is
        // read as the library left it.
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "frogtest" fun ft_invert_u8(bytes: List<UInt8>)
            fun kernel(iterations: Int): Int {
                List<UInt8> bytes = [1, 2, 3];
                Int total = 0;
                for (value in bytes) { ft_invert_u8(bytes); total += value; }
                return total * 1000 + bytes[0];
            }
            """, host);

        Assert.Equal("ok 257254", RunOnVirtualMachine(module, host, 1));
        Assert.Equal("ok 257254", RunOnIl(module, host, 1));
    }

    [Theory]
    [InlineData(5L, "ok 6")]
    [InlineData(300L, "error FLET2005")]
    public void ARefListIsItsElementsAloneWhateverItsForm(long first, string expected)
    {
        // `ref bytes: List<UInt8>` is one pointer and no count. A list held as bytes is that pointer; one that had to
        // widen to hold 300 is checked element by element, as before.
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "frogtest" fun ft_zero_first(ref bytes: List<UInt8>)
            fun kernel(iterations: Int): Int {
                List<UInt8> bytes = [1, 6];
                bytes[0] = 7;
                bytes.add(iterations);
                ft_zero_first(ref bytes);
                return bytes[0] + bytes[1] + bytes.length - 3;
            }
            """, host);

        Assert.Equal(expected, RunOnVirtualMachine(module, host, first));
        Assert.Equal(expected, RunOnIl(module, host, first));
    }

    [Fact]
    public void AListPassedTwiceIsOneArrayToTheLibraryAndAnEmptyListIsNoArray()
    {
        // Natively a list is its C array, so a library given one list twice reads what it wrote through the other
        // parameter. An empty list is a null pointer, at the C width or checked element by element (UInt64), and a
        // UInt64 list is copied element by element in and out.
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "frogtest" fun ft_second_plus_one(first: List<UInt8>, second: List<UInt8>)
            extern "frogtest" fun ft_is_null_u8(bytes: List<UInt8>): Int
            extern "frogtest" fun ft_is_null_u64(values: List<UInt64>): Int
            extern "frogtest" fun ft_sum_u64(values: List<UInt64>): Int
            fun kernel(iterations: Int): Int {
                List<UInt8> bytes = [1, 2];
                ft_second_plus_one(bytes, bytes);
                List<UInt8> noBytes = [];
                List<UInt64> none = [];
                List<UInt64> wide = [7, 20];
                return bytes[0] + ft_is_null_u8(noBytes) * 10 + ft_is_null_u64(none) * 100 + ft_sum_u64(wide) * 1000;
            }
            """, host);

        Assert.Equal("ok 27113", RunOnVirtualMachine(module, host, 1));
        Assert.Equal("ok 27113", RunOnIl(module, host, 1));
    }

    [Theory]
    [InlineData(20L, "ok 27")]
    [InlineData(-1L, "error FLET2005")]
    public void AListOfUInt64TheHostBuiltIsCopiedAndSignChecked(long element, string expected)
    {
        // A list the host builds from values is held in the general form, and a UInt64 parameter has no list form
        // of its own width either. Such a list must be copied and each element checked for a sign, never pinned
        // as if the general form were already the C array.
        if (library.LibraryPath is null)
            return;

        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            extern "frogtest" fun ft_sum_u64(values: List<UInt64>): Int
            fun kernel(values: List<UInt64>): Int {
                return ft_sum_u64(values);
            }
            """, host);
        FletList values = new(1, [FletValue.FromInteger(7), FletValue.FromInteger(element)]);
        Assert.Equal(FletListForm.General, values.Form);

        using FletVirtualMachine machine = new(module, host);
        Assert.True(machine.Execute().IsSuccess);
        FletExecutionResult call = machine.InvokeFunction("kernel", [FletValue.FromList(values)]);
        Assert.Equal(expected, call.IsSuccess ? Format(call.Value) : $"error {call.Error?.Code}");
    }

    [Fact]
    public void AnAppendTheVirtualMachineLeavesUncheckedIsRefusedNatively()
    {
        // `add` stores what it is given on the virtual machine, so a List<UInt8> there can hold 300. A
        // uint8_t array cannot, and a range check would fail where the interpreter succeeds, so the C
        // backend refuses the function rather than disagree; a constant that fits is accepted.
        FletHost host = library.CreateHost();
        BytecodeModule module = Compile("""
            fun widen(value: Int): Int { List<UInt8> bytes = [1]; bytes.add(value); return bytes.length; }
            fun constant(value: Int): Int { List<UInt8> bytes = [1]; bytes.add(255); return bytes.length + value; }
            fun kernel(iterations: Int): Int { return widen(iterations) + constant(iterations); }
            """, host);

        Assert.Equal("ok 304", RunOnVirtualMachine(module, host, 300));
        FletCCompilationResult refused = new FletCCompiler(module, host).CompileFunction("widen");
        Assert.False(refused.IsSuccess);
        Assert.Equal("FLETC1510", refused.FailureReason!.Code);
        Assert.True(new FletCCompiler(module, host).CompileFunction("constant").IsSuccess);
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
        // naming the library in project.pad.
        string directory = Directory.CreateTempSubdirectory("froglet-extern-project").FullName;
        try
        {
            string sourcePath = Path.Combine(directory, "main.flet");
            File.WriteAllText(sourcePath, "extern \"m\" fun cos(x: Float): Float\nvar y = cos(0.0);");
            File.WriteAllText(Path.Combine(directory, $"{FletProjectManifest.DefaultFileName}"), "include std\n");
            FletHost host = library.CreateHost();

            FletCompilationResult refused = FletCompilation.Create(File.ReadAllText(sourcePath), sourcePath)
                .Compile(host);
            Diagnostics.Diagnostic diagnostic = Assert.Single(refused.Diagnostics);
            Assert.Equal("FLET1851", diagnostic.Code);
            Assert.Contains("native m", diagnostic.Message);

            File.WriteAllText(Path.Combine(directory, $"{FletProjectManifest.DefaultFileName}"), "include std\nnative m\n");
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
    [InlineData("extern \"m\" fun f(x: Int?): Float", "FLET1852")]
    [InlineData("extern \"m\" fun f(x: Float): Bool?", "FLET1852")]
    [InlineData("extern \"m\" fun f(x: Float?): Float", "FLET1852")]
    [InlineData("extern \"m\" fun f(x: List<Pointer>): Float", "FLET1852")]
    [InlineData("extern \"m\" fun f(x: List<String?>): Float", "FLET1852")]
    [InlineData("extern \"m\" fun f(ref x: String): Float", "FLET1855")]
    [InlineData("record P { x: Float }\nextern \"m\" fun f(ref p: P): Float", "FLET1855")]
    [InlineData("record H { p: Pointer }\nextern \"m\" fun f(h: H): Float", "FLET1852")]
    [InlineData("extern \"m\" fun f(x: Float): Float free \"release\"", "FLET1857")]
    [InlineData("extern \"m\" fun f(x: Float): Pointer free \"release\"", "FLET1857")]
    [InlineData("extern \"m\" fun f(x: Float): String free \"not-a-symbol\"", "FLET1853")]
    [InlineData("extern \"m\" fun f(x: Float): String free \"release\"\nextern \"m\" fun release(x: Int)", "FLET1856")]
    [InlineData("extern \"m\" fun f(x): Float", "FLET1852")]
    [InlineData("extern \"m\" fun f(x: List<String>): Float", "FLET1852")]
    [InlineData("extern \"m\" fun f(x: Float): List<Float>", "FLET1852")]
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
        Assert.Equal(1, CountOccurrences(emitted.Source!, "double flet_extern_cos(double) FROGLET_EXTERN_SYMBOL(cos);"));
        Assert.Contains("int64_t flet_extern_ft_mul_i64(int64_t, int64_t) FROGLET_EXTERN_SYMBOL(ft_mul_i64);", emitted.Source);
        Assert.Equal(["m", "frogtest"], emitted.NativeLibraries);

        IReadOnlyList<string> link = host.NativeLibraries!.GetLinkerArguments(emitted.NativeLibraries);
        Assert.Equal("-lm", link[0]);
        if (library.LibraryPath is { } path)
        {
            // MSVC-compatible toolchains emit frogtest.lib for linking and frogtest.dll for loading.
            string importLibrary = Path.ChangeExtension(path, ".lib");
            string expected = OperatingSystem.IsWindows() && File.Exists(importLibrary) ? importLibrary : path;
            Assert.Equal(expected, link[1]);
        }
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
        Assert.Contains("flet_record_0_value flet_extern_ft_vec2_add(flet_record_0_value, flet_record_0_value) FROGLET_EXTERN_SYMBOL(ft_vec2_add);", emitted.Source);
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

    [Fact]
    public void OnWindowsMinGWsVersionedDllsZlibsOwnNameAndTheCrtsPosixNamesAreProbedToo()
    {
        // MSYS2 ships libsqlite3-0.dll, libcurl-4.dll and zlib1.dll: not sqlite3.dll, curl.dll or z.dll.
        DirectoryInfo first = Directory.CreateTempSubdirectory("froglet-dlls");
        DirectoryInfo second = Directory.CreateTempSubdirectory("froglet-dlls");
        try
        {
            foreach (string name in (string[])["libcurl-4.dll", "libcurl-3.dll", "libcurl-10.dll", "libcurl-09.dll",
                         "libcurlx-1.dll", "libcurl-.dll", "libcurl-4a.dll", "curl.dll", "libsqlite3-0.dll"])
                File.WriteAllText(Path.Combine(first.FullName, name), "");
            File.WriteAllText(Path.Combine(second.FullName, "libcurl-5.dll"), "");

            // Each directory's newest version first, numerically; the directories in their order.
            Assert.Equal(
                [Path.Combine(first.FullName, "libcurl-10.dll"), Path.Combine(first.FullName, "libcurl-09.dll"),
                    Path.Combine(first.FullName, "libcurl-4.dll"), Path.Combine(first.FullName, "libcurl-3.dll"),
                    Path.Combine(second.FullName, "libcurl-5.dll")],
                FletNativeLibraries.WindowsAbiNamedFiles("curl",
                    [first.FullName, Path.Combine(first.FullName, "missing"), second.FullName, first.FullName]));
            Assert.Equal([Path.Combine(first.FullName, "libsqlite3-0.dll")],
                FletNativeLibraries.WindowsAbiNamedFiles("sqlite3", [first.FullName]));
            Assert.Equal("zlib1.dll", FletNativeLibraries.WindowsOwnName("z"));
            // The C runtime's POSIX names, as a linked program sees them through its import library.
            Assert.Equal("_strdup", FletNativeLibraries.WindowsCrtName("c", "strdup"));
            Assert.Equal("_j0", FletNativeLibraries.WindowsCrtName("m", "j0"));
            Assert.Null(FletNativeLibraries.WindowsCrtName("c", "_strdup"));
            // Underscored functions whose signature differs from POSIX's are not aliased.
            Assert.Null(FletNativeLibraries.WindowsCrtName("c", "read"));
            Assert.Null(FletNativeLibraries.WindowsCrtName("c", "mkdir"));
            Assert.Null(FletNativeLibraries.WindowsCrtName("c", "puts"));
            Assert.Null(FletNativeLibraries.WindowsCrtName("sqlite3", "sqlite3_open"));
            Assert.Null(FletNativeLibraries.WindowsOwnName("curl"));
        }
        finally
        {
            first.Delete(recursive: true);
            second.Delete(recursive: true);
        }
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
                .. ForeignToolchains.SanitizersFor(library.Compiler!), "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                Path.Combine(work, "kernel.c"), Path.Combine(work, "froglet-rt.c"),
                Path.Combine(work, "main.c"), "-o", binary
            ];
            // What the unit calls decides what it links: -lm for libm, the test library's own file.
            IReadOnlyList<string> linked = host.NativeLibraries!.GetLinkerArguments(emitted.NativeLibraries);
            arguments.AddRange(linked);
            arguments.Add("-lm");
            (int exitCode, string _, string error) build = TestLibrary.Execute(library.Compiler!, arguments, work);
            Assert.True(build.exitCode == 0,
                $"The emitted C did not compile:{Environment.NewLine}{build.error}{Environment.NewLine}{emitted.Source}");

            (int exitCode, string output, string error) run = BoundedProcess.Run(binary, [argument.ToString()], work,
                environment: BoundedProcess.WindowsDllPath(linked));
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

            FT_EXPORT void ft_fill_ramp_f32(float *values, size_t count, float step) {
                for (size_t index = 0; index < count; index++) values[index] = step * (float)index;
            }
            FT_EXPORT double ft_sum_f32(const float *values, size_t count) {
                double total = 0.0;
                for (size_t index = 0; index < count; index++) total += values[index];
                return total;
            }
            FT_EXPORT void ft_invert_u8(uint8_t *bytes, size_t count) {
                for (size_t index = 0; index < count; index++) bytes[index] = (uint8_t)(255u - bytes[index]);
            }
            FT_EXPORT void ft_mark_flags(bool *flags, size_t count) {
                /* A library that writes a C bool as any non-zero byte: 2 here, which C reads as true. */
                for (size_t index = 0; index < count; index++) ((unsigned char *)flags)[index] = index % 3 == 0 ? 2 : 0;
            }
            FT_EXPORT void ft_mark_both(bool *first, size_t count, bool *second, size_t length) {
                ft_mark_flags(first, count);
                ft_mark_flags(second, length);
            }
            FT_EXPORT int64_t ft_count_ones(const bool *flags, size_t count) {
                int64_t total = 0;
                for (size_t index = 0; index < count; index++) total += ((const unsigned char *)flags)[index] == 1 ? 1 : 0;
                return total;
            }
            FT_EXPORT void ft_zero_first(uint8_t *bytes) { bytes[0] = 0; }
            FT_EXPORT void ft_second_plus_one(uint8_t *first, size_t count, const uint8_t *second, size_t length) {
                (void)count; (void)length;
                first[0] = (uint8_t)(second[0] + 2);
                first[1] = (uint8_t)(second[0] + 1);
            }
            FT_EXPORT int64_t ft_is_null_u8(const uint8_t *bytes, size_t count) { (void)count; return bytes == NULL; }
            FT_EXPORT int64_t ft_is_null_u64(const uint64_t *values, size_t count) { (void)count; return values == NULL; }
            FT_EXPORT int64_t ft_sum_u64(const uint64_t *values, size_t count) {
                int64_t total = 0;
                for (size_t index = 0; index < count; index++) total += (int64_t)values[index];
                return total;
            }
            FT_EXPORT int64_t ft_sum_u8(const uint8_t *bytes, size_t count) {
                int64_t total = 0;
                for (size_t index = 0; index < count; index++) total += bytes[index];
                return total;
            }
            FT_EXPORT int64_t ft_sum_i32(const int32_t *values, size_t count) {
                int64_t total = 0;
                for (size_t index = 0; index < count; index++) total += values[index];
                return total;
            }
            FT_EXPORT void ft_negate_i16(int16_t *values, size_t count) {
                for (size_t index = 0; index < count; index++) values[index] = (int16_t)-values[index];
            }
            FT_EXPORT void ft_fill_u64(uint64_t *values, size_t count, int64_t value) {
                for (size_t index = 0; index < count; index++) values[index] = (uint64_t)value;
            }
            FT_EXPORT void ft_fill_u8(uint8_t *bytes, size_t count, uint8_t value) {
                for (size_t index = 0; index < count; index++) bytes[index] = value;
            }
            FT_EXPORT int64_t ft_scale_sum_u8(int64_t factor, const uint8_t *bytes, size_t count) {
                int64_t total = 0;
                for (size_t index = 0; index < count; index++) total += bytes[index];
                return total * factor;
            }

            typedef struct { uint8_t r; uint8_t g; uint8_t b; uint8_t a; } ft_color;
            FT_EXPORT ft_color ft_color_mix(ft_color x, ft_color y) {
                ft_color mixed = {
                    (uint8_t)((x.r + y.r) / 2), (uint8_t)((x.g + y.g) / 2),
                    (uint8_t)((x.b + y.b) / 2), (uint8_t)((x.a + y.a) / 2)
                };
                return mixed;
            }
            FT_EXPORT uint32_t ft_color_pack(ft_color color) {
                return ((uint32_t)color.r << 24) | ((uint32_t)color.g << 16) | ((uint32_t)color.b << 8) | color.a;
            }

            typedef struct { float x; float y; float z; } ft_vec3f;
            FT_EXPORT ft_vec3f ft_vec3f_cross(ft_vec3f a, ft_vec3f b) {
                ft_vec3f cross = { a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x };
                return cross;
            }
            FT_EXPORT float ft_vec3f_dot(ft_vec3f a, ft_vec3f b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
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
            foreach (string argument in Froglet.Tiering.FletMsvcEnvironment.ArgumentsFor(file, arguments))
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
