using System.Reflection;
using System.Text;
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
/// Froglet calling real foreign libraries through <c>extern</c> — libc, SQLite, zlib and libcurl from the system, a
/// C++ library behind an <c>extern "C"</c> shim and a Rust crate — with the same program run by the virtual
/// machine, the typed IL tier and as a native binary (CCMEL), and the three transcripts required to be one.
/// </summary>
/// <remarks>
/// <para>
/// The SQLite, zlib, curl, C++ and Rust programs drive the facades in <c>Examples/Froglet/interop/</c> — the files
/// a user reads are the files under test — and the C++ and Rust libraries are built from the sources there into a
/// temporary folder. Nothing is installed or downloaded: cargo runs with <c>--offline</c>, and a test whose
/// toolchain or system library is missing is reported as skipped, with the reason.
/// </para>
/// <para>
/// Every native run is under AddressSanitizer and UndefinedBehaviorSanitizer and must end with no live Froglet
/// cell (<see cref="ForeignLibraryHarness"/>).
/// </para>
/// </remarks>
public sealed class ForeignLibraryTests(ForeignLibraryTests.Libraries libraries) : IClassFixture<ForeignLibraryTests.Libraries>
{
    // ------------------------------------------------------------------------------------------------ libc

    [ForeignFact]
    public void LibcStringsPointersAndOutParametersAgreeOnEveryTier()
    {
        // Borrowed strings (getenv), an owned one released with libc's free (strdup), a ref out-parameter
        // (strtol's char **end), and a Pointer the program allocates and frees.
        const string source = """
            extern "c" fun strlen(text: String): Int
            extern "c" fun getenv(name: String): String?
            extern "c" fun strdup(text: String): String free "free"
            extern "c" fun strtol(text: String, ref end: Pointer?, base: Int32): Int
            extern "c" fun malloc(size: Int): Pointer?
            extern "c" fun free(memory: Pointer?)

            fun kernel(iterations: Int): Int {
                print("length ${strlen("héllo")}");
                print("missing ${getenv("FROGLET_SURELY_UNSET_VARIABLE") == null}");
                String copy = strdup("frog ${iterations} 🐸");
                print("copy ${copy} ${copy.length}");
                Pointer? end = null;
                Int parsed = strtol("1234xyz", ref end, 10);
                print("parsed ${parsed} ${end != null}");
                Pointer? block = malloc(16);
                print("block ${block != null}");
                free(block);
                return parsed + iterations;
            }
            """;

        string transcript = new ForeignLibraryHarness().RunEverywhere(source, 3);

        Assert.Equal("""
            length 6
            missing true
            copy frog 3 🐸 9
            parsed 1234 true
            block true
            ok 1237
            """.ReplaceLineEndings("\n"), transcript);
    }

    [ForeignFact]
    public void NarrowStringsCrossToCAsUtf8WhateverTheirLength()
    {
        // A narrow String (every unit at most 0xFF) is converted by a copy when it is ASCII and by a Latin-1
        // expansion when it is not; a wide one by the general encoder. strlen counts the bytes each produced.
        const string source = """
            extern "c" fun strlen(text: String): Int

            fun kernel(iterations: Int): Int {
                var ascii = "";
                for (i in 0..1000) { ascii = ascii + "ab"; }
                String latin = "ÿéà${iterations}";
                String mixed = "${ascii}é";
                String wide = "${latin}🐸";
                print("ascii ${strlen(ascii)} latin ${strlen(latin)} mixed ${strlen(mixed)} wide ${strlen(wide)}");
                print("empty ${strlen("")}");
                return strlen(latin);
            }
            """;

        Assert.Equal("""
            ascii 2000 latin 7 mixed 2002 wide 11
            empty 0
            ok 7
            """.ReplaceLineEndings("\n"), new ForeignLibraryHarness().RunEverywhere(source, 3));
    }

    [ForeignFact]
    public void TheNameFreeIsStillAnOrdinaryNameAndExternsMayCallLibcByItsOwnNames()
    {
        // `free` is contextual, like `extern`: only a string literal after a result type makes it the clause.
        // And natively a libc extern is declared under its own alias, so `strlen(...): Int` and
        // `getenv(...): String?` never meet the system headers' `size_t` and `char *` declarations.
        const string source = """
            extern "c" fun free(memory: Pointer?)
            extern "c" fun abs(value: Int32): Int32
            fun doubled(free: Int): Int { return free * 2; }
            fun kernel(iterations: Int): Int {
                free(null);
                return doubled(iterations) + abs(-5);
            }
            """;

        Assert.Equal("ok 11", new ForeignLibraryHarness().RunEverywhere(source, 3));
    }

    // ------------------------------------------------------------------------------- the extern contract

    [ForeignFact]
    public void AnOwnedResultIsReleasedExactlyOnceAndANullOneNever()
    {
        ForeignLibraryHarness harness = libraries.FixtureHarness();
        const string source = """
            extern "foreignfx" fun ffx_owned(text: String): String free "ffx_release"
            extern "foreignfx" fun ffx_owned_null(): String? free "ffx_release"
            extern "foreignfx" fun ffx_released(): Int
            fun kernel(iterations: Int): Int {
                Int before = ffx_released();
                Int index = 0;
                while (index < iterations) {
                    print(ffx_owned("copy ${index}"));
                    index += 1;
                }
                print("null ${ffx_owned_null() == null}");
                return ffx_released() - before;
            }
            """;

        Assert.Equal("copy 0\ncopy 1\ncopy 2\nnull true\nok 3", harness.RunEverywhere(source, 3));
    }

    [ForeignTheory]
    [InlineData("extern \"foreignfx\" fun ffx_null_text(): String\nfun kernel(i: Int): Int { return ffx_null_text().length; }")]
    [InlineData("extern \"foreignfx\" fun ffx_null_pointer(): Pointer\nfun kernel(i: Int): Int { ffx_null_pointer(); return i; }")]
    [InlineData("extern \"foreignfx\" fun ffx_fill(ref slot: Pointer?)\nextern \"foreignfx\" fun ffx_clear(ref slot: Pointer)\n" +
        "extern \"foreignfx\" fun ffx_anchor(): Pointer\n" +
        "fun kernel(i: Int): Int { Pointer p = ffx_anchor(); ffx_clear(ref p); return i; }")]
    public void NullWhereTheDeclarationPromisesAValueIsFLET3105OnEveryTier(string source)
    {
        Assert.Equal("error FLET3105", libraries.FixtureHarness().RunEverywhere(source));
    }

    [ForeignFact]
    public void NullableResultsAndRefPointersSeeNullAsNull()
    {
        const string source = """
            extern "foreignfx" fun ffx_null_text(): String?
            extern "foreignfx" fun ffx_null_pointer(): Pointer?
            extern "foreignfx" fun ffx_fill(ref slot: Pointer?)
            extern "foreignfx" fun ffx_clear(ref slot: Pointer?)
            extern "foreignfx" fun ffx_length(text: String?): Int
            fun kernel(iterations: Int): Int {
                Pointer? slot = null;
                ffx_fill(ref slot);
                print("filled ${slot != null}");
                ffx_clear(ref slot);
                print("cleared ${slot == null}");
                print("text ${ffx_null_text() == null} pointer ${ffx_null_pointer() == null}");
                return ffx_length(null) + ffx_length("four");
            }
            """;

        Assert.Equal("filled true\ncleared true\ntext true pointer true\nok 3",
            libraries.FixtureHarness().RunEverywhere(source));
    }

    [ForeignFact]
    public void RefScalarsAndARefListAreWrittenBackOnEveryTier()
    {
        // `ref x: Int32` is int32_t *, a `ref List<UInt8>` is the elements alone, its count passed separately.
        const string source = """
            extern "foreignfx" fun ffx_scale(ref value: Int32, ref factor: Float, ref flag: Bool)
            extern "foreignfx" fun ffx_reverse(ref bytes: List<UInt8>, count: Int)
            fun kernel(iterations: Int): Int {
                Int32 value = 21;
                Float factor = 5.0;
                Bool flag = false;
                ffx_scale(ref value, ref factor, ref flag);
                print("scaled ${value} ${factor} ${flag}");
                List<UInt8> bytes = [1, 2, 3, 250];
                ffx_reverse(ref bytes, bytes.length);
                print("reversed ${bytes[0]} ${bytes[1]} ${bytes[2]} ${bytes[3]}");
                return value + iterations;
            }
            """;

        Assert.Equal("scaled 42 2.5 true\nreversed 250 3 2 1\nok 43", libraries.FixtureHarness().RunEverywhere(source, 1));
    }

    [ForeignFact]
    public void AListsCountCrossesAsItsDeclaredCTypeOnEveryTier()
    {
        // `count UInt8` is a uint8_t after the pointer, `count CULong` an unsigned long, and a handle's extern
        // keeps its count through the code written for the handle.
        const string source = """
            extern "foreignfx" {
                handle Thing close ffx_thing_close
                fun ffx_thing_new(value: Int64): Thing
                fun ffx_thing_add(thing: Thing, bytes: List<UInt8> count UInt32): Int64
                fun ffx_count_u8(values: List<Int16> count UInt8, after: Int64): Int64
                fun ffx_sum_ulong(bytes: List<UInt8> count CULong): CULong
            }
            fun kernel(iterations: Int): Int {
                List<Int16> values = [1, 2, 3];
                print("u8 ${ffx_count_u8(values, 7)}");
                List<UInt8> bytes = [10, 20, 30, 40];
                Int summed = ffx_sum_ulong(bytes);
                print("ulong ${summed}");
                Thing thing = ffx_thing_new(5);
                print("handle ${ffx_thing_add(thing, bytes)}");
                thing.dispose();
                List<Int16> many = [];
                many.resize(iterations, 1);
                return ffx_count_u8(many, 0);
            }
            """;

        ForeignLibraryHarness harness = libraries.FixtureHarness();
        Assert.Equal("u8 7006003\nulong 100\nhandle 10504\nok 255255", harness.RunEverywhere(source, 255));
        // One element more than a uint8_t counts is refused before the call, never passed as 0.
        Assert.Equal("u8 7006003\nulong 100\nhandle 10504\nerror FLET2005", harness.RunEverywhere(source, 256));
    }

    [ForeignFact]
    public void AUInt64WrittenThroughARefThatAnIntCannotHoldIsFLET2003OnEveryTier()
    {
        const string source = """
            extern "foreignfx" fun ffx_big(ref value: UInt64)
            fun kernel(iterations: Int): Int {
                UInt64 value = 1;
                ffx_big(ref value);
                return iterations;
            }
            """;

        Assert.Equal("error FLET2003", libraries.FixtureHarness().RunEverywhere(source));
    }

    [ForeignFact]
    public void IllFormedUtf8FromALibraryDecodesAsDotNetDecodesItOnEveryTier()
    {
        // Each sample is a classic ill-formed sequence: a lone continuation byte, a truncated two-byte sequence,
        // an overlong form, a UTF-16 surrogate, a point above U+10FFFF, a cut-off three-byte sequence — and a
        // valid four-byte frog among them. One U+FFFD per maximal subpart, as .NET and the WHATWG decoder do.
        const string source = """
            extern "foreignfx" fun ffx_sample(index: Int32): String
            extern "foreignfx" fun ffx_sample_count(): Int32
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int32 index = 0;
                while (index < ffx_sample_count()) {
                    String text = ffx_sample(index);
                    print("${index}: ${text.length} [${text}]");
                    total += text.length;
                    index += 1;
                }
                return total;
            }
            """;

        string transcript = libraries.FixtureHarness().RunEverywhere(source);

        StringBuilder expected = new();
        int total = 0;
        for (int index = 0; index < Libraries.Samples.Length; index++)
        {
            string decoded = Encoding.UTF8.GetString(Libraries.Samples[index]);
            expected.Append($"{index}: {decoded.Length} [{decoded}]\n");
            total += decoded.Length;
        }
        Assert.Equal(expected.Append($"ok {total}").ToString(), transcript);
    }

    [Fact]
    public void AStringHoldingUPlus0000IsTheContractErrorNotATruncatedCString()
    {
        // A C string ends at its first zero byte, so the library would see "a" for "a\0b". No Froglet literal can
        // hold U+0000, so the host hands it in, on the two tiers whose entry points take a String.
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AllowNativeLibraries()
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            extern "c" fun strlen(text: String): Int
            fun measure(text: String): Int { return strlen(text); }
            """, "nul.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        using FletVirtualMachine machine = new(compilation.Module!, host);
        Assert.True(machine.Execute().IsSuccess);
        FletExecutionResult fine = machine.InvokeFunction("measure", [FletValue.FromString("frog")]);
        Assert.Equal(4, fine.Value.AsInteger());
        FletExecutionResult refused = machine.InvokeFunction("measure", [FletValue.FromString("a\0b")]);
        Assert.Equal("FLET2005", refused.Error?.Code);

        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileFunction("measure");
        Assert.True(il.IsSuccess, il.FailureReason);
        Assert.Equal(4L, il.Function!.Invoke("frog"));
        TargetInvocationException thrown = Assert.Throws<TargetInvocationException>(() => il.Function.Invoke("a\0b"));
        Assert.Equal("FLET2005", IlDynamicOperations.GetExceptionValue(thrown.InnerException!).AsError().Code);
    }

    [ForeignFact]
    public void TheNativeUtf8DecoderMatchesDotNetOnSeededRandomBytes()
    {
        // The decoder froglet-rt.h applies to every string a library returns, against .NET's on the same bytes:
        // 4000 seeded inputs, biased toward the bytes UTF-8 rules turn on, compared code unit by code unit under
        // the sanitizers. A difference is printed with its input, so a failure is reproducible.
        Random random = new(20261122);
        byte[] interesting = [0x00, 0x7F, 0x80, 0xBF, 0xC0, 0xC1, 0xC2, 0xDF, 0xE0, 0xED, 0xEF, 0xF0, 0xF4, 0xF5, 0xFF, 0x9F, 0xA0, 0x8F, 0x90];
        List<byte[]> inputs = [];
        for (int index = 0; index < 4000; index++)
        {
            byte[] bytes = new byte[random.Next(0, 12)];
            for (int at = 0; at < bytes.Length; at++)
                bytes[at] = random.Next(3) == 0 ? (byte)random.Next(256) : interesting[random.Next(interesting.Length)];
            inputs.Add(bytes);
        }

        StringBuilder table = new("static const char *const inputs[] = {\n");
        StringBuilder lengths = new("static const size_t lengths[] = {\n");
        StringBuilder expected = new();
        foreach (byte[] bytes in inputs)
        {
            table.Append("    \"").Append(string.Concat(bytes.Select(value => $"\\x{value:x2}"))).Append("\",\n");
            lengths.Append("    ").Append(bytes.Length).Append(",\n");
            expected.Append(string.Join(' ', Encoding.UTF8.GetString(bytes).Select(unit => ((int)unit).ToString("x4"))))
                .Append('\n');
        }

        string program = $$"""
            #include "froglet-rt.h"
            #include <stdio.h>
            {{table}}};
            {{lengths}}};
            int main(void) {
                for (size_t index = 0; index < sizeof lengths / sizeof lengths[0]; index++) {
                    FrogletStatus status = FROGLET_OK;
                    FrogletValue text = froglet_text_from_utf8((const uint8_t *)inputs[index], lengths[index], &status);
                    if (status.code != NULL) { printf("error %s\n", status.code); return 1; }
                    const FrogletString *units = froglet_as_text(text);
                    for (int64_t unit = 0; unit < units->length; unit++)
                        printf(unit == 0 ? "%04x" : " %04x", froglet_text_unit(units, unit));
                    printf("\n");
                    froglet_release(&text);
                }
                froglet_pool_drain();
                return froglet_live_cells == 0 ? 0 : 2;
            }
            """;

        string output = Libraries.BuildAndRunC(program);
        string[] actual = output.Split('\n');
        string[] wanted = expected.ToString().Split('\n');
        for (int index = 0; index < inputs.Count; index++)
        {
            Assert.True(wanted[index] == actual[index],
                $"Input {index} ({Convert.ToHexString(inputs[index])}): .NET gives [{wanted[index]}], the native " +
                $"runtime [{actual[index]}].");
        }
    }

    [Theory]
    [InlineData("Pointer p = 5;", "FLET1215")]
    [InlineData("Int address = make();", "FLET1215")]
    [InlineData("String text = make();", "FLET1215")]
    [InlineData("var next = make() + 1;", "FLET1224")]
    [InlineData("Pointer p = make();\nvar shown = p.value;", "FLET1213")]
    public void APointerIsOpaqueToTheChecker(string statement, string code)
    {
        // Only a native function makes a Pointer; a program compares it and hands it back, and nothing else.
        FletCompilationResult result = CompileWithNativeLibraries(
            $"extern \"c\" fun make(): Pointer as \"malloc\"\n{statement}");

        Assert.False(result.IsSuccess, $"'{statement}' compiled.");
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    [Fact]
    public void APointerIsComparedAndStoredLikeAnyValue()
    {
        FletCompilationResult result = CompileWithNativeLibraries("""
            extern "c" fun make(size: Int): Pointer? as "malloc"
            class Holder { var handle: Pointer? = null; }
            fun same(a: Pointer?, b: Pointer?): Bool { return a == b; }
            Holder holder = Holder();
            holder.handle = make(8);
            Bool kept = same(holder.handle, holder.handle) && holder.handle != null;
            """);

        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
    }

    private static FletCompilationResult CompileWithNativeLibraries(string source) => FletCompilation
        .Create(source, "pointer.flet")
        .Compile(new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AllowNativeLibraries()
            .Build());

    [ForeignFact]
    public void AClassFromAnIncludedModuleIsAResultPayloadNatively()
    {
        // Regression: the C backend matched classes by their bare name only, so `Result<shapes.Box, String>`,
        // written through `include shapes as shapes`, was refused (FLETC1501) — every facade returns one.
        string directory = Directory.CreateTempSubdirectory("froglet-include-class").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "shapes.flet"), """
                export class Box {
                    var size: Int = 0;
                    init(size: Int) { this.size = size; }
                }
                export fun make(size: Int): Result<Box, String> {
                    if (size < 0) { return Err("negative"); }
                    return Ok(Box(size));
                }
                """);
            const string source = """
                include shapes as shapes;
                fun kernel(iterations: Int): Int {
                    match (shapes.make(iterations)) {
                        Ok(box) => { return box.size * 2; },
                        Err(message) => { print(message); return 0; }
                    }
                }
                """;
            Assert.Equal("ok 6", new ForeignLibraryHarness().RunEverywhereIn(source, Path.Combine(directory, "main.flet"), 3));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [ForeignFact]
    public void ADiscardedNarrowResultCompilesNatively()
    {
        // Regression: a call whose Int32 result is discarded wrote a stack variable nothing read, which -Werror
        // rejected (`sqlite3_close_v2(db);` as a statement is the everyday case).
        const string source = """
            fun narrow(value: Int): Int32 { return 7; }
            fun kernel(iterations: Int): Int {
                narrow(iterations);
                return iterations;
            }
            """;

        Assert.Equal("ok 4", new ForeignLibraryHarness().RunEverywhere(source, 4));
    }

    // ------------------------------------------------------------------------------------- extern blocks

    [ForeignFact]
    public void AHandleIsReleasedOnceAndRefusedAfterDisposeOnEveryTier()
    {
        // The fixture aborts on a second close or a read after one, and the native run has ASan besides: the
        // release counts below are the library's own, so "once" is what C saw, not what Froglet believes.
        const string source = """
            extern "foreignfx" {
                handle Thing close ffx_thing_close
                const MISSING: Int = -1
                const OPENED: Int32 = 0
                fun ffx_thing_new(value: Int): Thing?
                fun ffx_thing_open(value: Int, ref thing: Thing): Int32
                fun ffx_thing_value(thing: Thing): Int
                fun ffx_thing_value_or(thing: Thing?, fallback: Int): Int
                fun ffx_things_live(): Int
                fun ffx_things_closed(): Int
            }

            fun kernel(iterations: Int): Int {
                Int closed = ffx_things_closed();
                Int live = ffx_things_live();
                Thing first = ffx_thing_new(iterations) ?? throw Error("FIXTURE", "no thing");
                print("value ${ffx_thing_value(first)} ${ffx_thing_value_or(null, 7)} ${ffx_thing_value_or(first, 7)}");
                print("missing ${ffx_thing_new(MISSING) == null}");
                first.dispose();
                first.dispose();
                print("closed ${ffx_things_closed() - closed}");
                try { ffx_thing_value(first); print("unexpected"); } catch (error) { print("after ${error.code}"); }
                try { ffx_thing_value_or(first, 0); print("unexpected"); } catch (error) { print("nullable ${error.code}"); }
                Thing opened = Thing();
                try { ffx_thing_value(opened); print("unexpected"); } catch (error) { print("empty ${error.code}"); }
                opened.dispose();
                print("open ${ffx_thing_open(iterations * 10, opened) == OPENED} ${ffx_thing_value(opened)}");
                using var held = opened {
                    print("held ${ffx_thing_value(held)}");
                }
                try { ffx_thing_value(opened); print("unexpected"); } catch (error) { print("used ${error.code}"); }
                Int index = 0;
                while (index < iterations) {
                    Thing scratch = ffx_thing_new(index) ?? throw Error("FIXTURE", "no thing");
                    using var each = scratch {
                        index += ffx_thing_value(each) - index + 1;
                    }
                }
                print("closed ${ffx_things_closed() - closed} live ${ffx_things_live() - live}");
                return ffx_things_closed() - closed;
            }
            """;

        Assert.Equal("""
            value 3 7 3
            missing true
            closed 1
            after FLET3107
            nullable FLET3107
            empty FLET3107
            open true 30
            held 30
            used FLET3107
            closed 5 live 0
            ok 5
            """.ReplaceLineEndings("\n"), libraries.FixtureHarness().RunEverywhere(source, 3));
    }

    [ForeignFact]
    public void ADeclaredReleaseFunctionClosesTheHandleAndGivesItsResult()
    {
        // ffx_thing_finish is the handle's close function, declared taking the handle: calling it is dispose() that
        // also gives the C result, so dispose() afterwards does nothing and a second call is a use after release.
        const string source = """
            extern "foreignfx" {
                handle Thing close ffx_thing_finish
                fun ffx_thing_new(value: Int): Thing?
                fun ffx_thing_finish(thing: Thing): Int32
                fun ffx_things_closed(): Int
            }

            fun kernel(iterations: Int): Int {
                Int closed = ffx_things_closed();
                Thing thing = ffx_thing_new(iterations + 40) ?? throw Error("FIXTURE", "no thing");
                Int32 last = ffx_thing_finish(thing);
                thing.dispose();
                try { ffx_thing_finish(thing); print("unexpected"); } catch (error) { print("again ${error.code}"); }
                print("finished ${last} closed ${ffx_things_closed() - closed}");
                Thing other = ffx_thing_new(1) ?? throw Error("FIXTURE", "no thing");
                using var dropped = other {
                    print("dropped");
                }
                return ffx_things_closed() - closed;
            }
            """;

        Assert.Equal("again FLET3107\nfinished 42 closed 1\ndropped\nok 2",
            libraries.FixtureHarness().RunEverywhere(source, 2));
    }

    [ForeignFact]
    public void AHandleExternKeepsItsSymbolItsFreeAndItsVoidRefCall()
    {
        // Each extern binds to its `as` symbol (finish is still the close function, by its symbol), a String result
        // is released by its `free` function, and a void function filling a ref handle is called and written back.
        const string source = """
            extern "foreignfx" {
                handle Thing close ffx_thing_finish
                fun reset(ref thing: Thing, value: Int) as "ffx_thing_reset"
                fun describe(thing: Thing): String as "ffx_thing_describe" free "ffx_release"
                fun finish(thing: Thing): Int32 as "ffx_thing_finish"
                fun ffx_released(): Int
                fun ffx_things_closed(): Int
            }

            fun kernel(iterations: Int): Int {
                Int released = ffx_released();
                Int closed = ffx_things_closed();
                Thing thing = Thing();
                reset(thing, iterations);
                print(describe(thing));
                reset(thing, iterations + 1);
                print("${describe(thing)} released ${ffx_released() - released}");
                print("finished ${finish(thing)} closed ${ffx_things_closed() - closed}");
                thing.dispose();
                try { describe(thing); print("unexpected"); } catch (error) { print("after ${error.code}"); }
                return ffx_things_closed() - closed;
            }
            """;

        Assert.Equal("thing 2\nthing 3 released 2\nfinished 3 closed 2\nafter FLET3107\nok 2",
            libraries.FixtureHarness().RunEverywhere(source, 2));
    }

    [ForeignFact(ForeignRequirement.Sanitizers)]
    public void NativeRunsAreUnderTheSanitizersWhereTheCompilerHasThem()
    {
        // Skipped, with the reason, where the C compiler has no ASan/UBSan (MinGW's gcc): the native runs then go
        // without them, and this skip is how a test run says so. Where they exist, they catch a heap overflow.
        string work = Directory.CreateTempSubdirectory("froglet-sanitized").FullName;
        try
        {
            string source = Path.Combine(work, "overflow.c");
            string binary = Path.Combine(work, "overflow");
            File.WriteAllText(source, """
                #include <stdlib.h>
                int main(int argc, char **argv) {
                    (void)argv;
                    char *bytes = malloc(4);
                    bytes[argc + 3] = 1;
                    int first = bytes[0];
                    free(bytes);
                    return first;
                }
                """);
            (int built, string _, string buildError) = BoundedProcess.Run(ForeignToolchains.CCompiler!,
                [.. ForeignToolchains.SanitizerArguments, "-g", source, "-o", binary], work);
            Assert.True(built == 0, buildError);
            (int exitCode, string _, string error) = BoundedProcess.Run(binary, [], work);
            Assert.NotEqual(0, exitCode);
            Assert.Contains("heap-buffer-overflow", error);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    [ForeignFact]
    public void CLongIsTheWidthOfTheCompilersLong()
    {
        // C's long is 64 bits on Linux and macOS and 32 on Windows; CLong and CULong are that width on each.
        const string source = """
            extern "foreignfx" {
                fun ffx_long_negate(value: CLong): CLong
                fun ffx_ulong_half(value: CULong): CULong
                fun ffx_long_bits(): Int
            }

            fun kernel(iterations: Int): Int {
                CLong negated = ffx_long_negate(iterations * 1000);
                Int half = ffx_ulong_half(iterations * 4);
                print("negated ${negated} half ${half}");
                return ffx_long_bits();
            }
            """;

        int bits = OperatingSystem.IsWindows() ? 32 : 64;
        Assert.Equal($"negated -3000 half 6\nok {bits}", libraries.FixtureHarness().RunEverywhere(source, 3));
    }

    [ForeignFact]
    public void ACLongValueOutsideItsWidthIsTheContractError()
    {
        // On Windows a CLong is 32 bits, so 2^40 does not fit; on Linux and macOS it fits and C negates it.
        const string source = """
            extern "foreignfx" fun ffx_long_negate(value: CLong): CLong

            fun kernel(iterations: Int): Int {
                Int big = 1099511627776 * iterations;
                CLong negated = ffx_long_negate(big);
                return 0 - negated;
            }
            """;

        string expected = OperatingSystem.IsWindows() ? "error FLET2005" : "ok 1099511627776";
        Assert.Equal(expected, libraries.FixtureHarness().RunEverywhere(source, 1));
    }

    [ForeignFact]
    public void Utf8BytesMadeInFrogletCrossToCAndUPlus0000IsStillRefused()
    {
        // fromUtf8 can make a String holding U+0000, which no literal can: as a String argument it is still the
        // contract error, as a C string would be cut there; as bytes it crosses whole.
        const string source = """
            extern "foreignfx" fun ffx_length(text: String?): Int
            extern "foreignfx" fun ffx_reverse(ref bytes: List<UInt8>, count: Int)

            fun kernel(iterations: Int): Int {
                List<UInt8> raw = [97, 0, 98];
                String withNul = fromUtf8(raw);
                List<UInt8> bytes = toUtf8("é🐸${iterations}");
                ffx_reverse(ref bytes, bytes.length);
                print("nul ${withNul.length} ${withNul.utf8Length} reversed ${bytes}");
                print("plain ${ffx_length("frog 🐸")} ${"frog 🐸".utf8Length}");
                return ffx_length(withNul);
            }
            """;

        Assert.Equal("nul 3 3 reversed [51, 184, 144, 159, 240, 169, 195]\nplain 9 9\nerror FLET2005",
            libraries.FixtureHarness().RunEverywhere(source, 3));
    }

    [ForeignFact]
    public void FromUtf8DecodesIllFormedBytesAsTheCDecoderAndDotNetDo()
    {
        // Each fixture sample is decoded three ways: by fromUtf8, by the extern's String result (the decoder a C
        // string goes through) and by .NET, one U+FFFD per maximal subpart. All three must be one String.
        StringBuilder program = new("""
            extern "foreignfx" fun ffx_sample(index: Int32): String

            fun kernel(iterations: Int): Int {
                Int same = 0;

            """);
        StringBuilder expected = new();
        for (int index = 0; index < Libraries.Samples.Length; index++)
        {
            byte[] sample = Libraries.Samples[index];
            program.Append("    List<UInt8> sample").Append(index).Append(" = [").Append(string.Join(", ", sample)).AppendLine("];");
            program.Append("    String decoded").Append(index).Append(" = fromUtf8(sample").Append(index).AppendLine(");");
            program.Append("    if (decoded").Append(index).Append(" == ffx_sample(").Append(index).AppendLine(")) { same += 1; }");
            program.Append("    print(\"").Append(index).Append(" ${decoded").Append(index).Append(".length} ${toUtf8(decoded")
                .Append(index).AppendLine(")}\");");
            string decoded = Encoding.UTF8.GetString(sample);
            expected.Append(index).Append(' ').Append(decoded.Length).Append(" [")
                .Append(string.Join(", ", Encoding.UTF8.GetBytes(decoded))).Append("]\n");
        }
        program.AppendLine("    return same;").AppendLine("}");

        Assert.Equal(expected.Append("ok ").Append(Libraries.Samples.Length).ToString(),
            libraries.FixtureHarness().RunEverywhere(program.ToString()));
    }

    [ForeignFact]
    public void ByteListsAreResizedAndTruncatedAlikeAndABadLengthIsFlet3002()
    {
        const string source = """
            fun kernel(iterations: Int): Int {
                List<UInt8> bytes = [1, 2, 3];
                bytes.resize(iterations + 4, 9);
                print("grown ${bytes}");
                bytes.truncate(2);
                bytes.truncate(50);
                bytes.resize(1, 0);
                print("cut ${bytes}");
                List<Float32> floats = [];
                floats.resize(iterations, 0.5);
                print("floats ${floats.length} ${floats[iterations - 1] == 0.5}");
                bytes.resize(0 - iterations, 0);
                return 0;
            }
            """;

        Assert.Equal("grown [1, 2, 3, 9, 9, 9, 9]\ncut [1]\nfloats 3 true\nerror FLET3002",
            new ForeignLibraryHarness().RunEverywhere(source, 3));
    }

    [ForeignFact]
    public void AByteOutsideZeroTo255NeverReachesFromUtf8()
    {
        // The VM does not check a List<UInt8> literal built from variables, so fromUtf8 checks it, with the IL
        // tier's FLET2005; the native backend refuses to compile such a literal at all (FLETC1510).
        const string source = """
            fun kernel(iterations: Int): Int {
                Int big = 255 + iterations;
                List<UInt8> bytes = [65, big];
                print(fromUtf8(bytes));
                return 0;
            }
            """;

        ForeignLibraryHarness harness = new();
        BytecodeModule module = harness.Compile(source);
        Assert.Equal("error FLET2005", harness.RunOnVirtualMachine(module, 1));
        Assert.Equal("error FLET2005", harness.RunOnIl(module, 1));
    }

    // ------------------------------------------------------------------------------- system libraries

    [ForeignFact(ForeignRequirement.Sqlite)]
    public void SqliteOpensInsertsWithBoundParametersAndReadsRowsBack()
    {
        // Text that would be an injection if it were ever pasted into SQL goes in as a bound parameter and comes
        // back as it went in; a NULL column is null; SQLite's own message reaches the program.
        const string source = """
            include sqlite3 as sqlite;

            fun kernel(iterations: Int): Int {
                print("sqlite ${sqlite.version().startsWith("3.")}");
                Int total = 0;
                match (sqlite.open(":memory:")) {
                    Ok(database) => {
                        using var db = database {
                            match (db.execute("CREATE TABLE frogs (id INTEGER PRIMARY KEY, name TEXT, weight REAL, note TEXT)")) {
                                Ok(changed) => { print("created ${changed}"); },
                                Err(message) => { print("create failed ${message}"); }
                            }
                            match (db.prepare("INSERT INTO frogs (name, weight, note) VALUES (?, ?, ?)")) {
                                Ok(insert) => {
                                    using var statement = insert {
                                        Int index = 0;
                                        while (index < iterations) {
                                            statement.bindText(1, "frog ${index} 🐸 '); DROP TABLE frogs; --");
                                            statement.bindFloat(2, 1.5 * index);
                                            if (index % 2 == 0) { statement.bindText(3, null); } else { statement.bindText(3, "odd"); }
                                            statement.step();
                                            statement.reset();
                                            index += 1;
                                        }
                                    }
                                },
                                Err(message) => { print("prepare failed ${message}"); }
                            }
                            match (db.prepare("SELECT id, name, weight, note FROM frogs ORDER BY id")) {
                                Ok(select) => {
                                    using var rows = select {
                                        Bool more = true;
                                        while (more) {
                                            match (rows.step()) {
                                                Ok(row) => {
                                                    more = row;
                                                    if (row) {
                                                        total += rows.int(0);
                                                        String? note = rows.text(3);
                                                        print("row ${rows.int(0)} ${rows.text(1)} ${rows.float(2)} ${note ?? "none"}");
                                                    }
                                                },
                                                Err(message) => { print("step failed ${message}"); more = false; }
                                            }
                                        }
                                    }
                                },
                                Err(message) => { print("prepare failed ${message}"); }
                            }
                            match (db.prepare("SELECT nope FROM nowhere")) {
                                Ok(bad) => { bad.dispose(); print("unexpected"); },
                                Err(message) => { print("error ${message}"); }
                            }
                        }
                    },
                    Err(message) => { print("open failed ${message}"); }
                }
                return total;
            }
            """;

        string transcript = Libraries.SystemHarness().RunEverywhereIn(source, Libraries.Example("sqlite"), 3);

        Assert.Equal("""
            sqlite true
            created 0
            row 1 frog 0 🐸 '); DROP TABLE frogs; -- 0 none
            row 2 frog 1 🐸 '); DROP TABLE frogs; -- 1.5 odd
            row 3 frog 2 🐸 '); DROP TABLE frogs; -- 3 none
            error no such table: nowhere
            ok 6
            """.ReplaceLineEndings("\n"), transcript);
    }

    [ForeignFact(ForeignRequirement.Zlib)]
    public void ZlibCompressesAStringsBytesBackAndChecksCrc32AgainstKnownValues()
    {
        // 0x414FA339 is the CRC-32 of the pangram and 0xCBF43926 of "123456789", the standard check value.
        const string source = """
            include zlib as zlib;

            fun kernel(iterations: Int): Int {
                print("zlib ${zlib.version().startsWith("1.")}");
                print("crc ${zlib.crc32Of("The quick brown fox jumps over the lazy dog")}");
                String text = "";
                Int index = 0;
                while (index < iterations * 40) { text = text + "frog 🐸 "; index += 1; }
                List<UInt8> packed = zlib.compress(text, 9);
                print("packed smaller ${packed.length < 400} header ${packed[0]} ${packed[1]}");
                match (zlib.decompress(packed, 16)) {
                    Ok(unpacked) => { print("round trip ${unpacked == text} ${unpacked.length}"); },
                    Err(message) => { print("decompress failed ${message}"); }
                }
                List<UInt8> broken = [1, 2, 3, 4];
                match (zlib.decompress(broken)) {
                    Ok(unpacked) => { print("unexpected ${unpacked}"); },
                    Err(message) => { print("broken ${message}"); }
                }
                try {
                    zlib.compress("x", 42);
                    print("unexpected");
                } catch (error) {
                    print("level ${error.code} ${error.message}");
                }
                return zlib.crc32Of("123456789");
            }
            """;

        string transcript = Libraries.SystemHarness().RunEverywhereIn(source, Libraries.Example("zlib"), 3);

        Assert.Equal($"""
            zlib true
            crc {0x414FA339}
            packed smaller true header 120 218
            round trip true 960
            broken Z_DATA_ERROR: the input is not zlib data
            level Z_STREAM_ERROR The compression level is outside 0 to 9.
            ok {0xCBF43926}
            """.ReplaceLineEndings("\n"), transcript);
    }

    [ForeignFact(ForeignRequirement.Curl)]
    public void CurlEscapesAndUnescapesWithoutTheNetwork()
    {
        const string source = """
            include curl as curl;

            fun kernel(iterations: Int): Int {
                print("libcurl ${curl.version().startsWith("libcurl/")}");
                Int length = 0;
                using var client = curl.Curl() {
                    String? escaped = client.escape("frog pond/🐸?a=${iterations}&b=ü");
                    print("escaped ${escaped ?? "none"}");
                    String? back = client.unescape(escaped ?? "");
                    length = client.unescapedLength;
                    print("unescaped ${back ?? "none"} ${length}");
                }
                return length;
            }
            """;

        string transcript = Libraries.SystemHarness().RunEverywhereIn(source, Libraries.Example("curl"), 3);

        Assert.Equal("""
            libcurl true
            escaped frog%20pond%2F%F0%9F%90%B8%3Fa%3D3%26b%3D%C3%BC
            unescaped frog pond/🐸?a=3&b=ü 23
            ok 23
            """.ReplaceLineEndings("\n"), transcript);
    }

    // -------------------------------------------------------------------------------------------- C++ and Rust

    [ForeignFact(ForeignRequirement.CppCompiler)]
    public void ACppLibraryWorksBehindItsShimAndItsExceptionsNeverCrossTheBoundary()
    {
        // std::length_error and std::out_of_range are thrown inside the C++ library and caught by its shim; the
        // facade sees -1 or NULL and the shim's message. The bag is released by `using` on every tier.
        const string source = """
            include wordbag as words;

            fun kernel(iterations: Int): Int {
                Int total = 0;
                using var bag = words.WordBag() {
                    match (bag.add("tadpole frog toad 🐸 newt")) {
                        Ok(added) => { print("added ${added}"); },
                        Err(message) => { print("add failed ${message}"); }
                    }
                    match (bag.add("a-word-that-is-far-too-long-for-the-bag-to-keep")) {
                        Ok(added) => { print("unexpected ${added}"); },
                        Err(message) => { print("refused: ${message}"); }
                    }
                    bag.sort();
                    print("sorted ${bag.join(", ")}");
                    match (bag.word(iterations)) {
                        Ok(word) => { print("word ${iterations} ${word}"); },
                        Err(message) => { print("missing: ${message}"); }
                    }
                    match (bag.word(99)) {
                        Ok(word) => { print("unexpected ${word}"); },
                        Err(message) => { print("missing: ${message}"); }
                    }
                    total = bag.count();
                }
                return total;
            }
            """;

        string library = libraries.WordBagLibrary;
        ForeignLibraryHarness harness = new(options => options.Map("wordbag", library));
        string transcript = harness.RunEverywhereIn(source, Libraries.Example("cpp"), 3);

        Assert.Equal("""
            added 5
            refused: a word longer than 32 bytes: a-word-t...
            sorted frog, newt, tadpole, toad, 🐸
            word 3 toad
            missing: index 99 is outside 5 words
            ok 5
            """.ReplaceLineEndings("\n"), transcript);
    }

    [ForeignFact(ForeignRequirement.Cargo)]
    public void ARustCrateWorksAsACdylibAndAStaticlibAndItsPanicsNeverCrossTheBoundary()
    {
        // The VM and the IL tier load the cdylib; the native binary links the staticlib and the system libraries
        // rustc says it needs. Two panics — a division by zero and an overflowing counter — are caught in Rust.
        const string source = """
            include frogrs as rust;

            fun kernel(iterations: Int): Int {
                match (rust.checkedAdd(40, iterations)) {
                    Ok(sum) => { print("sum ${sum}"); },
                    Err(message) => { print("add failed ${message}"); }
                }
                match (rust.checkedAdd(9223372036854775807, 1)) {
                    Ok(sum) => { print("unexpected ${sum}"); },
                    Err(message) => { print("overflow: ${message}"); }
                }
                List<Float> values = [1.5, 2.5, 3.0];
                print("mean ${rust.mean(values)}");
                print("shout ${rust.shout("frog 🐸 é")}");
                match (rust.divide(100, iterations)) {
                    Ok(quotient) => { print("quotient ${quotient}"); },
                    Err(message) => { print("divide failed ${message}"); }
                }
                match (rust.divide(1, 0)) {
                    Ok(quotient) => { print("unexpected ${quotient}"); },
                    Err(message) => { print("caught: ${message}"); }
                }
                Int last = 0;
                using var counter = rust.Counter(iterations) {
                    counter.add(10);
                    counter.add(5);
                    match (counter.add(9223372036854775807)) {
                        Ok(value) => { print("unexpected ${value}"); },
                        Err(message) => { print("refused: ${message}"); }
                    }
                    print("counter ${counter.describe()}");
                    match (counter.add(0)) {
                        Ok(value) => { last = value; },
                        Err(message) => { print("failed ${message}"); }
                    }
                }
                return last;
            }
            """;

        Libraries.RustCrate crate = libraries.Rust;
        ForeignLibraryHarness harness = new(options => options.Map("frogrs", crate.Cdylib),
            [crate.Staticlib, .. crate.NativeStaticLibraries]);
        string transcript = harness.RunEverywhereIn(source, Libraries.Example("rust"), 3);

        Assert.Equal("""
            sum 43
            overflow: the sum overflows Int
            mean 2.3333333333333335
            shout É 🐸 GORF
            quotient 33
            caught: the division panicked in Rust
            refused: the counter would overflow
            counter 18 after 2 additions
            ok 18
            """.ReplaceLineEndings("\n"), transcript);
    }

    // ---------------------------------------------------------------------------------- the examples as written

    [ForeignFact(ForeignRequirement.Sqlite | ForeignRequirement.Zlib | ForeignRequirement.Curl)]
    public void TheSystemLibraryExamplesRunAsWritten()
    {
        Assert.Contains("Lily's pond has 12 frogs", RunExample("sqlite", _ => { }));
        Assert.Contains("round trip: true", RunExample("zlib", _ => { }));
        Assert.Contains("unescaped: frog pond?size=big&name=Lily 🐸 ( 33 bytes )", RunExample("curl", _ => { }));
    }

    [ForeignFact(ForeignRequirement.CppCompiler | ForeignRequirement.Cargo)]
    public void TheCppAndRustExamplesRunAsWritten()
    {
        string wordBag = libraries.WordBagLibrary;
        Assert.Contains("the C++ library refused: a word longer than 32 bytes",
            RunExample("cpp", options => options.Map("wordbag", wordBag)));
        string rust = libraries.Rust.Cdylib;
        string output = RunExample("rust", options => options.Map("frogrs", rust));
        Assert.Contains("DUOL ERA SGORF", output);
        Assert.Contains("Rust panicked and said so: the division panicked in Rust", output);
        Assert.Contains("42 after 1 additions", output);
    }

    /// <summary>An example's main.flet on the virtual machine, its include and manifest as on disk.</summary>
    private static string RunExample(string folder, Action<FletNativeLibraryOptions> map)
    {
        string path = Path.Combine(RepositoryRoot(), "Examples", "Froglet", "interop", folder, "main.flet");
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AllowNativeLibraries(map)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(path), path).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        using FletVirtualMachine machine = new(compilation.Module!, host);
        FletExecutionResult run = machine.Execute();
        Assert.True(run.IsSuccess, $"{run.Error}{Environment.NewLine}{output}");
        return output.ToString();
    }

    /// <summary>
    /// The libraries the tests build: a small C fixture for the edges of the contract, the C++ example and the
    /// Rust example, each compiled once per run into one temporary folder, and only when a test asks for it.
    /// </summary>
    public sealed class Libraries : IDisposable
    {
        private readonly string _directory = Directory.CreateTempSubdirectory("froglet-foreign-libs").FullName;
        private readonly Lazy<string> _fixture;
        private readonly Lazy<string> _wordBag;
        private readonly Lazy<RustCrate> _rust;

        public Libraries()
        {
            _fixture = new Lazy<string>(BuildFixture);
            _wordBag = new Lazy<string>(BuildWordBag);
            _rust = new Lazy<RustCrate>(BuildRust);
        }

        /// <summary>The ill-formed UTF-8 the fixture returns, in its order.</summary>
        internal static readonly byte[][] Samples =
        [
            "plain"u8.ToArray(), [0x63, 0x61, 0x66, 0xC3, 0xA9], [0xFF], [0x61, 0xC3], [0xE0, 0x80, 0x80],
            [0xED, 0xA0, 0x80], [0xF4, 0x90, 0x80, 0x80], [0xF0, 0x9F, 0x90, 0xB8], [0xC0, 0xAF], [0x78, 0xE2, 0x82]
        ];

        public string WordBagLibrary => _wordBag.Value;

        public RustCrate Rust => _rust.Value;

        internal ForeignLibraryHarness FixtureHarness()
        {
            string fixture = _fixture.Value;
            return new ForeignLibraryHarness(options => options.Map("foreignfx", fixture));
        }

        /// <summary>A harness for the system libraries, which their logical names find on their own.</summary>
        internal static ForeignLibraryHarness SystemHarness() => new();

        /// <summary>The example folder a test's program is compiled in, so its include and its manifest apply.</summary>
        public static string Example(string name) =>
            Path.Combine(RepositoryRoot(), "Examples", "Froglet", "interop", name, "test.flet");

        private string BuildFixture()
        {
            StringBuilder samples = new();
            foreach (byte[] sample in Samples)
                samples.Append("    \"").Append(string.Concat(sample.Select(value => $"\\x{value:x2}"))).Append("\",\n");
            // strdup is POSIX, which glibc's -std=c11 hides unless asked for.
            string source = $$"""
                #define _POSIX_C_SOURCE 200809L
                #include <stdbool.h>
                #include <stdint.h>
                #include <stdio.h>
                #include <stdlib.h>
                #include <string.h>
                #define FX __attribute__((visibility("default")))

                static int64_t released;
                static int anchor;
                static const char *const samples[] = {
                {{samples}}};

                FX const char *ffx_null_text(void) { return NULL; }
                FX void *ffx_null_pointer(void) { return NULL; }
                FX void *ffx_anchor(void) { return &anchor; }
                FX void ffx_fill(void **slot) { *slot = &anchor; }
                FX void ffx_clear(void **slot) { *slot = NULL; }
                FX int32_t ffx_sample_count(void) { return (int32_t)(sizeof samples / sizeof samples[0]); }
                FX const char *ffx_sample(int32_t index) { return samples[index]; }
                FX char *ffx_owned(const char *text) { return strdup(text); }
                FX char *ffx_owned_null(void) { return NULL; }
                FX void ffx_release(void *text) { if (text != NULL) released++; free(text); }
                FX int64_t ffx_released(void) { return released; }
                FX int64_t ffx_length(const char *text) { return text == NULL ? -1 : (int64_t)strlen(text); }
                FX void ffx_scale(int32_t *value, double *factor, bool *flag) { *value *= 2; *factor /= 2.0; *flag = !*flag; }
                FX void ffx_reverse(uint8_t *bytes, int64_t count) {
                    for (int64_t low = 0, high = count - 1; low < high; low++, high--) {
                        uint8_t swap = bytes[low]; bytes[low] = bytes[high]; bytes[high] = swap;
                    }
                }
                FX void ffx_big(uint64_t *value) { *value = UINT64_MAX; }
                /* A handle's library: a thing aborts if it is closed twice or read after, whatever the sanitizers. */
                typedef struct FfxThing { int64_t value; int64_t magic; } FfxThing;
                static int64_t things_live, things_closed;
                static FfxThing *ffx_checked(const FfxThing *thing) {
                    if (thing == NULL || thing->magic != 0x46524f47) abort();
                    return (FfxThing *)thing;
                }
                FX FfxThing *ffx_thing_new(int64_t value) {
                    if (value < 0) return NULL;
                    FfxThing *thing = malloc(sizeof *thing);
                    if (thing == NULL) abort();
                    thing->value = value;
                    thing->magic = 0x46524f47;
                    things_live++;
                    return thing;
                }
                FX int32_t ffx_thing_open(int64_t value, FfxThing **slot) {
                    *slot = ffx_thing_new(value);
                    return *slot == NULL ? 1 : 0;
                }
                FX int64_t ffx_thing_value(const FfxThing *thing) { return ffx_checked(thing)->value; }
                FX int64_t ffx_thing_value_or(const FfxThing *thing, int64_t fallback) {
                    return thing == NULL ? fallback : ffx_checked(thing)->value;
                }
                FX void ffx_thing_close(FfxThing *thing) {
                    ffx_checked(thing)->magic = 0;
                    things_live--;
                    things_closed++;
                    free(thing);
                }
                FX int32_t ffx_thing_finish(FfxThing *thing) {
                    int32_t value = (int32_t)ffx_checked(thing)->value;
                    ffx_thing_close(thing);
                    return value;
                }
                FX void ffx_thing_reset(FfxThing **slot, int64_t value) {
                    if (*slot != NULL) ffx_thing_close(*slot);
                    *slot = ffx_thing_new(value);
                }
                FX char *ffx_thing_describe(const FfxThing *thing) {
                    char *text = malloc(32);
                    if (text == NULL) abort();
                    snprintf(text, 32, "thing %lld", (long long)ffx_checked(thing)->value);
                    return text;
                }
                FX int64_t ffx_things_live(void) { return things_live; }
                FX int64_t ffx_things_closed(void) { return things_closed; }
                FX long ffx_long_negate(long value) { return -value; }
                FX unsigned long ffx_ulong_half(unsigned long value) { return value / 2; }
                FX int64_t ffx_long_bits(void) { return (int64_t)(sizeof(long) * 8); }
                /* Lists whose count is not a size_t: a parameter after the count shows it was where C reads it. */
                FX int64_t ffx_count_u8(const int16_t *values, uint8_t count, int64_t after) {
                    int64_t sum = 0;
                    for (uint8_t index = 0; index < count; index++) sum += values[index];
                    return after * 1000000 + sum * 1000 + count;
                }
                FX unsigned long ffx_sum_ulong(const uint8_t *bytes, unsigned long count) {
                    unsigned long sum = 0;
                    for (unsigned long index = 0; index < count; index++) sum += bytes[index];
                    return sum;
                }
                FX int64_t ffx_thing_add(const FfxThing *thing, const uint8_t *bytes, uint32_t count) {
                    int64_t sum = ffx_checked(thing)->value;
                    for (uint32_t index = 0; index < count; index++) sum += bytes[index];
                    return sum * 100 + count;
                }
                """;
            return BuildShared("foreignfx", "foreignfx.c", source, ForeignToolchains.CCompiler!, ["-std=c11"]);
        }

        private string BuildWordBag() =>
            BuildShared("wordbag", "wordbag.cpp",
                File.ReadAllText(Path.Combine(RepositoryRoot(), "Examples", "Froglet", "interop", "cpp", "wordbag.cpp")),
                ForeignToolchains.CppCompiler!, ["-std=c++17"]);

        private string BuildShared(string name, string fileName, string source, string compiler, string[] standard)
        {
            string library = Path.Combine(_directory, OperatingSystem.IsWindows() ? $"{name}.dll"
                : OperatingSystem.IsMacOS() ? $"lib{name}.dylib" : $"lib{name}.so");
            string file = Path.Combine(_directory, fileName);
            File.WriteAllText(file, source);
            List<string> arguments = [.. standard, "-Wall", "-Wextra", "-Werror", "-O1", "-shared", "-fPIC", file, "-o", library];
            if (OperatingSystem.IsMacOS())
                arguments.AddRange(["-install_name", library]);
            (int exitCode, string _, string error) = BoundedProcess.Run(compiler, arguments, _directory);
            Assert.True(exitCode == 0, $"{fileName} did not compile:{Environment.NewLine}{error}");
            return library;
        }

        private RustCrate BuildRust()
        {
            string crate = Path.Combine(RepositoryRoot(), "Examples", "Froglet", "interop", "rust");
            string target = Path.Combine(_directory, "rust-target");
            // The note naming the system libraries a staticlib needs comes from rustc itself; this also builds
            // both crate types the manifest asks for.
            // With a MinGW C compiler the crate is built for the GNU target, whose staticlib gcc can link.
            string? triple = ForeignToolchains.RustTarget;
            List<string> cargo = ["rustc", "--offline", "--release", "--lib", "--target-dir", target];
            if (triple is not null)
                cargo.AddRange(["--target", triple]);
            cargo.AddRange(["--", "--print", "native-static-libs"]);
            (int exitCode, string output, string error) = BoundedProcess.Run(ForeignToolchains.Cargo!, cargo, crate,
                TimeSpan.FromMinutes(5));
            Assert.True(exitCode == 0, $"The Rust crate did not build:{Environment.NewLine}{output}{Environment.NewLine}{error}");
            string line = (output + "\n" + error).Split('\n')
                .FirstOrDefault(text => text.Contains("native-static-libs:", StringComparison.Ordinal)) ?? string.Empty;
            string[] nativeLibraries = line.Length == 0
                ? []
                : line[(line.IndexOf("native-static-libs:", StringComparison.Ordinal) + "native-static-libs:".Length)..]
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string release = triple is null ? Path.Combine(target, "release") : Path.Combine(target, triple, "release");
            string cdylib = Path.Combine(release, OperatingSystem.IsWindows() ? "frogrs.dll"
                : OperatingSystem.IsMacOS() ? "libfrogrs.dylib" : "libfrogrs.so");
            string staticlib = Path.Combine(release,
                OperatingSystem.IsWindows() && triple is null ? "frogrs.lib" : "libfrogrs.a");
            Assert.True(File.Exists(cdylib) && File.Exists(staticlib), "cargo did not produce both crate types.");
            return new RustCrate(cdylib, staticlib, nativeLibraries);
        }

        /// <summary>Builds a C program against the native runtime, with the sanitizers where the compiler has them.</summary>
        internal static string BuildAndRunC(string program)
        {
            string work = Directory.CreateTempSubdirectory("froglet-foreign-utf8").FullName;
            try
            {
                File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
                File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
                File.WriteAllText(Path.Combine(work, "main.c"), program);
                string binary = Path.Combine(work, "decode");
                (int built, string _, string buildError) = BoundedProcess.Run(ForeignToolchains.CCompiler!,
                    ["-std=c11", "-Wall", "-Wextra", "-Werror", "-Wno-overlength-strings", "-O1", "-g",
                        .. ForeignToolchains.SanitizerArguments, "-DFROGLET_TRACK_ALLOCATIONS",
                        "-I", work, Path.Combine(work, "main.c"), Path.Combine(work, "froglet-rt.c"), "-o", binary, "-lm"],
                    work);
                Assert.True(built == 0, $"The decoder test did not compile:{Environment.NewLine}{buildError}");
                (int exitCode, string output, string error) = BoundedProcess.Run(binary, [], work);
                Assert.True(exitCode == 0, $"The decoder test failed ({exitCode}):{Environment.NewLine}{error}");
                return output.Replace("\r\n", "\n");
            }
            finally
            {
                try
                {
                    Directory.Delete(work, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }

        public void Dispose()
        {
            // Loaded libraries stay mapped for the process; a leftover folder is not a failure.
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        public sealed record RustCrate(string Cdylib, string Staticlib, IReadOnlyList<string> NativeStaticLibraries);
    }

    internal static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
