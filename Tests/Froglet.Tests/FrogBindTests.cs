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

        string manifest = Read(package, "froglet.fletproj");
        Assert.Contains("capabilities ffi\n", manifest);
        Assert.Contains("native tally\n", manifest);
        Assert.Contains("native tally_shim source shim shim.c\n", manifest);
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
        string manifest = Path.Combine(package, "froglet.fletproj");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("capabilities ffi\n", "").Replace("native tally_shim source shim shim.c\n", ""));

        BindCheckReport report = await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None);

        Assert.Equal(["froglet.fletproj does not declare 'capabilities ffi'", "froglet.fletproj lacks the line 'native tally_shim source shim shim.c'"],
            report.ManifestProblems);
        Assert.Empty(report.Stale);
    }

    [BindFact]
    public async Task TheAuthorsManifestAndFacadeAreNeverOverwritten()
    {
        string package = Package("tally", "tally/tally.h");
        await Bind(package, TallyRules);
        File.WriteAllText(Path.Combine(package, "tally.flet"), "// mine\n");
        File.AppendAllText(Path.Combine(package, "froglet.fletproj"), "license MIT\n");

        FrogBind bind = new(package, ClangTool.Find(null));
        List<(string Path, string What)> written = await bind.WriteAsync(await bind.GenerateAsync(null, null, CancellationToken.None), CancellationToken.None);

        Assert.Contains(("tally.flet", "kept (yours)"), written);
        Assert.Contains(("froglet.fletproj", "kept (yours)"), written);
        Assert.Equal("// mine\n", Read(package, "tally.flet"));
        Assert.EndsWith("license MIT\n", Read(package, "froglet.fletproj"));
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
        Assert.Contains("fun stbi_load_from_memory(ref buffer: List<UInt8>, len: Int32, ref x: Int32, ref y: Int32, " +
            "ref channels_in_file: Int32, desired_channels: Int32): Pointer? as \"stb_image_shim_stbi_load_from_memory\"", raw);
        Assert.Contains("fun stbi_image_free(retval_from_stbi_load: Pointer?) as \"stb_image_shim_stbi_image_free\"", raw);
        Assert.Contains("// skipped: stbi_uc * stbi_load_from_file(FILE *, int *, int *, int *, int)", raw);
        Assert.Contains("native stb_image source shim shim.c\n", Read(package, "froglet.fletproj"));
        Assert.DoesNotContain("native stb_image\n", Read(package, "froglet.fletproj"));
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
                Pointer? pixels = stbi_load_from_memory(ref png, {{png.Length}}, ref width, ref height, ref channels, 0);
                if (pixels == null) { print(stbi_failure_reason() ?? "?"); return -1; }
                stbi_image_free(pixels);
                print(width, height, channels);
                List<UInt8> junk = [1, 2, 3, 4];
                Pointer? none = stbi_load_from_memory(ref junk, 4, ref width, ref height, ref channels, 0);
                print(none == null, stbi_failure_reason() ?? "?");
                return count;
            }
            """;
        Assert.Equal("3 2 3\ntrue unknown image type\nok 7", harness.RunEverywhereIn(source, Path.Combine(package, "main.flet"), 7));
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
        Assert.Contains("native stats source shim shim.cpp\n", Read(package, "froglet.fletproj"));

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
        Assert.True(output.Plan.Functions.Count > 15);
        Assert.True((await new FrogBind(package, ClangTool.Find(null)).CheckAsync(CancellationToken.None)).Passed);

        string raw = Read(package, "z_raw.flet");
        Assert.Contains("generated by frog bind from zlib.h.", raw);
        Assert.Contains("#include <zlib.h>\n", Read(package, "abi_check.c"));
        Assert.All(output.Files, file => Assert.DoesNotContain("/usr/include", file.Text));
        Assert.Contains("    const Z_OK: Int32 = 0", raw);
        Assert.Contains("    fun zlibVersion(): String?", raw);
        ForeignLibraryHarness harness = new();
        string source = """
            import z_raw.*;

            fun kernel(count: Int): Int {
                String version = zlibVersion() ?? "";
                print(version.length > 0, Z_OK, Z_STREAM_END);
                return count;
            }
            """;
        Assert.Equal("true 0 1\nok 3", harness.RunEverywhereIn(source, Path.Combine(package, "main.flet"), 3));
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
    [InlineData("lang c\ncrate foo path ../foo\n", "bind.rules:2:1: unknown rule 'crate'; the rules are lang, lib, header, prefix, includedir, define, handle, free, " +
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

        FrogBindSettings given = new() { Language = FrogBindLanguage.C, Library = "other" };
        given.Headers.Add("b.h");
        List<string> lines = FrogBindRules.WithSettings(rules.AuthorLines, given);
        Assert.Contains("# my notes", lines);
        Assert.Contains("skip ms_debug", lines);
        Assert.Contains("lang c", lines);
        Assert.Contains("lib other", lines);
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
