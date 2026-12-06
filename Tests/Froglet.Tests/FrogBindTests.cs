using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using Froglet.Packages.Native.Bind;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>frog bind</c> end to end: real headers read by clang into a package skeleton, the skeleton checked, its native
/// libraries built, and Froglet programs over it run on the VM, the IL tier and a native binary under ASan and UBSan
/// (<see cref="ForeignLibraryHarness"/>). The fixtures are under Fixtures/FrogBind: tally (a C library made for these
/// tests), stb_image (vendored unchanged, a header-only C library) and ministats (a header-only C++ library).
/// </summary>
public sealed class FrogBindTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("frog-bind-tests").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temporary directory is not a test failure.
        }
    }

    // ───────────────────────────── tally: a C library ─────────────────────────────

    private const string TallyRules = """
        lang c
        lib tally
        header vendor/tally.h
        free tally_describe tally_string_free
        macro TALLY_SQUARE(x: int64_t): int64_t
        """;

    [BindFact]
    public async Task ACLibraryBindsToHandlesListsOutParametersARecordAndConstants()
    {
        string package = Package("tally", "tally/tally.h");
        BindOutput output = await Bind(package, TallyRules);

        string raw = Read(package, "tally_raw.flet");
        Assert.Contains("export record TallyStats { count: Int32, sum: Int64, mean: Float }", raw);
        Assert.Contains("export extern \"tally\" {", raw);
        // The opaque struct with exactly one release-named function is a handle, closed by it.
        Assert.Contains("    handle Tally close tally_close   // tally *", raw);
        Assert.Contains("    fun tally_open(name: String?, ref out: Tally): Int32", raw);
        Assert.Contains("    fun tally_add(t: Tally, values: List<Int64>): Int32", raw);
        Assert.Contains("    fun tally_min_max(t: Tally, ref min: Int64, ref max: Int64): Int32", raw);
        Assert.Contains("    fun tally_stats_of(t: Tally): TallyStats", raw);
        Assert.Contains("    fun tally_name(t: Tally): String?", raw);
        Assert.Contains("    fun tally_describe(t: Tally): String? free \"tally_string_free\"", raw);
        Assert.Contains("    fun tally_string_free(text: Pointer?)", raw);
        Assert.Contains("    const TALLY_OK: Int32 = 0", raw);
        Assert.Contains("    const TALLY_MISUSE: Int32 = 21", raw);
        Assert.Contains("    const TALLY_BIG: Int64 = 5000000000", raw);
        Assert.Contains("    const TALLY_RATIO: Float = 0.25", raw);
        Assert.Contains("    const TALLY_VERSION: String = \"1.2.0\"", raw);
        // A static inline function and a macro have no symbol: the shim library exports them.
        Assert.Contains("export extern \"tally_shim\" {", raw);
        Assert.Contains("    fun tally_twice(value: Int64): Int64 as \"tally_shim_tally_twice\"", raw);
        Assert.Contains("    fun TALLY_SQUARE(x: Int64): Int64 as \"tally_shim_TALLY_SQUARE\"", raw);

        string manifest = Read(package, "project.pad");
        Assert.StartsWith("// project.pad — written once by frog bind", manifest);
        Assert.Contains("project tally {\n    version = \"0.1.0\"\n", manifest);
        Assert.Contains("    capabilities ffi\n    include std\n", manifest);
        Assert.Contains("    native tally\n", manifest);
        Assert.Contains("    native tally_shim {\n        source = \"shim\"\n        files = [\"shim.c\"]\n    }\n}\n", manifest);
        Assert.Equal(["tally_shim_TALLY_SQUARE", "tally_shim_tally_twice"],
            output.Plan.Functions.Where(function => function.Shim is not null).Select(function => function.Symbol).Order(StringComparer.Ordinal));

        string abi = Read(package, "abi_check.c");
        Assert.Contains("offsetof(tally_stats, mean)", abi);
        Assert.Contains("_Static_assert((TALLY_MISUSE) == 21LL, \"TALLY_MISUSE is 21\");", abi);
        Assert.Contains("_Static_assert(sizeof(__typeof__(((tally_stats *)0)->count)) == 4 && (__typeof__(((tally_stats *)0)->count))-1 < 0", abi);
    }

    [BindFact]
    public async Task WhatCannotCrossIsListedWithItsReasonNeverDropped()
    {
        string package = Package("tally", "tally/tally.h");
        BindOutput output = await Bind(package, TallyRules);

        string raw = Read(package, "tally_raw.flet");
        Assert.Contains("    // skipped: int tally_printf(tally *, const char *, ...): variadic (Froglet cannot pass '...' yet)", raw);
        Assert.Contains("    // skipped: int tally_each(tally *, void (*)(int64_t)): a callback parameter (void (*)(int64_t)): " +
            "Froglet cannot pass a function to C yet", raw);
        Assert.Equal(["tally_each", "tally_printf"], output.Plan.Skipped.Select(skipped => skipped.Name).Order(StringComparer.Ordinal));
        // Every declaration of the header is bound, skipped or counted: none disappears.
        Assert.Contains("1 macro has no body (include guards and flags)", raw);
    }

    [BindFact]
    public async Task TheBoundCLibraryRunsOnEveryTierAndAHandleUsedAfterDisposeIsFLET3107()
    {
        string package = Package("tally", "tally/tally.h");
        await Bind(package, TallyRules);
        string library = BuildC(package, "libtally", [Path.Combine(Fixtures, "tally", "tally.c"), "-I", Path.Combine(package, "vendor")]);
        string shim = BuildC(package, "libtally_shim", [Path.Combine(package, "shim", "shim.c")]);
        ForeignLibraryHarness harness = new(options =>
        {
            options.Map("tally", library);
            options.Map("tally_shim", shim);
        });

        string source = """
            import tally_raw.*;

            fun kernel(count: Int): Int {
                Tally tally = Tally();
                if (tally_open("scores", tally) != TALLY_OK) { return -1; }
                List<Int64> values = [];
                Int index = 1;
                while (index <= count) {
                    values.add(index);
                    index += 1;
                }
                tally_add(tally, values);
                Int64 low = 0;
                Int64 high = 0;
                tally_min_max(tally, ref low, ref high);
                TallyStats stats = tally_stats_of(tally);
                print(tally_name(tally) ?? "?", tally_describe(tally) ?? "?", low, high, stats.count, stats.mean);
                print(TALLY_VERSION, TALLY_BIG, TALLY_RATIO, tally_twice(21), TALLY_SQUARE(12));
                Int sum = tally_sum(tally);
                tally.dispose();
                return sum;
            }

            fun afterDispose(count: Int): Int {
                Tally tally = Tally();
                tally_open("gone", tally);
                tally.dispose();
                return tally_sum(tally);
            }

            fun empty(count: Int): Int {
                Tally tally = Tally();
                tally_open("empty", tally);
                Int64 low = 0;
                Int64 high = 0;
                Int status = tally_min_max(tally, ref low, ref high);
                tally.dispose();
                return status;
            }
            """;
        string main = Path.Combine(package, "main.flet");
        Assert.Equal("scores scores: 10 values 1 10 10 5.5\n1.2.0 5000000000 0.25 42 144\nok 55",
            harness.RunEverywhereIn(source, main, 10));
        Assert.Equal("error FLET3107", harness.RunEverywhereIn(source.Replace("fun kernel(", "fun unused(").Replace("fun afterDispose(", "fun kernel("), main));
        Assert.Equal("ok 2", harness.RunEverywhereIn(source.Replace("fun kernel(", "fun unused(").Replace("fun empty(", "fun kernel("), main));
    }

    [BindFact]
    public async Task TwoRunsOnTheSameHeadersWriteTheSameBytesAndCheckPasses()
    {
        string package = Package("tally", "tally/tally.h");
        BindOutput first = await Bind(package, TallyRules);
        Dictionary<string, string> written = first.Files.ToDictionary(file => file.Path, file => Read(package, file.Path));

        FrogBind bind = new(package, ClangTool.Find(null));
        BindOutput second = await bind.GenerateAsync(null, null, CancellationToken.None);
        List<(string Path, string What)> again = await bind.WriteAsync(second, CancellationToken.None);

        Assert.All(again.Where(file => file.Path != "bind.rules"), file => Assert.Contains(file.What, new[] { "unchanged", "kept (yours)" }));
        foreach (BindFile file in second.Files)
            Assert.Equal(written[file.Path], Read(package, file.Path));
        // The rules file it rewrote is its own input: a third run changes nothing at all.
        Assert.All(await bind.WriteAsync(await bind.GenerateAsync(null, null, CancellationToken.None), CancellationToken.None),
            file => Assert.Contains(file.What, new[] { "unchanged", "kept (yours)" }));
        BindCheckReport report = await bind.CheckAsync(CancellationToken.None);
        Assert.True(report.Passed, string.Join("\n", report.Stale.Select(stale => stale.Path + ": " + stale.Difference)
            .Concat(report.AbiFailures).Concat(report.ManifestProblems)));
    }

    [BindFact]
    public async Task AHeaderChangedAfterGenerationFailsTheCheckOnTheFilesAndTheAbi()
    {
        string package = Package("tally", "tally/tally.h");
        await Bind(package, TallyRules);
        FrogBind bind = new(package, ClangTool.Find(null));
        string header = Path.Combine(package, "vendor", "tally.h");

        // The library widened a field: the record's layout and a constant moved under the committed binding.
        File.WriteAllText(header, File.ReadAllText(header)
            .Replace("    int32_t count;", "    int64_t count;")
            .Replace("TALLY_MISUSE = 21", "TALLY_MISUSE = 22"));
        BindCheckReport report = await bind.CheckAsync(CancellationToken.None);

        Assert.False(report.Passed);
        Assert.Contains(report.Stale, stale => stale.Path == "tally_raw.flet");
        Assert.Contains(report.Stale, stale => stale.Path == "abi_check.c");
        string abi = Assert.Single(report.AbiFailures);
        Assert.Contains("abi_check.c does not compile against the headers", abi);
        Assert.Contains("TALLY_MISUSE", abi);
        Assert.Contains("tally_stats.count is Int32", abi);
    }

    [BindFact]
    public async Task AManifestWithoutTheFfiCapabilityOrTheNativeLineFailsTheCheck()
    {
        string package = Package("tally", "tally/tally.h");
        await Bind(package, TallyRules);
        string manifest = Path.Combine(package, "project.pad");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("    capabilities ffi\n", "").Replace("        files = [\"shim.c\"]\n", ""));

        BindCheckReport report = await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None);

        Assert.Equal(["project.pad does not declare 'capabilities ffi'",
            "project.pad lacks the library frog bind writes as: native tally_shim { source = \"shim\" files = [\"shim.c\"] }"], report.ManifestProblems);
        Assert.Empty(report.Stale);
    }

    [BindFact]
    public async Task TheAuthorsManifestAndFacadeAreNeverOverwritten()
    {
        string package = Package("tally", "tally/tally.h");
        await Bind(package, TallyRules);
        File.WriteAllText(Path.Combine(package, "tally.flet"), "// mine\n");
        string manifest = Path.Combine(package, "project.pad");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("version = \"0.1.0\"", "version = \"0.1.0\"\n    license = \"MIT\""));

        FrogBind bind = new(package, ClangTool.Find(null));
        List<(string Path, string What)> written = await bind.WriteAsync(await bind.GenerateAsync(null, null, CancellationToken.None), CancellationToken.None);

        Assert.Contains(("tally.flet", "kept (yours)"), written);
        Assert.Contains(("project.pad", "kept (yours)"), written);
        Assert.Equal("// mine\n", Read(package, "tally.flet"));
        Assert.Contains("    license = \"MIT\"\n", Read(package, "project.pad"));
    }

    [BindFact]
    public async Task ARuleOverridesADefaultAndAnUnusedRuleIsAnErrorWithItsPlace()
    {
        string package = Package("tally", "tally/tally.h");
        await Bind(package, TallyRules + "\nrename tally_sum total\nparam tally_min_max min ref Int64\n");
        Assert.Contains("    fun total(t: Tally): Int64 as \"tally_sum\"", Read(package, "tally_raw.flet"));

        FrogBindRulesException error = await Assert.ThrowsAsync<FrogBindRulesException>(() =>
            Bind(package, TallyRules + "\nskip tally_sums\n"));
        Assert.Equal("bind.rules:6:6: 'tally_sums' is not declared by the headers; did you mean 'tally_sum'?",
            Assert.Single(error.Diagnostics).ToString());

        FrogBindRulesException macro = await Assert.ThrowsAsync<FrogBindRulesException>(() =>
            Bind(package, TallyRules.Replace("TALLY_SQUARE(x: int64_t)", "TALLY_SQUARE(int64_t x)")));
        Assert.Equal("bind.rules:5:7: the parameter 'int64_t x' of macro TALLY_SQUARE needs a C type: name: type",
            Assert.Single(macro.Diagnostics).ToString());
    }

    // ───────────────────────────── stb_image: a header-only C library ─────────────────────────────

    private const string StbRules = """
        lang c
        lib stb_image
        header vendor/stb_image.h
        prefix stbi_
        prefix STBI_
        implementation STB_IMAGE_IMPLEMENTATION
        """;

    [BindFact]
    public async Task AHeaderOnlyCLibraryIsCompiledIntoItsShimAndDecodesAPngOnEveryTier()
    {
        string package = Package("stb_image", "stb/stb_image.h");
        await Bind(package, StbRules);

        string raw = Read(package, "stb_image_raw.flet");
        // Its count is an int: the shim takes the list and passes min(length, INT32_MAX), so no length can be wrong.
        Assert.Contains("fun stbi_load_from_memory(buffer: List<UInt8>, ref x: Int32, ref y: Int32, " +
            "ref channels_in_file: Int32, desired_channels: Int32): Pointer? as \"stb_image_shim_stbi_load_from_memory\"", raw);
        Assert.Contains("fun stbi_image_free(retval_from_stbi_load: Pointer?) as \"stb_image_shim_stbi_image_free\"", raw);
        Assert.Contains("// skipped: stbi_uc * stbi_load_from_file(FILE *, int *, int *, int *, int)", raw);
        Assert.Contains("    native stb_image {\n        source = \"shim\"\n        files = [\"shim.c\"]\n", Read(package, "project.pad"));
        Assert.DoesNotContain("native stb_image\n", Read(package, "project.pad"));
        Assert.Contains("#define STB_IMAGE_IMPLEMENTATION", Read(package, "shim/shim.c"));
        Assert.True((await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None)).Passed);

        string library = BuildC(package, "libstb_image", [Path.Combine(package, "shim", "shim.c"), "-lm"]);
        ForeignLibraryHarness harness = new(options => options.Map("stb_image", library));
        byte[] png = Png(3, 2);
        string source = $$"""
            import stb_image_raw.*;

            fun kernel(count: Int): Int {
                List<UInt8> png = [{{string.Join(", ", png)}}];
                Int32 width = 0;
                Int32 height = 0;
                Int32 channels = 0;
                Pointer? pixels = stbi_load_from_memory(png, ref width, ref height, ref channels, 0);
                if (pixels == null) { print(stbi_failure_reason() ?? "?"); return -1; }
                stbi_image_free(pixels);
                print(width, height, channels);
                List<UInt8> junk = [1, 2, 3, 4];
                Pointer? none = stbi_load_from_memory(junk, ref width, ref height, ref channels, 0);
                print(none == null, stbi_failure_reason() ?? "?");
                return count;
            }
            """;
        Assert.Equal("3 2 3\ntrue unknown image type\nok 7", harness.RunEverywhereIn(source, Path.Combine(package, "main.flet"), 7));
    }

    // ───────────────────────────── counts: buffers whose count is not a size_t ─────────────────────────────

    private const string CountsHeader = """
        #include <stddef.h>
        #include <stdint.h>
        typedef struct counts counts;
        counts *counts_open(void);
        void counts_close(counts *c);
        /* Writes min(capacity, 5) bytes "hello" and returns how many. */
        uint32_t counts_fill(char *buffer, uint32_t capacity);
        float counts_sum(const float *values, int n);
        int16_t counts_tiny(int16_t *cells, uint8_t count);
        /* A pointer and a limit, not a buffer and its count. */
        int counts_limit(void *user, size_t memory_limit);
        int counts_bytes(const uint8_t *data, size_t);
        uint32_t counts_title(const counts *c, char *buffer, uint32_t capacity);
        int counts_peek(counts *c, void *out, int size);
        int counts_rank(int *slots, int order);
        int counts_pair(int *a, int a_len, uint16_t *b, uint8_t b_len);
        int counts_unnamed(int *, int count);
        /* A count in bytes joins a list of bytes only. */
        int counts_floats(const float *v, size_t nbytes);
        int counts_doubles(double *v, int size_in_bytes);
        int counts_octets(const uint8_t *data, size_t nbytes);

        #ifdef COUNTS_IMPLEMENTATION
        #include <stdlib.h>
        #include <string.h>
        struct counts { int unused; };
        counts *counts_open(void) { return calloc(1, sizeof(counts)); }
        void counts_close(counts *c) { free(c); }
        uint32_t counts_fill(char *buffer, uint32_t capacity) {
            uint32_t written = capacity < 5 ? capacity : 5;
            memcpy(buffer, "hello", written);
            return written;
        }
        float counts_sum(const float *values, int n) { float sum = 0; for (int i = 0; i < n; i++) sum += values[i]; return sum; }
        int16_t counts_tiny(int16_t *cells, uint8_t count) { for (uint8_t i = 0; i < count; i++) cells[i] = (int16_t)(i * 2); return count; }
        int counts_limit(void *user, size_t memory_limit) { return user == NULL ? (int)memory_limit : -1; }
        int counts_bytes(const uint8_t *data, size_t size) { int sum = 0; for (size_t i = 0; i < size; i++) sum += data[i]; return sum; }
        uint32_t counts_title(const counts *c, char *buffer, uint32_t capacity) { (void)c; return counts_fill(buffer, capacity); }
        int counts_peek(counts *c, void *out, int size) { (void)c; (void)out; return size; }
        int counts_rank(int *slots, int order) { slots[0] = order; return order; }
        int counts_pair(int *a, int a_len, uint16_t *b, uint8_t b_len) { (void)a; (void)b; return a_len + b_len; }
        int counts_unnamed(int *values, int count) { (void)values; return count; }
        int counts_floats(const float *v, size_t nbytes) { (void)v; return (int)nbytes; }
        int counts_doubles(double *v, int size_in_bytes) { (void)v; return size_in_bytes; }
        int counts_octets(const uint8_t *data, size_t nbytes) { int sum = 0; for (size_t i = 0; i < nbytes; i++) sum += data[i]; return sum; }
        #endif
        """;

    [Theory]
    [InlineData("n", true)]
    [InlineData("count", true)]
    [InlineData("capacity", true)]
    [InlineData("out_length", true)]
    [InlineData("nByte", true)]
    [InlineData("num_items", true)]
    [InlineData("bufferSize", true)]
    [InlineData("nmemb", true)]
    [InlineData("cnt", true)]
    [InlineData("len", true)]
    [InlineData("length", true)]
    [InlineData("size", true)]
    [InlineData("sz", true)]
    [InlineData("cap", true)]
    [InlineData("bytes", true)]
    [InlineData("nbytes", true)]
    [InlineData("nbyte", true)]
    [InlineData("items", true)]
    [InlineData("elements", true)]
    [InlineData("elems", true)]
    [InlineData("nelem", true)]
    [InlineData("total", true)]
    [InlineData("num", true)]
    [InlineData("n_rows", true)]
    [InlineData("num_rows", true)]
    [InlineData("nbRows", true)]
    [InlineData("rows", false)]
    [InlineData("memory_limit", false)]
    [InlineData("flags", false)]
    [InlineData("order", false)]
    [InlineData("offset", false)]
    [InlineData("", false)]
    public void ACountIsNamedLikeOne(string name, bool count) => Assert.Equal(count, CBindPlanner.IsCountName(name));

    [Theory]
    [InlineData("nbytes", true)]
    [InlineData("nByte", true)]
    [InlineData("size_in_bytes", true)]
    [InlineData("byte_count", true)]
    [InlineData("NBYTES", true)]
    [InlineData("count", false)]
    [InlineData("size", false)]
    [InlineData("bytecode", false)]
    public void ACountIsNamedInBytes(string name, bool bytes) => Assert.Equal(bytes, CBindPlanner.IsByteCountName(name));

    private string CountsPackage()
    {
        string package = Path.Combine(_root, "counts");
        Directory.CreateDirectory(Path.Combine(package, "vendor"));
        File.WriteAllText(Path.Combine(package, "vendor", "counts.h"), CountsHeader);
        return package;
    }

    [BindFact]
    public async Task ABufferAndANarrowCountAreOneListThatTheShimClampsOnEveryTier()
    {
        string package = CountsPackage();
        await Bind(package, "lang c\nlib counts\nheader vendor/counts.h\nimplementation COUNTS_IMPLEMENTATION\nhandle counts Counts close counts_close\n");

        string raw = Read(package, "counts_raw.flet");
        // A typed buffer and its int, uint32_t or uint8_t count: one list, which the shim passes as min(length, the count's limit).
        Assert.Contains("    fun counts_fill(buffer: List<UInt8>): UInt32 as \"counts_shim_counts_fill\"\n", raw);
        Assert.Contains("    fun counts_sum(values: List<Float32>): Float32 as \"counts_shim_counts_sum\"\n", raw);
        Assert.Contains("    fun counts_tiny(cells: List<Int16>): Int16 as \"counts_shim_counts_tiny\"\n", raw);
        Assert.Contains("    fun counts_peek(c: Counts, out: List<UInt8>): Int32 as \"counts_shim_counts_peek\"\n", raw);
        // The shim is the library: a handle crosses to it.
        Assert.Contains("    fun counts_title(c: Counts, buffer: List<UInt8>): UInt32 as \"counts_shim_counts_title\"\n", raw);
        // A size_t is a count only when named like one, or unnamed.
        Assert.Contains("    fun counts_limit(user: Pointer?, memory_limit: UInt64): Int32 as \"counts_shim_counts_limit\"\n", raw);
        Assert.Contains("    fun counts_bytes(data: List<UInt8>): Int32 as \"counts_shim_counts_bytes\"\n", raw);
        // An int not named like a count stays apart.
        Assert.Contains("    fun counts_rank(ref slots: Int32, order: Int32): Int32 as \"counts_shim_counts_rank\"\n", raw);
        // A count in bytes joins a list of bytes; beside wider elements it would be the wrong length, so it is skipped.
        Assert.Contains("    fun counts_octets(data: List<UInt8>): Int32 as \"counts_shim_counts_octets\"\n", raw);
        Assert.Contains("    // skipped: int counts_floats(const float *, size_t): its count 'nbytes' is in bytes, and a List<Float32> crosses " +
            "with its number of elements: the library would be told the wrong length ('param counts_floats v ref List<Float32>' " +
            "binds it as it is, at your word)\n", raw);
        Assert.Contains("    // skipped: int counts_doubles(double *, int): its count 'size_in_bytes' is in bytes, and a List<Float> crosses", raw);

        string shim = Read(package, "shim/shim.c");
        Assert.Contains("#include <limits.h>\n#include <stddef.h>\n#include <stdint.h>\n", shim);
        Assert.Contains("FROGLET_SHIM_EXPORT uint32_t counts_shim_counts_fill(char *buffer, size_t capacity) {\n" +
            "    return counts_fill(buffer, (uint32_t)(capacity > (size_t)UINT32_MAX ? (size_t)UINT32_MAX : capacity));\n}\n", shim);
        Assert.Contains("(int)(n > (size_t)INT32_MAX ? (size_t)INT32_MAX : n)", shim);
        Assert.Contains("(uint8_t)(count > (size_t)UINT8_MAX ? (size_t)UINT8_MAX : count)", shim);
        Assert.Contains("# param counts_fill buffer List<UInt8>  # default: a char * and its uint32_t count 'capacity' are one list; " +
            "the shim passes min(length, UINT32_MAX)\n", Read(package, "bind.rules"));
        Assert.True((await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None)).Passed);

        string library = BuildC(package, "libcounts", [Path.Combine(package, "shim", "shim.c"), "-I", Path.Combine(package, "vendor")]);
        ForeignLibraryHarness harness = new(options => options.Map("counts", library));
        string source = """
            import counts_raw.*;

            fun kernel(count: Int): Int {
                List<UInt8> three = [0, 0, 0];
                List<UInt8> eight = [0, 0, 0, 0, 0, 0, 0, 0];
                print(counts_fill(three), three, counts_fill(eight), eight);
                List<Float32> values = [1.5, 2.5, 3.0];
                List<Int16> cells = [9, 9, 9, 9];
                List<UInt8> bytes = [1, 2, 3];
                print(counts_sum(values), counts_tiny(cells), cells, counts_limit(null, 42), counts_bytes(bytes));
                Counts? made = counts_open();
                if (made is Counts c) {
                    List<UInt8> two = [0, 0];
                    print(counts_title(c, two), two);
                    c.dispose();
                }
                return count;
            }
            """;
        Assert.Equal("3 [104, 101, 108] 5 [104, 101, 108, 108, 111, 0, 0, 0]\n7 4 [0, 2, 4, 6] 42 6\n2 [104, 101]\nok 7",
            harness.RunEverywhereIn(source, Path.Combine(package, "main.flet"), 7));
    }

    private const string CountTypesHeader = """
        #include <stddef.h>
        #include <stdint.h>
        #include <stdbool.h>
        int t_i8(char *b, int8_t n);
        int t_i16(char *b, int16_t n);
        int t_u16(char *b, uint16_t n);
        int t_u64(char *b, uint64_t n);
        int t_long(char *b, long n);
        int t_ulong(char *b, unsigned long n);
        int t_i64(char *b, int64_t n);
        int t_float(int *v, float n);
        int t_double(int *v, double size);
        int t_bool(int *v, bool count);
        int t_ruled(int *v, uint32_t len);
        int t_sized(int *v, size_t n);
        #ifdef T_IMPLEMENTATION
        int t_i8(char *b, int8_t n) { (void)b; return n; }
        int t_i16(char *b, int16_t n) { (void)b; return n; }
        int t_u16(char *b, uint16_t n) { (void)b; return n; }
        int t_u64(char *b, uint64_t n) { (void)b; return (int)n; }
        int t_long(char *b, long n) { (void)b; return (int)n; }
        int t_ulong(char *b, unsigned long n) { (void)b; return (int)n; }
        int t_i64(char *b, int64_t n) { (void)b; return (int)n; }
        int t_float(int *v, float n) { (void)v; return (int)n; }
        int t_double(int *v, double size) { (void)v; return (int)size; }
        int t_bool(int *v, bool count) { (void)v; return count; }
        int t_ruled(int *v, uint32_t len) { (void)v; return (int)len; }
        int t_sized(int *v, size_t n) { (void)v; return (int)n; }
        #endif
        """;

    [BindFact]
    public async Task EachCountTypeIsClampedToItsOwnLimitAndANonIntegerIsNoCount()
    {
        string package = Path.Combine(_root, "types");
        Directory.CreateDirectory(Path.Combine(package, "vendor"));
        File.WriteAllText(Path.Combine(package, "vendor", "t.h"), CountTypesHeader);
        await Bind(package, "lang c\nlib t\nheader vendor/t.h\nimplementation T_IMPLEMENTATION\nparam t_ruled v List<Int32>\nparam t_sized v List<Int32>\n");

        string shim = Read(package, "shim/shim.c");
        foreach ((string function, string type, string limit) in new[]
        {
            ("t_i8", "int8_t", "INT8_MAX"), ("t_i16", "int16_t", "INT16_MAX"), ("t_u16", "uint16_t", "UINT16_MAX"),
            ("t_u64", "uint64_t", "UINT64_MAX"), ("t_long", "long", "LONG_MAX"), ("t_ulong", "unsigned long", "ULONG_MAX"),
            ("t_i64", "int64_t", "INT64_MAX")
        })
            Assert.Contains($"    return {function}(b, ({type})(n > (size_t){limit} ? (size_t){limit} : n));\n", shim);
        // A param rule's list is clamped the same way; a size_t count passes as it is.
        Assert.Contains("    return t_sized(v, n);\n", shim);
        Assert.Contains("    return t_ruled(v, (uint32_t)(len > (size_t)UINT32_MAX ? (size_t)UINT32_MAX : len));\n", shim);
        string raw = Read(package, "t_raw.flet");
        Assert.Contains("    fun t_ruled(v: List<Int32>): Int32 as \"t_shim_t_ruled\"\n", raw);
        // A float or a bool is not a count.
        Assert.Contains("    fun t_float(ref v: Int32, n: Float32): Int32 as \"t_shim_t_float\"\n", raw);
        Assert.Contains("    fun t_double(ref v: Int32, size: Float): Int32 as \"t_shim_t_double\"\n", raw);
        Assert.Contains("    fun t_bool(ref v: Int32, count: Bool): Int32 as \"t_shim_t_bool\"\n", raw);
        Assert.True((await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None)).Passed);
    }

    [BindFact]
    public async Task ATypedBufferWithANarrowCountIsSkippedWhenTheShimCannotCallTheLibrary()
    {
        string package = CountsPackage();
        await Bind(package, "lang c\nlib counts\nheader vendor/counts.h\nhandle counts Counts close counts_close\n");

        string raw = Read(package, "counts_raw.flet");
        Assert.Contains("    // skipped: uint32_t counts_fill(char *, uint32_t): its count 'capacity' is a uint32_t, not a size_t: beside it, " +
            "a list could be shorter than the count says, and the shim that would clamp it cannot call counts from another library " +
            "('param counts_fill buffer ref List<UInt8>' binds it as it is, at your word)\n", raw);
        // Two buffers: the reason names the first; an unnamed one by the name a rule gives it.
        Assert.Contains("    // skipped: int counts_pair(int *, int, uint16_t *, uint8_t): its count 'a_len' is a int", raw);
        Assert.Contains("('param counts_unnamed arg1 ref List<Int32>' binds it as it is", raw);
        Assert.Contains("    // skipped: float counts_sum(const float *, int): its count 'n'", raw);
        Assert.Contains("    // skipped: uint32_t counts_title(const counts *, char *, uint32_t): its count 'capacity'", raw);
        // A void * stays a Pointer: no list to overrun.
        Assert.Contains("    fun counts_peek(c: Counts, out: Pointer?, size: Int32): Int32\n", raw);
        Assert.Contains("    fun counts_limit(user: Pointer?, memory_limit: UInt64): Int32\n", raw);
        Assert.Contains("    fun counts_bytes(data: List<UInt8>): Int32\n", raw);
        Assert.Contains("    fun counts_octets(data: List<UInt8>): Int32\n", raw);
        Assert.Contains("    // skipped: int counts_floats(const float *, size_t): its count 'nbytes' is in bytes", raw);
        Assert.Contains("    // skipped: int counts_doubles(double *, int): its count 'size_in_bytes' is in bytes", raw);
        Assert.DoesNotContain("counts_shim", raw);
        Assert.False(File.Exists(Path.Combine(package, "shim", "shim.c")));

        // A list without a shim would pass a size_t where the library takes a uint32_t: the rule says to keep it apart.
        FrogBindRulesException unsafeList = await Assert.ThrowsAsync<FrogBindRulesException>(() => Bind(package,
            "lang c\nlib counts\nheader vendor/counts.h\nparam counts_fill buffer List<UInt8>\n"));
        Assert.Equal("bind.rules:4:26: a list crosses as a pointer and a size_t, and counts_fill takes a uint32_t after buffer: " +
            "write ref List<UInt8> to keep its count apart", Assert.Single(unsafeList.Diagnostics).ToString());

        // A param rule binds it as it is, at the author's word.
        await Bind(package, "lang c\nlib counts\nheader vendor/counts.h\nhandle counts Counts close counts_close\n" +
            "param counts_fill buffer ref List<UInt8>\nparam counts_floats v ref List<Float32>\n");
        Assert.Contains("    fun counts_floats(ref v: List<Float32>, nbytes: UInt64): Int32\n", Read(package, "counts_raw.flet"));
        string ruled = Read(package, "counts_raw.flet");
        Assert.Contains("    fun counts_fill(ref buffer: List<UInt8>, capacity: UInt32): UInt32\n", ruled);
        // The rule names counts_fill's buffer, not every parameter called buffer.
        Assert.Contains("    // skipped: uint32_t counts_title(const counts *, char *, uint32_t): its count 'capacity'", ruled);
        Assert.True((await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None)).Passed);
    }

    [BindFact]
    public async Task ThePackageRuleNamesTheProjectApartFromTheLibrary()
    {
        string package = Package("tally", "tally/tally.h");
        await Bind(package, TallyRules + "\npackage lilyframe.tally\ndefine TALLY_A=1\ndefine TALLY_B");
        Assert.Contains("project lilyframe.tally {\n", Read(package, "project.pad"));
        Assert.Contains("        defines = [\"TALLY_A=1\", \"TALLY_B\"]\n", Read(package, "project.pad"));
        Assert.Contains("package lilyframe.tally\n", Read(package, "bind.rules"));
        Assert.True(File.Exists(Path.Combine(package, "tally_raw.flet")));

        FrogBindRulesException error = await Assert.ThrowsAsync<FrogBindRulesException>(() => Bind(package, TallyRules + "\npackage lily frame"));
        Assert.Equal("bind.rules:6:14: 'package' takes no more than this: package <name or owner.name>", Assert.Single(error.Diagnostics).ToString());
        error = await Assert.ThrowsAsync<FrogBindRulesException>(() => Bind(package, TallyRules + "\npackage lily..frame"));
        Assert.Equal("bind.rules:6:9: 'lily..frame' is not a package name: words of letters, digits and underscores joined by '.' or '-' (owner.name)",
            Assert.Single(error.Diagnostics).ToString());
    }

    // ───────────────────────────── ministats: a header-only C++ library ─────────────────────────────

    private const string MinistatsRules = """
        lang c++
        lib stats
        header vendor/ministats.hpp
        instantiate ministats::median<std::int64_t> as median_i64
        """;

    [BindFact(cpp: true)]
    public async Task AHeaderOnlyCppLibraryBindsItsClassStringsVectorsAndATemplate()
    {
        string package = Package("stats", "ministats/ministats.hpp");
        await Bind(package, MinistatsRules);

        string raw = Read(package, "stats_raw.flet");
        Assert.Contains("    handle Bag close stats_Bag_free   // ministats::Bag *", raw);
        Assert.Contains("    handle Int64Vector close stats_int64_vector_free", raw);
        Assert.Contains("    const Mode_Median: Int32 = 1", raw);
        Assert.Contains("    fun stats_Bag_new_2(name: String, name_length: UInt64): Bag?", raw);
        Assert.Contains("    fun stats_Bag_add_2(self: Bag, values: List<Int64>)", raw);
        Assert.Contains("    fun stats_Bag_name(self: Bag): String? free \"stats_string_free\"", raw);
        Assert.Contains("    fun stats_Bag_sorted(self: Bag): Int64Vector?", raw);
        Assert.Contains("    fun stats_median_i64(values: List<Int64>): Int64", raw);
        Assert.Contains("    fun stats_take_error(): Int64", raw);
        Assert.Contains("    native stats {\n        source = \"shim\"\n        files = [\"shim.cpp\"]\n", Read(package, "project.pad"));

        string shim = Read(package, "shim/shim.cpp");
        Assert.Contains("FROGLET_ERRORS(stats)", shim);
        // Every export is noexcept and guarded: no C++ exception reaches the C boundary.
        foreach (string line in shim.Split('\n').Where(line => line.StartsWith("FROGLET_EXPORT", StringComparison.Ordinal)))
            Assert.EndsWith("noexcept {", line);
        Assert.Contains("overload ministats::Bag::add(std::int64_t) _1  # default", Read(package, "bind.rules"));
        Assert.True((await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None)).Passed);
    }

    [BindFact(cpp: true)]
    public async Task TheBoundCppLibraryRunsOnEveryTierAndItsExceptionsBecomeFrogletErrors()
    {
        string package = Package("stats", "ministats/ministats.hpp");
        await Bind(package, MinistatsRules);
        string library = BuildCpp(package, "libstats");
        ForeignLibraryHarness harness = new(options => options.Map("stats", library));

        // The program is the generated facade (check() and toInt64List) followed by the test's functions.
        string facade = Read(package, "stats.flet");
        string source = facade + """

            fun kernel(count: Int): Int {
                Bag? made = stats_Bag_new_2("pond", "pond".utf8Length);
                check();
                if (made is Bag bag) {
                    List<Int64> values = [];
                    Int index = 0;
                    while (index < count) {
                        values.add((index * 37) % 11);
                        index += 1;
                    }
                    stats_Bag_add_2(bag, values);
                    stats_Bag_add_1(bag, 100);
                    Int64Vector? sorted = stats_Bag_sorted(bag);
                    check();
                    if (sorted is Int64Vector vector) {
                        print(toInt64List(vector));
                    }
                    print(stats_Bag_name(bag) ?? "?", Int(stats_Bag_size(bag)), stats_median_i64(values));
                    print(stats_greet("frog", 4) ?? "?");
                    bag.dispose();
                    return count;
                }
                return -1;
            }

            fun outOfRange(count: Int): Int {
                Bag? made = stats_Bag_new_1();
                if (made is Bag bag) {
                    using var held = bag {
                        Int64 value = stats_Bag_at(held, 3);
                        check();
                        return value;
                    }
                }
                return -1;
            }

            fun medianOfNothing(count: Int): Int {
                List<Int64> none = [];
                Int64 value = stats_median_i64(none);
                check();
                return value;
            }

            fun recovers(count: Int): Int {
                List<Int64> none = [];
                stats_median_i64(none);
                Int64 first = stats_take_error();
                List<Int64> three = [3, 1, 2];
                Int64 value = stats_median_i64(three);
                Int64 second = stats_take_error();
                return first * 100 + value * 10 + second;
            }
            """;
        string path = Path.Combine(package, "stats.flet");
        Assert.Equal("[0, 1, 4, 5, 8, 9, 100]\npond 7 5\nhello frog\nok 6", harness.RunEverywhereIn(source, path, 6));
        Assert.Equal("error OUT_OF_RANGE", harness.RunEverywhereIn(Entry(source, "outOfRange"), path));
        Assert.Equal("error INVALID_ARGUMENT", harness.RunEverywhereIn(Entry(source, "medianOfNothing"), path));
        // The exception's code is read once, by the next take_error, and then the thread is clean again.
        Assert.Equal("ok 220", harness.RunEverywhereIn(Entry(source, "recovers"), path));
    }

    // ───────────────────────────── system headers ─────────────────────────────

    [BindFact]
    public async Task TheSystemZlibHeaderBindsAndItsVersionAndChecksumRunEverywhere()
    {
        const string header = "/usr/include/zlib.h";
        if (!File.Exists(header) || ForeignToolchains.MissingReason(ForeignRequirement.Zlib) is not null)
            return;
        string package = Path.Combine(_root, "zlib");
        Directory.CreateDirectory(package);
        // Named as #include writes it: clang finds it, and nothing of this machine's folders is written down.
        BindOutput output = await Bind(package, $"lang c\nlib z\nheader <zlib.h>\nprefix z\nprefix Z\nprefix crc32\nprefix adler32\nprefix compress\nprefix uncompress\nprefix deflate\nprefix inflate\nprefix gz\n");
        Assert.True(output.Plan.Functions.Count > 10);
        Assert.True((await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None)).Passed);

        string raw = Read(package, "z_raw.flet");
        Assert.Contains("generated by frog bind from zlib.h.", raw);
        Assert.Contains("#include <zlib.h>\n", Read(package, "abi_check.c"));
        Assert.All(output.Files, file => Assert.DoesNotContain("/usr/include", file.Text));
        Assert.Contains("    const Z_OK: Int32 = 0", raw);
        Assert.Contains("    fun zlibVersion(): String?", raw);
        // z_size_t is a size_t: crc32_z takes a list; crc32's uInt count could say more than its list holds.
        Assert.Contains("    fun crc32_z(crc: CULong, buf: List<UInt8>): CULong\n", raw);
        Assert.Contains("    // skipped: uLong crc32(uLong, const Bytef *, uInt): its count 'len' is a uInt, not a size_t", raw);
        ForeignLibraryHarness harness = new();
        string source = """
            import z_raw.*;

            fun kernel(count: Int): Int {
                String version = zlibVersion() ?? "";
                List<UInt8> text = [104, 101, 108, 108, 111];
                print(version.length > 0, Z_OK, Z_STREAM_END, Int(crc32_z(0, text)));
                return count;
            }
            """;
        Assert.Equal("true 0 1 907060870\nok 3", harness.RunEverywhereIn(source, Path.Combine(package, "main.flet"), 3));
    }

    [BindFact]
    public async Task ASystemHeaderClangCannotFindIsReportedWithWhatToDo()
    {
        string package = Path.Combine(_root, "missing");
        Directory.CreateDirectory(package);
        FrogBindException error = await Assert.ThrowsAsync<FrogBindException>(() =>
            Bind(package, "lang c\nlib nothing\nheader <froglet_no_such_header.h>\n"));
        Assert.Equal("clang does not find <froglet_no_such_header.h> on its include path.", error.Message);
        Assert.Contains("-I <folder>", error.Hint);
    }

    [BindFact]
    public async Task AnUnnamedCParameterIsNamedByItsPositionInRulesAndDecisions()
    {
        string package = Package("tally", "tally/tally.h");
        string header = Path.Combine(package, "vendor", "tally.h");
        File.WriteAllText(header, File.ReadAllText(header).Replace("int tally_add(tally *t, const int64_t *values, size_t count);",
            "int tally_add(tally *, const int64_t *, size_t);"));
        await Bind(package, TallyRules);
        Assert.Contains("# param tally_add arg2 List<Int64>  # default", Read(package, "bind.rules"));

        await Bind(package, TallyRules + "\nparam tally_add arg2 ref List<Int64>\n");
        Assert.Contains("    fun tally_add(arg1: Tally, ref arg2: List<Int64>, arg3: UInt64): Int32", Read(package, "tally_raw.flet"));
        FrogBindRulesException error = await Assert.ThrowsAsync<FrogBindRulesException>(() =>
            Bind(package, TallyRules + "\nparam tally_add arg7 Int\n"));
        Assert.Equal("bind.rules:6:17: tally_add has no parameter 'arg7'; did you mean 'arg1'?", Assert.Single(error.Diagnostics).ToString());
    }

    // ───────────────────────────── every file, as committed ─────────────────────────────

    /// <summary>
    /// Every file frog bind writes for a fixture is compared with the committed one under expected/: the line-by-line
    /// assertions above say what matters, these say nothing else changed. FROG_BIND_UPDATE_GOLDEN=1 rewrites them;
    /// review the diff before committing it.
    /// </summary>
    [BindTheory]
    [InlineData("tally", "tally", TallyRules)]
    [InlineData("stb", "stb_image", StbRules)]
    [InlineData("ministats", "stats", MinistatsRules)]
    [InlineData("edges", "edges", null)]
    [InlineData("cppedges", "cppedges", null)]
    public async Task EveryWrittenFileMatchesTheCommittedOne(string fixture, string library, string? rules)
    {
        string package = FixturePackage(fixture, library);
        await Bind(package, rules ?? File.ReadAllText(Path.Combine(Fixtures, fixture, FrogBindRules.FileName)).TrimEnd('\n'));

        string expected = Path.Combine(Fixtures, fixture, "expected");
        List<string> written = Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(package, path).Replace('\\', '/'))
            .Where(path => !path.StartsWith("vendor/", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        if (Environment.GetEnvironmentVariable("FROG_BIND_UPDATE_GOLDEN") == "1")
        {
            if (Directory.Exists(expected))
                Directory.Delete(expected, recursive: true);
            foreach (string file in written)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(expected, file))!);
                File.Copy(Path.Combine(package, file), Path.Combine(expected, file));
            }
        }
        List<string> committed = Directory.EnumerateFiles(expected, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(expected, path).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(committed, written);
        foreach (string file in written)
            Assert.Equal(File.ReadAllText(Path.Combine(expected, file)).Replace("\r\n", "\n"), Read(package, file));
    }

    // ───────────────────────────── edges: every C decision once ─────────────────────────────

    [BindFact]
    public async Task EveryCRuleKindChangesItsDeclarationAndTheShimNeedsItsIncludeFolderNextToIt()
    {
        string package = FixturePackage("edges", "edges");
        BindOutput output = await Bind(package, File.ReadAllText(Path.Combine(Fixtures, "edges", FrogBindRules.FileName)).TrimEnd('\n'));

        string raw = Read(package, "edges_raw.flet");
        Assert.Contains("handle Ruled close edges_ruled_finish", raw);
        Assert.Contains("fun edges_better(", raw);
        Assert.DoesNotContain("fun edges_renamed(", raw);
        Assert.Contains("// skipped: ", raw);
        Assert.Contains("edges_skipped_by_rule", raw);
        Assert.Contains("free \"edges_string_free\"", raw);
        // A shim reading the library's include folder: frog install builds it with -D only, so the plan says so and
        // the check, which compiles the shim exactly as install does, fails on that include and nothing else.
        Assert.Contains(output.Plan.Notes, note => note.Contains("'vendor/include'", StringComparison.Ordinal) && note.Contains("-D definitions only", StringComparison.Ordinal));
        BindCheckReport report = await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None);
        Assert.Empty(report.Stale);
        string failure = Assert.Single(report.AbiFailures);
        Assert.Contains("shim", failure);
        Assert.Contains("edges_config.h", failure);
        Assert.DoesNotContain("abi_check.c does not compile", failure);

        // Vendored next to the header, the include folder is no longer needed by the shim and the check passes.
        foreach (string file in Directory.EnumerateFiles(Path.Combine(package, "vendor", "include")))
            File.Copy(file, Path.Combine(package, "vendor", Path.GetFileName(file)));
        Assert.True((await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None)).Passed);
    }

    // ───────────────────────────── cppedges: every C++ decision once ─────────────────────────────

    [BindFact(cpp: true)]
    public async Task EveryCppConstructThatCrossesRunsOnEveryTier()
    {
        string package = FixturePackage("cppedges", "cppedges");
        await Bind(package, File.ReadAllText(Path.Combine(Fixtures, "cppedges", FrogBindRules.FileName)).TrimEnd('\n'));
        Assert.True((await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None)).Passed);
        string library = BuildCpp(package, "libcppedges");
        ForeignLibraryHarness harness = new(options => options.Map("cppedges", library));

        string source = Read(package, "cppedges.flet") + """

            fun kernel(count: Int): Int {
                Counter? made = cppedges_Counter_new_2(2);
                check();
                if (made is Counter counter) {
                    cppedges_Counter_bump_1(counter, true);
                    cppedges_Counter_bump_2(counter, 3, 2);
                    List<Int64> values = [1, 2, 3, 4];
                    print(cppedges_Counter_count(counter), Int(cppedges_Counter_total(counter, values)), cppedges_Counter_color(counter) == Blue);
                    cppedges_Counter_rename(counter, "frog");
                    print(cppedges_Counter_label(counter) ?? "?", cppedges_Counter_view(counter) ?? "?");
                    Counter? copied = cppedges_Counter_copy(counter);
                    if (copied is Counter copy) {
                        cppedges_Counter_merge(counter, copy);
                        cppedges_Counter_absorb(counter, copy);
                        copy.dispose();
                    }
                    print(cppedges_Counter_count(counter));
                    UInt8Vector? bytes = cppedges_Counter_bytes(counter);
                    if (bytes is UInt8Vector held) { print(toUInt8List(held)); }
                    FloatVector? ratios = cppedges_Counter_ratios();
                    if (ratios is FloatVector both) { print(toFloatList(both)); }
                    cppedges_Counter_paint(counter, Green);
                    print(cppedges_Counter_count(counter), cppedges_Counter_limit());
                    counter.dispose();
                }
                print(cppedges_to_int(2.75), cppedges_twice_1(21), cppedges_twice_real(1.5), cppedges_is_even(4), cppedges_deep(41), again());
                List<Float> halves = [0.5, 1.5];
                print(cppedges_join("ab", 2, "cd", 2) ?? "?", cppedges_first_double(halves), cppedges_favorite() == Green, Size_Huge);
                return count;
            }

            fun firstOfNothing(count: Int): Int {
                List<Float> none = [];
                cppedges_first_double(none);
                check();
                return count;
            }

            fun failsWithOne(count: Int): Int { cppedges_fail(1); check(); return count; }
            fun failsWithTwo(count: Int): Int { cppedges_fail(2); check(); return count; }
            fun failsWithThree(count: Int): Int { cppedges_fail(3); check(); return count; }
            fun failsWithFour(count: Int): Int { cppedges_fail(4); check(); return count; }
            fun failsWithNothing(count: Int): Int { cppedges_fail(0); check(); return count; }
            """;
        string path = Path.Combine(package, "cppedges.flet");
        Assert.Equal("10 10 true\nfrog frog\n30\n[1, 2, 3]\n[0.5, 0.25]\n5 100\n2 42 3 true 42 9\nabcd 0.5 true 5000000000\nok 3",
            harness.RunEverywhereIn(source, path, 3));
        Assert.Equal("error OUT_OF_RANGE", harness.RunEverywhereIn(Entry(source, "firstOfNothing"), path));
        Assert.Equal("error INVALID_ARGUMENT", harness.RunEverywhereIn(Entry(source, "failsWithOne"), path));
        Assert.Equal("error OUT_OF_MEMORY", harness.RunEverywhereIn(Entry(source, "failsWithTwo"), path));
        Assert.Equal("error CPP_EXCEPTION", harness.RunEverywhereIn(Entry(source, "failsWithThree"), path));
        Assert.Equal("error CPP_EXCEPTION", harness.RunEverywhereIn(Entry(source, "failsWithFour"), path));
        Assert.Equal("ok 4", harness.RunEverywhereIn(Entry(source, "failsWithNothing"), path, 4));
    }

    // ───────────────────────────── rules that do not apply ─────────────────────────────

    [BindFact]
    public async Task ACRuleThatCannotApplyNamesWhatItAppliesTo()
    {
        string package = Package("tally", "tally/tally.h");
        FrogBindRulesException error = await Assert.ThrowsAsync<FrogBindRulesException>(() => Bind(package, """
            lang c
            lib tally
            header vendor/tally.h
            instantiate foo<int> as f
            overload foo(int) x
            free tally_sum tally_string_free
            owned tally_name
            borrowed tally_nope
            handle tally T close tally_nope
            skip tally_nope
            rename tally_opn x
            param tally_add vales List<Int64>
            free tally_stats_of tally_string_free
            owned tally_sum
            """));
        Assert.Equal([
            "bind.rules:4:1: 'instantiate' applies to C++ bindings; this one is C",
            "bind.rules:5:1: 'overload' applies to C++ bindings; this one is C",
            "bind.rules:6:6: tally_sum returns int64_t: 'free' applies to char * results",
            "bind.rules:7:7: tally_name returns const char *: 'owned' applies to results of a handle's type",
            "bind.rules:8:10: 'tally_nope' is not declared by the headers; did you mean 'tally_open'?",
            "bind.rules:9:22: 'tally_nope' is not a function of the headers; did you mean 'tally_open'?",
            "bind.rules:10:6: 'tally_nope' is not declared by the headers; did you mean 'tally_open'?",
            "bind.rules:11:8: 'tally_opn' is not declared by the headers; did you mean 'tally_open'?",
            "bind.rules:12:17: tally_add has no parameter 'vales'; did you mean 'values'?",
            "bind.rules:13:6: tally_stats_of returns tally_stats: 'free' applies to char * results",
            "bind.rules:14:7: tally_sum returns int64_t: 'owned' applies to results of a handle's type",
        ], error.Diagnostics.Select(diagnostic => diagnostic.ToString()));
    }

    [BindFact(cpp: true)]
    public async Task ACppRuleThatMissesSuggestsWhatTheHeadersHave()
    {
        string package = Package("stats", "ministats/ministats.hpp");
        FrogBindRulesException error = await Assert.ThrowsAsync<FrogBindRulesException>(() => Bind(package, MinistatsRules + """

            handle Bag B close stats_Bag_free
            instantiate ministats::medain<int> as m
            instantiate ministats::median<int, int> as m2
            overload ministats::Bag::ad(int) x
            skip ministats::Bog
            rename stats_nope x
            free stats_greet stats_string_free
            """));
        Assert.Equal([
            "bind.rules:5:1: 'handle' applies to C bindings; a C++ binding's shim decides it from the C++ types",
            "bind.rules:6:13: 'ministats::medain' is not a function template of the headers; did you mean 'ministats::median'?",
            "bind.rules:7:13: ministats::median takes 1 template argument(s), not 2",
            "bind.rules:8:10: 'ministats::Bag::ad(int)' is not an overloaded function of the headers; the overloads of ministats::Bag::add are " +
                "ministats::Bag::add(std::int64_t) and ministats::Bag::add(const std::vector<std::int64_t> &)",
            "bind.rules:9:6: 'ministats::Bog' is not a class, function or enum of the headers; did you mean 'ministats::Bag'?",
            "bind.rules:10:8: 'stats_nope' is not a function of the shim; the names are stats_<Class>_<method> and stats_<function>",
            "bind.rules:11:1: 'free' applies to C bindings; a C++ binding's shim decides it from the C++ types",
        ], error.Diagnostics.Select(diagnostic => diagnostic.ToString()));
    }

    // ───────────────────────────── rules ─────────────────────────────

    [Theory]
    [InlineData("lang c\nlib tally\nhande tally Tally close tally_close\n", "bind.rules:3:1: unknown rule 'hande'; did you mean 'handle'?")]
    [InlineData("lang c\nlib tally\nhandle tally Tally clse tally_close\n", "bind.rules:3:20: expected 'close' here, found 'clse': handle <C type> <Name> close <function>")]
    [InlineData("lang c\nlib tally\nhandle tally Tally close\n", "bind.rules:3:25: 'handle' needs more: handle <C type> <Name> close <function>")]
    [InlineData("lang cobol\n", "bind.rules:1:6: unknown language 'cobol': c or c++")]
    [InlineData("lang rust\n", "bind.rules:1:6: " + FrogBindRules.RustRefusal)]
    [InlineData("lang c\ncrate foo path ../foo\n", "bind.rules:2:1: unknown rule 'crate'; the rules are lang, lib, package, header, prefix, includedir, define, handle, free, " +
        "borrowed, owned, skip, rename, param, implementation, instantiate, macro, overload")]
    [InlineData("lib my-lib\n", "bind.rules:1:5: 'my-lib' is not a library name: letters, digits and underscores, as extern \"name\" takes")]
    [InlineData("lang c\nrename tally_sum 9total\n", "bind.rules:2:18: '9total' is not a Froglet name: letters, digits and underscores")]
    public void ARulesErrorNamesItsLineAndColumnAndWhatWasExpected(string text, string expected)
    {
        FrogBindRules rules = FrogBindRules.Parse(text);
        Assert.Equal(expected, Assert.Single(rules.Diagnostics).ToString());
    }

    [Fact]
    public void TheDecisionsAreRewrittenButALineUncommentedAboveOrBelowTheMarkerIsTheAuthors()
    {
        string rendered = FrogBindRules.Render(["lang c", "lib tally"],
            ["handle tally Tally close tally_close  # default: one release", "# a note, not a rule"]);
        Assert.Equal("""
            lang c
            lib tally

            # ─── frog bind's decisions (rewritten by every run; uncomment a line above the marker to change it) ───
            # handle tally Tally close tally_close  # default: one release
            #   a note, not a rule

            """.Replace("\r\n", "\n"), rendered);

        FrogBindRules parsed = FrogBindRules.Parse(rendered.Replace("# handle tally Tally close tally_close", "handle tally Tally close tally_close"));
        Assert.Empty(parsed.Diagnostics);
        Assert.Equal("tally_close", Assert.Single(parsed.OfKind("handle"))[3]);
        Assert.Contains("handle tally Tally close tally_close  # default: one release", parsed.AuthorLines);
        // The rendered decisions are not the author's: rendering what was parsed again does not duplicate them.
        Assert.DoesNotContain(parsed.AuthorLines, line => line.StartsWith("#   a note", StringComparison.Ordinal));
    }

    [Fact]
    public void SettingsComeFromTheRulesAndTheCommandLineRewritesOnlyThem()
    {
        FrogBindRules rules = FrogBindRules.Parse("# my notes\nlang c++\nlib stats\nheader a.hpp\nprefix ms_\nskip ms_debug\n");
        Assert.Empty(rules.Diagnostics);
        Assert.Equal(FrogBindLanguage.Cpp, rules.Settings.Language);
        Assert.Equal("stats", rules.Settings.Library);
        Assert.Equal(["a.hpp"], rules.Settings.Headers);
        Assert.Equal(["ms_"], rules.Settings.Prefixes);

        FrogBindSettings given = new() { Language = FrogBindLanguage.C, Library = "other", Package = "owner.other" };
        given.Headers.Add("b.h");
        List<string> lines = FrogBindRules.WithSettings(rules.AuthorLines, given);
        Assert.Contains("# my notes", lines);
        Assert.Contains("skip ms_debug", lines);
        Assert.Contains("lang c", lines);
        Assert.Contains("lib other", lines);
        Assert.Contains("package owner.other", lines);
        Assert.Contains("header b.h", lines);
        Assert.DoesNotContain("lib stats", lines);
        Assert.DoesNotContain("header a.hpp", lines);
    }

    // ───────────────────────────── names ─────────────────────────────

    [Theory]
    [InlineData("sqlite3_stmt", "", "Sqlite3Stmt")]
    [InlineData("sqlite3_stmt", "sqlite3_", "Stmt")]
    [InlineData("gzFile_s", "gz", "FileS")]
    [InlineData("string", "", "StringHandle")]
    [InlineData("tally", "", "Tally")]
    public void ATypeNameIsPascalCaseWithoutThePrefixAndNeverABuiltIn(string cName, string prefix, string expected) =>
        Assert.Equal(expected, BindNames.TypeName(cName, prefix.Length == 0 ? [] : [prefix]));

    [Theory]
    [InlineData("sqlite3_finalize", "finalize")]
    [InlineData("sqlite3_close_v2", "close")]
    [InlineData("tally_close", "close")]
    [InlineData("SDL_DestroyWindow", "destroy")]
    [InlineData("sqlite3_column_bytes", null)]
    [InlineData("closest_point", null)]
    public void AReleaseIsRecognisedByItsWords(string function, string? expected) =>
        Assert.Equal(expected, BindNames.CloseWord(function));

    [Theory]
    [InlineData("tally_open", "open")]
    [InlineData("SDL_CreateWindow", "create")]
    [InlineData("stats_Bag_new", "new")]
    [InlineData("tally_sum", null)]
    public void AnOwnerIsRecognisedByItsWords(string function, string? expected) =>
        Assert.Equal(expected, BindNames.OwnerWord(function));

    [Fact]
    public void AParameterNameThatIsAFrogletKeywordOrMissingIsRenamed()
    {
        HashSet<string> taken = [];
        Assert.Equal("fun_", BindNames.Parameter("fun", 0, taken));
        Assert.Equal("arg2", BindNames.Parameter("", 1, taken));
        Assert.Equal("value", BindNames.Parameter("value", 2, taken));
        Assert.Equal("value2", BindNames.Parameter("value", 3, taken));
        Assert.Equal("p9lives", BindNames.Parameter("9lives", 4, taken));
        Assert.Equal("String_", BindNames.Parameter("String", 5, taken));
    }

    // ───────────────────────────── C types, one spelling at a time ─────────────────────────────

    [Theory]
    [InlineData("short", "Scalar|Int16|short||")]
    [InlineData("unsigned short int", "Scalar|UInt16|unsigned short||")]
    [InlineData("long long", "Scalar|Int64|long long||")]
    [InlineData("unsigned long long int", "Scalar|UInt64|unsigned long long||")]
    [InlineData("long", "Scalar|CLong|long||")]
    [InlineData("unsigned long", "Scalar|CULong|unsigned long||")]
    [InlineData("unsigned", "Scalar|UInt32|unsigned||")]
    [InlineData("signed", "Scalar|Int32|signed||")]
    [InlineData("int", "Scalar|Int32|int||")]
    [InlineData("const int", "Scalar|Int32|int|const|")]
    [InlineData("volatile int", "Scalar|Int32|int||")]
    [InlineData("int __attribute__((aligned(8)))", "Scalar|Int32|int||")]
    [InlineData("char", "Scalar|Int8|char| char plain|")]
    [InlineData("signed char", "Scalar|Int8|signed char| char|")]
    [InlineData("unsigned char", "Scalar|UInt8|unsigned char| char|")]
    [InlineData("float", "Scalar|Float32|float||")]
    [InlineData("double", "Scalar|Float|double||")]
    [InlineData("long double", "Unsupported|||long double has no Froglet type|")]
    [InlineData("_Atomic int", "Unsupported|||an atomic type|")]
    [InlineData("volatile", "Unsupported|||no type|")]
    [InlineData("frob", "Unsupported|||'frob' is not a type frog bind knows|")]
    [InlineData("int[4]", "Array|||an array|")]
    [InlineData("void (*)(int)", "Function||||")]
    [InlineData("va_list", "Unsupported|||a va_list|")]
    [InlineData("struct nope", "Unsupported|||a struct the headers never declare|")]
    [InlineData("struct point", "Record||| record point_t|")]
    [InlineData("point_t", "Record||| record point_t|")]
    [InlineData("enum mode", "Scalar|Int32|enum mode| enum|")]
    [InlineData("mode_t2", "Scalar|Int32|mode_t2| enum|")]
    [InlineData("my_int", "Scalar|Int32|my_int||")]
    [InlineData("const my_int", "Scalar|Int32|my_int|const|")]
    [InlineData("loop_a", "Unsupported|||typedefs nest too deeply|")]
    [InlineData("int8_t", "Scalar|Int8|int8_t||")]
    [InlineData("int16_t", "Scalar|Int16|int16_t||")]
    [InlineData("int32_t", "Scalar|Int32|int32_t||")]
    [InlineData("int64_t", "Scalar|Int64|int64_t||")]
    [InlineData("std::int64_t", "Scalar|Int64|int64_t||")]
    [InlineData("uint8_t", "Scalar|UInt8|uint8_t||")]
    [InlineData("uint16_t", "Scalar|UInt16|uint16_t||")]
    [InlineData("uint32_t", "Scalar|UInt32|uint32_t||")]
    [InlineData("uint64_t", "Scalar|UInt64|uint64_t||")]
    [InlineData("size_t", "Scalar|UInt64|size_t||")]
    [InlineData("ssize_t", "Scalar|Int64|ssize_t||")]
    [InlineData("ptrdiff_t", "Scalar|Int64|ptrdiff_t||")]
    [InlineData("intptr_t", "Scalar|Int64|intptr_t||")]
    [InlineData("uintptr_t", "Scalar|UInt64|uintptr_t||")]
    [InlineData("bool", "Scalar|Bool|bool||")]
    [InlineData("_Bool", "Scalar|Bool|_Bool||")]
    [InlineData("char *", "Pointer||||-> Scalar|Int8|char| char plain|")]
    [InlineData("const char *", "Pointer||||-> Scalar|Int8|char|const char plain|")]
    [InlineData("char *const", "Pointer|||const|-> Scalar|Int8|char| char plain|")]
    [InlineData("char *restrict", "Pointer||||-> Scalar|Int8|char| char plain|")]
    [InlineData("char *__restrict", "Pointer||||-> Scalar|Int8|char| char plain|")]
    [InlineData("char *__restrict__", "Pointer||||-> Scalar|Int8|char| char plain|")]
    [InlineData("char * _Nonnull", "Pointer||||-> Scalar|Int8|char| char plain|")]
    [InlineData("char * _Nullable", "Pointer||||-> Scalar|Int8|char| char plain|")]
    [InlineData("char * _Null_unspecified", "Pointer||||-> Scalar|Int8|char| char plain|")]
    [InlineData("char *volatile", "Pointer||||-> Scalar|Int8|char| char plain|")]
    [InlineData("char *__unaligned", "Pointer||||-> Scalar|Int8|char| char plain|")]
    [InlineData("int **", "Pointer||||-> Pointer||||-> Scalar|Int32|int||")]
    [InlineData("text_t", "Pointer||||-> Scalar|Int8|char|const char plain|")]
    [InlineData("const text_t", "Pointer|||const|-> Scalar|Int8|char|const char plain|")]
    public void ACSpellingResolvesToItsFrogletTypeOrItsReason(string spelling, string expected)
    {
        CRecord point = new() { Id = "1", Tag = "point", TypedefName = "point_t", IsComplete = true };
        CTypeResolver resolver = new(
            new Dictionary<string, string> { ["my_int"] = "int", ["loop_a"] = "loop_b", ["loop_b"] = "loop_a", ["text_t"] = "const char *" },
            new Dictionary<string, CRecord> { ["point_t"] = point },
            new Dictionary<string, CRecord> { ["point"] = point },
            ["mode"], ["mode_t2"]);
        Assert.Equal(expected, Describe(resolver.Resolve(spelling)));

        static string Describe(CType type) =>
            $"{type.Kind}|{type.Scalar}|{type.ScalarSpelling}|{(type.IsConst ? "const" : "")}{(type.IsCharacter ? " char" : "")}" +
            $"{(type.IsPlainChar ? " plain" : "")}{(type.IsEnum ? " enum" : "")}{(type.Record is { } record ? " record " + record.Name : "")}" +
            $"{type.Reason}|{(type.Pointee is { } pointee ? "-> " + Describe(pointee) : "")}";
    }

    [Theory]
    [InlineData("bool", "Scalar|Bool|bool||")]
    [InlineData("char", "Scalar|Int8|char||")]
    [InlineData("signed char", "Scalar|Int8|signed char||")]
    [InlineData("unsigned char", "Scalar|UInt8|unsigned char||")]
    [InlineData("short", "Scalar|Int16|short||")]
    [InlineData("unsigned short", "Scalar|UInt16|unsigned short||")]
    [InlineData("int", "Scalar|Int32|int||")]
    [InlineData("unsigned int", "Scalar|UInt32|unsigned int||")]
    [InlineData("unsigned", "Scalar|UInt32|unsigned||")]
    [InlineData("long", "Scalar|CLong|long||")]
    [InlineData("unsigned long", "Scalar|CULong|unsigned long||")]
    [InlineData("long long", "Scalar|Int64|long long||")]
    [InlineData("unsigned long long", "Scalar|UInt64|unsigned long long||")]
    [InlineData("float", "Scalar|Float32|float||")]
    [InlineData("double", "Scalar|Float|double||")]
    [InlineData("std::int8_t", "Scalar|Int8|std::int8_t||")]
    [InlineData("std::int16_t", "Scalar|Int16|std::int16_t||")]
    [InlineData("std::int32_t", "Scalar|Int32|std::int32_t||")]
    [InlineData("std::int64_t", "Scalar|Int64|std::int64_t||")]
    [InlineData("std::uint8_t", "Scalar|UInt8|std::uint8_t||")]
    [InlineData("std::uint16_t", "Scalar|UInt16|std::uint16_t||")]
    [InlineData("std::uint32_t", "Scalar|UInt32|std::uint32_t||")]
    [InlineData("std::uint64_t", "Scalar|UInt64|std::uint64_t||")]
    [InlineData("std::size_t", "Scalar|UInt64|std::size_t||")]
    [InlineData("std::ptrdiff_t", "Scalar|Int64|std::ptrdiff_t||")]
    [InlineData("std::intptr_t", "Scalar|Int64|std::intptr_t||")]
    [InlineData("std::uintptr_t", "Scalar|UInt64|std::uintptr_t||")]
    [InlineData("const int &", "Scalar|Int32|int|ref const|")]
    [InlineData("int &&", "Scalar|Int32|int||")]
    [InlineData("int const", "Scalar|Int32|int|const|")]
    [InlineData("void", "Void||||")]
    [InlineData("const char *", "CString||||")]
    [InlineData("char *", "Unsupported|||| a raw pointer")]
    [InlineData("ns::Widget *", "ClassPointer|||| class ns::Widget")]
    [InlineData("Widget *", "ClassPointer|||| class ns::Widget")]
    [InlineData("const ns::Widget &", "Class|||ref const| class ns::Widget")]
    [InlineData("ns::Widget &", "Class|||ref| class ns::Widget")]
    [InlineData("class ns::Widget", "Class|||| class ns::Widget")]
    [InlineData("std::string", "String||||")]
    [InlineData("const std::string &", "String|||ref const|")]
    [InlineData("std::string &", "Unsupported|||| a std::string the function may change")]
    [InlineData("std::__cxx11::basic_string<char>", "String||||")]
    [InlineData("std::basic_string<char, std::char_traits<char>, std::allocator<char>>", "String||||")]
    [InlineData("std::__1::string_view", "StringView||||")]
    [InlineData("std::basic_string_view<char, std::char_traits<char>>", "StringView||||")]
    [InlineData("std::vector<std::int64_t>", "Vector|Int64|std::int64_t||")]
    [InlineData("std::vector<double, std::allocator<double>>", "Vector|Float|double||")]
    [InlineData("const std::vector<int> &", "Vector|Int32|int||")]
    [InlineData("std::vector<int> &", "Unsupported|||| a std::vector the function may change")]
    [InlineData("std::vector<bool>", "Unsupported|||| a vector of something other than numbers")]
    [InlineData("std::span<const std::int64_t>", "Span|Int64|std::int64_t||")]
    [InlineData("std::span<const double, 18446744073709551615UL>", "Span|Float|double||")]
    [InlineData("std::span<std::int64_t>", "Unsupported|||| a span the function may write through, or of something other than numbers")]
    [InlineData("std::span<const bool>", "Unsupported|||| a span the function may write through, or of something other than numbers")]
    [InlineData("ns::Mode", "Enum|Int32|ns::Mode||")]
    [InlineData("enum ns::Mode", "Enum|Int32|ns::Mode||")]
    [InlineData("Mode", "Enum|Int32|ns::Mode||")]
    [InlineData("std::map<int, int>", "Unsupported|||| a type frog bind cannot pass to C")]
    public void ACppSpellingIsClassifiedAsTheShimPassesIt(string spelling, string expected)
    {
        CppModel model = new();
        model.Classes.Add(new CppClass { Name = "Widget", QualifiedName = "ns::Widget" });
        model.Enums.Add(("Mode", "ns::Mode", true, [("A", 0)]));
        CppType type = new CppBindPlanner(new FrogBindSettings(), FrogBindRules.Parse(""), model).Classify(spelling);
        Assert.Equal(expected, $"{type.Kind}|{type.Scalar}|{type.CppElement}|{(type.IsReference ? "ref" : "")}{(type.IsReference && type.IsConst ? " " : "")}" +
            $"{(type.IsConst ? "const" : "")}|{(type.Class is { } found ? " class " + found.QualifiedName : "")}{(type.Reason is { } reason ? " " + reason : "")}");
    }

    [Fact]
    public void ARecordIsSpelledAsCWritesItAndMatchesEveryNameOfIt()
    {
        CRecord union = new() { Id = "1", Tag = "number", IsUnion = true };
        CRecord tagged = new() { Id = "2", Tag = "point" };
        CRecord named = new() { Id = "3", Tag = "point_s", TypedefName = "point_t" };
        Assert.Equal("union number", union.CSpelling);
        Assert.Equal("struct point", tagged.CSpelling);
        Assert.Equal("point_t", named.CSpelling);
        Assert.True(tagged.Matches("point"));
        Assert.True(tagged.Matches("struct point"));
        Assert.True(named.Matches("point_t"));
        Assert.True(named.Matches("point_s"));
        Assert.False(named.Matches("point"));
        Assert.False(tagged.Matches("struct other"));
    }

    // ───────────────────────────── names ─────────────────────────────

    [Theory]
    [InlineData("sqlite3_close_v2", "sqlite3", "close")]
    [InlineData("sqlite3_db_release_memory", "sqlite3", null)]
    [InlineData("SDL_DestroyWindow", "SDL_Window", "destroy")]
    [InlineData("xmlFreeDoc", "xmlDoc", "free")]
    [InlineData("gzclose", "gzFile_s", "close")]
    [InlineData("close", "file", "close")]
    [InlineData("tally_close_now", "tally", null)]
    [InlineData("tally_sum", "tally", null)]
    public void AReleaseOfARecordEndsWithItsCloseWordAndOnlyItsOwnWordsOrAVersion(string function, string record, string? expected) =>
        Assert.Equal(expected, BindNames.ReleaseWord(function, record));

    [Theory]
    [InlineData("sqlite3_", new[] { "sqlite3_" }, "Sqlite3")]
    [InlineData("a_b_c", new[] { "a_", "b_" }, "BC")]
    [InlineData("__", new string[0], "C")]
    [InlineData("_9lives", new string[0], "C9lives")]
    [InlineData("error", new string[0], "ErrorHandle")]
    [InlineData("result", new string[0], "ResultHandle")]
    [InlineData("option", new string[0], "OptionHandle")]
    [InlineData("object", new string[0], "ObjectHandle")]
    [InlineData("any", new string[0], "AnyHandle")]
    [InlineData("disposable", new string[0], "DisposableHandle")]
    public void ATypeNameDropsOnlyTheFirstPrefixThatLeavesSomething(string cName, string[] prefixes, string expected) =>
        Assert.Equal(expected, BindNames.TypeName(cName, prefixes));

    [Theory]
    [InlineData("handle")] [InlineData("close")] [InlineData("free")] [InlineData("record")] [InlineData("match")]
    [InlineData("newtype")] [InlineData("extern")] [InlineData("async")] [InlineData("await")] [InlineData("yield")]
    [InlineData("type")] [InlineData("with")] [InlineData("when")] [InlineData("where")] [InlineData("spawn")]
    [InlineData("worker")] [InlineData("it")] [InlineData("self")] [InlineData("default")] [InlineData("new")]
    [InlineData("operator")] [InlineData("unit")] [InlineData("platform")]
    public void AContextualKeywordIsNeverAParameterName(string word) =>
        Assert.Equal(word + "_", BindNames.Parameter(word, 0, new HashSet<string>()));

    [Fact]
    public void ARepeatedParameterNameIsNumberedFromTwo()
    {
        HashSet<string> taken = [];
        Assert.Equal(["x", "x2", "x3"], new[] { BindNames.Parameter("x", 0, taken), BindNames.Parameter("x", 1, taken), BindNames.Parameter("x", 2, taken) });
        Assert.Equal(["tally", "open"], BindNames.Words("_tally__open"));
    }

    [Theory]
    [InlineData("gzclose", "close")]
    [InlineData("tally_initialize", null)]
    public void ACloseWordMayEndAWord(string function, string? expected) => Assert.Equal(expected, BindNames.CloseWord(function));

    [Theory]
    [InlineData("tally_initialize", "init")]
    [InlineData("gz_dopen", "open")]
    [InlineData("xmlNewDoc", "new")]
    public void AnOwnerWordMayStartOrEndAWord(string function, string expected) => Assert.Equal(expected, BindNames.OwnerWord(function));

    [Theory]
    [InlineData("Bool", "bool")] [InlineData("Int8", "int8_t")] [InlineData("Int16", "int16_t")] [InlineData("Int32", "int32_t")]
    [InlineData("Int64", "int64_t")] [InlineData("Int", "int64_t")] [InlineData("UInt8", "uint8_t")] [InlineData("Byte", "uint8_t")]
    [InlineData("UInt16", "uint16_t")] [InlineData("UInt32", "uint32_t")] [InlineData("UInt64", "uint64_t")] [InlineData("CLong", "long")]
    [InlineData("CULong", "unsigned long")] [InlineData("Float32", "float")] [InlineData("Float", "double")]
    public void AScalarHasTheCTypeFrogletsBackendsUse(string scalar, string expected) => Assert.Equal(expected, BindNames.CTypeOf(scalar));

    // ───────────────────────────── what frog bind writes and checks ─────────────────────────────

    [BindFact]
    public async Task EachFileSaysWhetherItWasWrittenUpdatedUnchangedKeptOrRemoved()
    {
        string package = Package("tally", "tally/tally.h");
        await File.WriteAllTextAsync(Path.Combine(package, FrogBindRules.FileName), TallyRules + "\n");
        FrogBind bind = new(package, ClangTool.Find(null));
        Dictionary<string, string> first = (await bind.WriteAsync(await bind.GenerateAsync(null, null, CancellationToken.None), CancellationToken.None)).ToDictionary();
        Assert.All(first.Where(entry => entry.Key != FrogBindRules.FileName), entry => Assert.Equal("written", entry.Value));
        Assert.Equal("updated", first[FrogBindRules.FileName]);
        Assert.Contains("shim/shim.c", first.Keys);

        Dictionary<string, string> second = (await bind.WriteAsync(await bind.GenerateAsync(null, null, CancellationToken.None), CancellationToken.None)).ToDictionary();
        Assert.Equal("unchanged", second["tally_raw.flet"]);
        Assert.Equal("unchanged", second["shim/shim.c"]);
        Assert.Equal("kept (yours)", second["tally.flet"]);

        // Without the macro rule and the static inline function, nothing needs a shim: frog bind's own shim goes.
        string header = Path.Combine(package, "vendor", "tally.h");
        File.WriteAllText(header, File.ReadAllText(header).Replace("static inline int64_t tally_twice(int64_t value) { return value * 2; }", ""));
        string rules = TallyRules.Replace("macro TALLY_SQUARE(x: int64_t): int64_t", "");
        Dictionary<string, string> third = (await bind.WriteAsync(await bind.GenerateAsync(rules, null, CancellationToken.None), CancellationToken.None)).ToDictionary();
        Assert.Equal("updated", third["tally_raw.flet"]);
        Assert.Equal("removed", third["shim/shim.c"]);
        Assert.False(File.Exists(Path.Combine(package, "shim", "shim.c")));

        // A shim/shim.c the author wrote is never removed.
        File.WriteAllText(Path.Combine(package, "shim", "shim.c"), "/* mine */\n");
        Dictionary<string, string> fourth = (await bind.WriteAsync(await bind.GenerateAsync(rules, null, CancellationToken.None), CancellationToken.None)).ToDictionary();
        Assert.DoesNotContain("shim/shim.c", fourth.Keys);
        Assert.Equal("/* mine */\n", Read(package, "shim/shim.c"));
    }

    [BindFact]
    public async Task AStaleFileIsReportedWithItsFirstDifferingLine()
    {
        string package = Package("tally", "tally/tally.h");
        await Bind(package, TallyRules);
        string raw = Path.Combine(package, "tally_raw.flet");
        string[] lines = File.ReadAllLines(raw);
        int changed = Array.FindIndex(lines, line => line.Contains("fun tally_sum(", StringComparison.Ordinal));
        string original = lines[changed];
        lines[changed] = original + " // " + new string('x', 120);
        File.WriteAllLines(raw, lines);
        File.WriteAllText(Path.Combine(package, "abi_check.c"), string.Join("\n", Read(package, "abi_check.c").Split('\n').Take(3)));
        File.Delete(Path.Combine(package, "shim", "shim.c"));

        BindCheckReport report = await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None);

        Assert.False(report.Passed);
        string committed = (original + " // " + new string('x', 120))[..107] + "...";
        Assert.Contains(($"tally_raw.flet", $"line {changed + 1}: committed '{committed}', the headers now give '{original}'"), report.Stale);
        // abi_check.c cut after its third line: the fourth is missing from what is committed.
        Assert.Contains(report.Stale, stale => stale.Path == "abi_check.c" && stale.Difference.StartsWith("line 4: committed '(end of file)', the headers now give '", StringComparison.Ordinal));
        Assert.Contains(("shim/shim.c", "missing"), report.Stale);
        Assert.Empty(report.ManifestProblems);
    }

    [BindFact]
    public async Task OnlyAStaleFileFailsTheCheck()
    {
        string package = Package("tally", "tally/tally.h");
        await Bind(package, TallyRules);
        int lines = Read(package, "tally_raw.flet").Split('\n').Length;
        File.AppendAllText(Path.Combine(package, "tally_raw.flet"), "// an edit\n");
        BindCheckReport report = await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None);
        Assert.Equal([("tally_raw.flet", $"line {lines}: committed '// an edit', the headers now give ''")], report.Stale);
        Assert.Empty(report.AbiFailures);
        Assert.Empty(report.ManifestProblems);
        Assert.False(report.Passed);
    }

    [BindFact]
    public async Task AManifestThatIsMissingOrDeclaresOtherCapabilitiesFailsTheCheck()
    {
        string package = Package("tally", "tally/tally.h");
        await Bind(package, TallyRules);
        string manifest = Path.Combine(package, "project.pad");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("capabilities ffi", "capabilities net"));
        FrogBind bind = new(package, ClangTool.Find(null));
        Assert.Equal(["project.pad does not declare 'capabilities ffi'"], (await bind.CheckAsync(CancellationToken.None)).ManifestProblems);
        File.Delete(manifest);
        Assert.Equal(["project.pad is missing"], (await bind.CheckAsync(CancellationToken.None)).ManifestProblems);

        // A manifest still in the line format, under its former name, is read as frog migrate would write it.
        string legacy = Path.Combine(package, "froglet.fletproj");
        File.WriteAllText(legacy, "name tally\nversion 0.1.0\ncapabilities ffi\ninclude std\nnative tally\nnative tally_shim source shim shim.c\n");
        Assert.Empty((await bind.CheckAsync(CancellationToken.None)).ManifestProblems);
        File.WriteAllText(legacy, "name tally\nversion 0.1.0\ncapabilities ffi\ninclude std\nnative tally\n");
        Assert.Equal(["froglet.fletproj lacks the library frog bind writes as: native tally_shim { source = \"shim\" files = [\"shim.c\"] }"],
            (await bind.CheckAsync(CancellationToken.None)).ManifestProblems);
        // A library its manifest declares as a block, with its files per platform, counts as declared.
        File.Delete(legacy);
        File.WriteAllText(manifest, "project tally {\n    capabilities ffi\n    native tally {\n        linux-x64 = \"native/libtally.so\"\n    }\n" +
            "    native tally_shim {\n        source = \"shim\"\n        files = [\"shim.c\"]\n    }\n}\n");
        Assert.Empty((await bind.CheckAsync(CancellationToken.None)).ManifestProblems);
        File.Delete(manifest);
        File.WriteAllText(legacy, "name tally\nversion 0.1.0\ncapabilities ffi\ninclude std\nnative tally\n");
        // CRLF, comments and a compact layout are the same manifest; a missing 'native tally' is missing even beside tally_shim.
        File.Delete(legacy);
        File.WriteAllText(manifest, "project tally {\r\n    capabilities ffi // the binding's\r\n    native tally // the library\r\n" +
            "    native tally_shim { // built from shim/\r\n        source = \"shim\"\r\n        files = [\"shim.c\"]\r\n    }\r\n}\r\n");
        Assert.Empty((await bind.CheckAsync(CancellationToken.None)).ManifestProblems);
        File.WriteAllText(manifest, "project tally {\n    capabilities ffi\n    native tally_shim {source=\"shim\" files=[\"shim.c\"]}\n}\n");
        Assert.Equal(["project.pad lacks the library frog bind writes as: native tally"], (await bind.CheckAsync(CancellationToken.None)).ManifestProblems);
        File.Delete(manifest);
        File.WriteAllText(legacy, "name tally\nversion 0.1.0\ninclude std\nnative tally\n");
        // frog bind keeps it, and says what it lacks.
        List<(string Path, string What)> written = await bind.WriteAsync(await bind.GenerateAsync(null, null, CancellationToken.None), CancellationToken.None);
        Assert.Contains(("froglet.fletproj", "kept (yours); it does not declare 'capabilities ffi'; " +
            "it lacks the library frog bind writes as: native tally_shim { source = \"shim\" files = [\"shim.c\"] }"), written);
        Assert.False(File.Exists(manifest));
    }

    [BindFact]
    public async Task AFolderWithoutRulesOrWithoutALibraryOrAHeaderIsRefused()
    {
        string package = Package("tally", "tally/tally.h");
        FrogBind bind = new(package, ClangTool.Find(null));
        FrogBindException noRules = await Assert.ThrowsAsync<FrogBindException>(() => bind.CheckAsync(CancellationToken.None));
        Assert.EndsWith("bind.rules does not exist: this folder was not made by frog bind.", noRules.Message);

        FrogBindException noLibrary = await Assert.ThrowsAsync<FrogBindException>(() => bind.GenerateAsync("lang c\nheader vendor/tally.h\n", null, CancellationToken.None));
        Assert.Equal("No library name: frog bind needs --lib <name> (or a 'lib' line in bind.rules).", noLibrary.Message);
        FrogBindException noHeader = await Assert.ThrowsAsync<FrogBindException>(() => bind.GenerateAsync("lang c\nlib tally\n", null, CancellationToken.None));
        Assert.StartsWith("No header to read", noHeader.Message);
        FrogBindSettings badName = new() { Library = "my-lib" };
        badName.Headers.Add("vendor/tally.h");
        FrogBindException badLibrary = await Assert.ThrowsAsync<FrogBindException>(() => bind.GenerateAsync(null, badName, CancellationToken.None));
        Assert.Equal("'my-lib' is not a library name: letters, digits and underscores.", badLibrary.Message);
    }

    [BindFact]
    public async Task TheCommandLineSettingsWriteTheDefaultRulesHeaderWhenThereAreNoRules()
    {
        string package = Package("tally", "tally/tally.h");
        FrogBindSettings given = new() { Library = "tally" };
        given.Headers.Add("vendor/tally.h");
        BindOutput output = await new FrogBind(package, ClangTool.Find(null)).GenerateAsync(null, given, CancellationToken.None);
        string rules = output.Files.Single(file => file.Path == FrogBindRules.FileName).Text;
        Assert.StartsWith("# bind.rules — what frog bind reads to write this package, and the author's overrides of its defaults.\n", rules);
        Assert.Contains("\nlib tally\n", rules);
        Assert.Contains("\nheader vendor/tally.h\n", rules);
    }

    [BindFact]
    public async Task ASystemHeaderIsFoundThroughTheIncludeFoldersOfTheRules()
    {
        string package = Package("tally", "tally/tally.h");
        await Bind(package, "lang c\nlib tally\nheader <tally.h>\nincludedir vendor\n");
        Assert.Contains("fun tally_sum(t: Tally): Int64", Read(package, "tally_raw.flet"));
        Assert.Contains("#include <tally.h>", Read(package, "abi_check.c"));
    }

    // ───────────────────────────── what a C header can hold that cannot cross ─────────────────────────────

    private const string ProbeHeader = """
        #include <stddef.h>
        #include <stdint.h>
        typedef struct probe probe;
        probe *probe_open(void);
        void probe_close(probe *p);
        const char *probe_name(probe *p);
        int *probe_counts(probe *p);
        void (*probe_handler(void))(int);
        long double probe_precise(void);
        typedef struct { union { int32_t a; float b; }; } probe_mixed;
        probe_mixed probe_mixed_get(void);
        short probe_short(unsigned short a, long long b, unsigned long long c, signed char d, unsigned char e, unsigned f);
        int probe_log(const char *format, ...);
        enum { PROBE_ANON = 2, PROBE_HUGE_ANON = 0xFFFFFFFFFFFFFFFFull };
        enum probe_big { PROBE_BIG = 0xFFFFFFFFFFFFFFFFull, PROBE_WIDE = 0x100000000ull };
        typedef enum { PROBE_NEG = -3000000000LL, PROBE_HUGE_T = 0xFFFFFFFFFFFFFFFFull } probe_neg;
        """;

    [BindFact]
    public async Task WhatCannotCrossIsSkippedWithAReasonThatHoldsNoPathOfThisMachine()
    {
        string package = Path.Combine(_root, "probe");
        Directory.CreateDirectory(Path.Combine(package, "vendor"));
        File.WriteAllText(Path.Combine(package, "vendor", "probe.h"), ProbeHeader + "\n");
        await Bind(package, "lang c\nlib probe\nheader vendor/probe.h\n");

        string raw = Read(package, "probe_raw.flet");
        Assert.DoesNotContain(_root, raw);
        Assert.Contains("    fun probe_short(a: UInt16, b: Int64, c: UInt64, d: Int8, e: UInt8, f: UInt32): Int16\n", raw);
        Assert.Contains("    const PROBE_NEG: Int64 = -3000000000\n", raw);
        Assert.Contains("    const PROBE_WIDE: Int64 = 4294967296\n", raw);
        Assert.Contains("    const PROBE_ANON: Int32 = 2\n", raw);
        Assert.Contains("    // skipped: void (*probe_handler(void))(int): returns a function pointer\n", raw);
        Assert.Contains("    // skipped: long double probe_precise(void): the result type 'long double': long double has no Froglet type\n", raw);
        Assert.Contains("    // skipped: probe_mixed: it has an anonymous member (a record holds scalars only)\n", raw);
        Assert.Contains("    // skipped: probe_mixed probe_mixed_get(void): returns probe_mixed by value: it has an anonymous member\n", raw);
        Assert.Contains("    // skipped: enum probe_big: PROBE_BIG: a value above Int64.MaxValue, which a Froglet literal cannot write\n", raw);
        Assert.Contains("    // skipped: probe_neg: PROBE_HUGE_T: a value above Int64.MaxValue, which a Froglet literal cannot write\n", raw);
        Assert.Contains("    // skipped: anonymous enum: PROBE_HUGE_ANON: a value above Int64.MaxValue, which a Froglet literal cannot write\n", raw);
        Assert.True((await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None)).Passed);
    }

    [BindFact]
    public async Task ARuleOnWhatTheHeadersDoNotHaveOrOnWhatIsSkippedIsAnError()
    {
        string package = Path.Combine(_root, "probe");
        Directory.CreateDirectory(Path.Combine(package, "vendor"));
        File.WriteAllText(Path.Combine(package, "vendor", "probe.h"), ProbeHeader + "\n");
        FrogBindRulesException error = await Assert.ThrowsAsync<FrogBindRulesException>(() => Bind(package, """
            lang c
            lib probe
            header vendor/probe.h
            handle prob P close probe_close
            free probe_name probe_release
            free probe_counts probe_close
            owned probe_counts
            param probe_log format String?
            skip probe_precise
            """));
        Assert.Equal([
            "bind.rules:4:8: 'prob' is not a struct of the headers; did you mean 'probe'?",
            "bind.rules:5:17: 'probe_release' is not a function of the headers; did you mean 'probe_close'?",
            "bind.rules:6:6: probe_counts does not return a string (int *): 'free' applies to char * results",
            "bind.rules:7:7: probe_counts does not return a handle (int *): 'owned' applies to results of a handle's type",
            "bind.rules:8:7: probe_log is skipped (variadic (Froglet cannot pass '...' yet)), so this rule changes nothing",
        ], error.Diagnostics.Select(diagnostic => diagnostic.ToString()));
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private static string Fixtures { get; } = FixturesFolder();

    private static string FixturesFolder([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "Fixtures", "FrogBind");

    /// <summary>A package folder holding a copy of the fixture's header under vendor/.</summary>
    private string Package(string name, string header)
    {
        string package = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(package, "vendor"));
        File.Copy(Path.Combine(Fixtures, header), Path.Combine(package, "vendor", Path.GetFileName(header)));
        return package;
    }

    /// <summary>A package folder holding every file of the fixture (but its rules and expected files) under vendor/.</summary>
    private string FixturePackage(string fixture, string name)
    {
        string source = Path.Combine(Fixtures, fixture);
        string package = Path.Combine(_root, name);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file).Replace('\\', '/');
            if (relative == FrogBindRules.FileName || relative.StartsWith("expected/", StringComparison.Ordinal))
                continue;
            string target = Path.Combine(package, "vendor", relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        return package;
    }

    private static async Task<BindOutput> Bind(string package, string rules)
    {
        await File.WriteAllTextAsync(Path.Combine(package, FrogBindRules.FileName), rules.Replace("\r\n", "\n") + "\n");
        FrogBind bind = new(package, ClangTool.Find(null));
        BindOutput output = await bind.GenerateAsync(null, null, CancellationToken.None);
        await bind.WriteAsync(output, CancellationToken.None);
        return output;
    }

    private static string Read(string package, string file) => File.ReadAllText(Path.Combine(package, file)).Replace("\r\n", "\n");

    /// <summary>The program with <paramref name="function"/> as its entry point, kernel.</summary>
    private static string Entry(string source, string function) =>
        source.Replace("fun kernel(", "fun formerKernel(").Replace($"fun {function}(", "fun kernel(");

    private static string BuildC(string package, string name, IReadOnlyList<string> inputs)
    {
        string output = Path.Combine(package, "build", name + LibraryExtension);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        Compile(ForeignToolchains.CCompiler!, ["-std=c11", "-O1", "-Wall", "-Wextra", "-Werror", "-fPIC", "-shared", .. inputs, "-o", output], package);
        return output;
    }

    private static string BuildCpp(string package, string name)
    {
        string include = Path.Combine(package, "build", "include");
        Directory.CreateDirectory(include);
        File.WriteAllText(Path.Combine(include, Froglet.Packages.Native.FrogNativeBuilder.BoundaryHeaderName),
            Froglet.Packages.Native.FrogNativeBuilder.BoundaryHeader);
        string output = Path.Combine(package, "build", name + LibraryExtension);
        Compile(ForeignToolchains.CppCompiler!, ["-std=c++20", "-O1", "-Wall", "-Wextra", "-Werror", "-fPIC", "-shared", "-I", include,
            Path.Combine(package, "shim", "shim.cpp"), "-o", output], package);
        return output;
    }

    private static void Compile(string compiler, IReadOnlyList<string> arguments, string directory)
    {
        (int exitCode, string _, string error) = BoundedProcess.Run(compiler, arguments, directory);
        Assert.True(exitCode == 0, $"{compiler} {string.Join(' ', arguments)} failed:{Environment.NewLine}{error}");
    }

    private static string LibraryExtension => OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsMacOS() ? ".dylib" : ".so";

    /// <summary>A <paramref name="width"/> × <paramref name="height"/> 8-bit RGB PNG.</summary>
    private static byte[] Png(int width, int height)
    {
        using MemoryStream png = new();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        byte[] header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 2;
        Chunk(png, "IHDR", header);
        using MemoryStream rows = new();
        for (int y = 0; y < height; y++)
        {
            rows.WriteByte(0);
            for (int x = 0; x < width * 3; x++)
                rows.WriteByte((byte)(x * 40 + y));
        }
        using MemoryStream compressed = new();
        using (ZLibStream zlib = new(compressed, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(rows.ToArray());
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        byte[] length = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        png.Write(length);
        byte[] typed = [.. Encoding.ASCII.GetBytes(type), .. data];
        png.Write(typed);
        byte[] crc = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typed));
        png.Write(crc);
    }

    private static uint Crc32(byte[] bytes)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }
}

/// <summary>A fact skipped, with the reason, where clang (which frog bind reads headers with) or a compiler is missing.</summary>
internal sealed class BindFactAttribute : FactAttribute
{
    public BindFactAttribute(bool cpp = false) => Skip = SkipReason(cpp);

    /// <summary>Why a frog bind test cannot run here: no clang to read headers, or no compiler to build the library.</summary>
    public static string? SkipReason(bool cpp)
    {
        string? clang = Environment.GetEnvironmentVariable(ClangTool.Variable) is { Length: > 0 } named ? named : "clang";
        if (ForeignToolchains.FindTool([clang]) is null)
            return "Needs clang, which frog bind reads headers with; not found on this machine.";
        return ForeignToolchains.MissingReason(cpp ? ForeignRequirement.CppCompiler : ForeignRequirement.CCompiler);
    }
}

/// <summary>
/// A theory comparing frog bind's files over C and C++ fixtures with the committed ones: it needs clang and a C++
/// compiler, and Linux on x86-64, where the expected files were written (other targets spell some system types
/// differently: va_list, long, size_t).
/// </summary>
internal sealed class BindTheoryAttribute : TheoryAttribute
{
    public BindTheoryAttribute() => Skip = !OperatingSystem.IsLinux() || System.Runtime.InteropServices.RuntimeInformation.OSArchitecture !=
        System.Runtime.InteropServices.Architecture.X64
        ? "The expected files are written on Linux x86-64; other targets spell some system types differently."
        : BindFactAttribute.SkipReason(cpp: true);
}
