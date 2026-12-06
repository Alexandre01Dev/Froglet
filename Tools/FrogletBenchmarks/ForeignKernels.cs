namespace FrogletBenchmarks;

/// <summary>The languages the suite compares Froglet with beyond C# and hand-written C.</summary>
internal enum ForeignLanguage
{
    /// <summary>Rust: checked arithmetic as an option of the compiler, ownership and <c>Rc</c> for sharing.</summary>
    Rust,

    /// <summary>C++ and its standard library, for the collection kernels.</summary>
    Cpp
}

/// <summary>
/// A compiler for one of the <see cref="ForeignLanguage"/>s, found and proved to build and run a program on this
/// machine — or the reason it cannot, which the report prints in the column's place.
/// </summary>
/// <remarks>
/// <para>
/// Finding the command is not enough: rustc on Windows needs a linker it does not ship, and a C++ compiler
/// needs its standard library at link time and at run time. So the probe builds and runs a small program with the
/// same flags the kernels use, once, and a toolchain that fails it is reported as unavailable rather than as a
/// failed kernel.
/// </para>
/// </remarks>
internal sealed class ForeignToolchain
{
    /// <summary>The Rust flags every Rust kernel is built with, before its overflow-checks flag.</summary>
    internal static readonly string[] RustFlags = ["--edition", "2021", "-C", "opt-level=3", "-C", "codegen-units=1"];

    /// <summary>The C++ flags every C++ kernel is built with.</summary>
    internal static readonly string[] CppFlags = ["-std=c++20", "-O2"];

    private ForeignToolchain(ForeignLanguage language, string? command, string? version, string? unavailable)
    {
        Language = language;
        Command = command;
        Version = version;
        Unavailable = unavailable;
    }

    public ForeignLanguage Language { get; }

    /// <summary>The compiler to run, or null when <see cref="Unavailable"/> says why there is none.</summary>
    public string? Command { get; }

    /// <summary>The first line of the compiler's version, for the report's header.</summary>
    public string? Version { get; }

    /// <summary>Why the language's columns cannot run here, or null when they can.</summary>
    public string? Unavailable { get; }

    /// <summary>How the report names the compiler and its flags.</summary>
    public string Describe() => Unavailable is not null
        ? $"not available: {Unavailable}"
        : Language == ForeignLanguage.Rust
            ? $"{Version}, `{string.Join(' ', RustFlags)}`, `-C overflow-checks=on` and `=off`"
            : $"{Version}, `{string.Join(' ', CppFlags)}`";

    /// <summary>
    /// rustc from <paramref name="preferred"/>, then <c>rustc</c> on the path, then Cargo's own directory, which a
    /// non-interactive shell often leaves off the path.
    /// </summary>
    internal static ForeignToolchain FindRust(string? preferred)
    {
        string executable = OperatingSystem.IsWindows() ? "rustc.exe" : "rustc";
        string? home = Environment.GetEnvironmentVariable("CARGO_HOME")
            ?? (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } profile
                ? Path.Combine(profile, ".cargo")
                : null);
        string[] candidates = preferred is not null
            ? [preferred]
            : home is null ? ["rustc"] : ["rustc", Path.Combine(home, "bin", executable)];
        return Find(
            ForeignLanguage.Rust, candidates,
            "rustc was not found (looked on the PATH and in Cargo's bin directory); install Rust, or use --rustc PATH " +
            "or FROGLET_RUSTC");
    }

    /// <summary>A C++ compiler from <paramref name="preferred"/>, else clang++, g++ or c++ on the path.</summary>
    internal static ForeignToolchain FindCpp(string? preferred) => Find(
        ForeignLanguage.Cpp, preferred is null ? ["clang++", "g++", "c++"] : [preferred],
        "no C++ compiler was found (looked for clang++, g++ and c++); use --cxx PATH or FROGLET_CXX");

    private static ForeignToolchain Find(ForeignLanguage language, string[] candidates, string notFound)
    {
        string? lastFailure = null;
        foreach (string candidate in candidates)
        {
            string? version = QueryVersion(candidate);
            if (version is null)
                continue;

            // The probe uses the same harness and flags as the kernels, so a toolchain that passes it builds them.
            string? failure = Probe(language, candidate);
            if (failure is null)
                return new ForeignToolchain(language, candidate, version, null);
            lastFailure = $"{candidate} ({version}) is installed but cannot build and run a program here: {failure}";
        }

        return new ForeignToolchain(language, null, null, lastFailure ?? notFound);
    }

    private static string? QueryVersion(string command)
    {
        try
        {
            (int exitCode, string output, _) = NativeCRunner.Execute(command, ["--version"], Path.GetTempPath());
            return exitCode == 0 ? Suite.SuiteRunner.FirstLine(output) : null;
        }
        catch (Exception exception) when (
            exception is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return null;
        }
    }

    private static string? Probe(ForeignLanguage language, string command)
    {
        string probe = language == ForeignLanguage.Rust
            ? "pub fn kernel(iterations: i64) -> i64 { let mut seen = std::collections::HashSet::new(); " +
              "seen.insert(iterations); iterations + seen.len() as i64 }\n"
            : "#include \"froglet-bench.hpp\"\n#include <unordered_set>\n" +
              "int64_t bench_kernel(int64_t iterations) { std::unordered_set<int64_t> seen{iterations}; " +
              "return checked::add(iterations, seen.contains(iterations) ? 1 : 0); }\n";
        using NativeBinary? binary = TryBuildIn(language, command, probe, overflowChecks: true, out string? failure);
        if (binary is null)
            return Suite.SuiteRunner.FirstLine(failure!);
        try
        {
            NativeBinary.Timings timings = binary.RunTimed(iterations: 1, warmups: 0, repeats: 1);
            return timings.Checksum == 2 ? null : $"the probe returned {timings.Checksum} instead of 2";
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return Suite.SuiteRunner.FirstLine(exception.Message);
        }
    }

    /// <summary>Builds one kernel, or says why its source did not compile.</summary>
    /// <param name="source">
    /// The kernel: a Rust module defining <c>pub fn kernel(iterations: i64) -&gt; i64</c>, or a C++ translation
    /// unit defining <c>int64_t bench_kernel(int64_t)</c>.
    /// </param>
    /// <param name="overflowChecks">For Rust, <c>-C overflow-checks=on</c> or <c>=off</c>; ignored for C++.</param>
    internal NativeBinary? TryBuild(string source, bool overflowChecks, out string? failure)
    {
        if (Command is null)
        {
            failure = Unavailable;
            return null;
        }

        return TryBuildIn(Language, Command, source, overflowChecks, out failure);
    }

    private static NativeBinary? TryBuildIn(
        ForeignLanguage language, string command, string source, bool overflowChecks, out string? failure)
    {
        string work = Directory.CreateTempSubdirectory(
            language == ForeignLanguage.Rust ? "froglet-rust-benchmark" : "froglet-cpp-benchmark").FullName;
        string timed = Path.Combine(work, OperatingSystem.IsWindows() ? "timed.exe" : "timed");
        string[] arguments;
        if (language == ForeignLanguage.Rust)
        {
            File.WriteAllText(Path.Combine(work, "kernel.rs"), source);
            File.WriteAllText(Path.Combine(work, "main.rs"), RustHarness);
            arguments =
            [
                .. RustFlags, "-C", overflowChecks ? "overflow-checks=on" : "overflow-checks=off",
                Path.Combine(work, "main.rs"), "-o", timed
            ];
        }
        else
        {
            File.WriteAllText(Path.Combine(work, "froglet-bench.hpp"), CppHeader);
            File.WriteAllText(Path.Combine(work, "kernel.cpp"), source);
            File.WriteAllText(Path.Combine(work, "main.cpp"), CppHarness);
            arguments =
            [
                .. CppFlags, "-I", work, Path.Combine(work, "kernel.cpp"), Path.Combine(work, "main.cpp"), "-o", timed
            ];
        }

        try
        {
            (int exitCode, _, string error) = NativeCRunner.Execute(command, arguments, work);
            if (exitCode == 0)
            {
                failure = null;
                return NativeBinary.TimedOnly(work, timed);
            }

            failure = $"the {(language == ForeignLanguage.Rust ? "Rust" : "C++")} did not build: {FirstError(error)}";
        }
        catch (Exception exception) when (
            exception is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            failure = $"{command} could not be started: {exception.Message}";
        }

        try
        {
            Directory.Delete(work, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temporary directory is not a benchmark failure.
        }

        return null;
    }

    /// <summary>The first line that names an error, which is the one worth a report's cell.</summary>
    private static string FirstError(string output)
    {
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.FirstOrDefault(line => line.Contains("error", StringComparison.OrdinalIgnoreCase))
            ?? lines.FirstOrDefault()
            ?? "no output";
    }

    /// <summary>
    /// The Rust harness: the same protocol as the C one (warm-ups plus one, then one timed pass per repeat, the
    /// checksum, the peak resident set on Linux), timed with <c>Instant</c>, the monotonic clock.
    /// </summary>
    /// <remarks>
    /// <c>black_box</c> on the argument and the result does what the C harness's <c>volatile</c> sink and its
    /// <c>atoll</c> do: the iteration count is not a constant and the result is used, so no pass is folded away.
    /// An overflow with the checks on panics, exits with code 101 and is reported as a failed column.
    /// </remarks>
    private const string RustHarness = """
        mod kernel;

        use std::hint::black_box;
        use std::time::Instant;

        fn main() {
            let arguments: Vec<String> = std::env::args().collect();
            let iterations: i64 = arguments[1].parse().expect("an iteration count");
            let warmups: i64 = arguments[2].parse().expect("a warm-up count");
            let repeats: i64 = arguments[3].parse().expect("a repeat count");
            let mut sink: i64 = 0;
            for _ in 0..=warmups {
                sink = black_box(kernel::kernel(black_box(iterations)));
            }
            for _ in 0..repeats {
                let before = Instant::now();
                sink = black_box(kernel::kernel(black_box(iterations)));
                let elapsed = before.elapsed();
                println!("elapsed {:.6}", elapsed.as_secs_f64() * 1000.0);
            }
            println!("checksum {}", sink);
            // VmHWM, as the C harness reads it: the peak resident set of this process since exec.
            if cfg!(target_os = "linux") {
                if let Ok(status) = std::fs::read_to_string("/proc/self/status") {
                    for line in status.lines() {
                        if let Some(rest) = line.strip_prefix("VmHWM:") {
                            println!("maxrss_kb {}", rest.trim().trim_end_matches("kB").trim());
                        }
                    }
                }
            }
        }
        """;

    /// <summary>
    /// Checked 64-bit arithmetic for the C++ kernels: the same operations Froglet checks, through the compiler's
    /// overflow builtins (GCC and Clang, MinGW included), an overflow thrown as <c>std::overflow_error</c>.
    /// </summary>
    private const string CppHeader = """
        #pragma once
        #include <cstdint>
        #include <stdexcept>
        #include <string>

        namespace checked {
        [[noreturn]] inline void overflow(const char *operation) {
            throw std::overflow_error(std::string("integer overflow in ") + operation);
        }

        inline int64_t add(int64_t left, int64_t right) {
            int64_t result;
            if (__builtin_add_overflow(left, right, &result))
                overflow("+");
            return result;
        }

        inline int64_t sub(int64_t left, int64_t right) {
            int64_t result;
            if (__builtin_sub_overflow(left, right, &result))
                overflow("-");
            return result;
        }

        inline int64_t mul(int64_t left, int64_t right) {
            int64_t result;
            if (__builtin_mul_overflow(left, right, &result))
                overflow("*");
            return result;
        }
        }

        int64_t bench_kernel(int64_t iterations);
        """;

    /// <summary>The C++ harness: the C harness's protocol, timed with <c>std::chrono::steady_clock</c>.</summary>
    private const string CppHarness = """
        #include "froglet-bench.hpp"
        #include <chrono>
        #include <cstdio>
        #include <cstdlib>
        #include <cstring>
        #include <exception>

        int main(int argc, char **argv) {
            (void)argc;
            long long iterations = std::atoll(argv[1]);
            int warmups = std::atoi(argv[2]);
            int repeats = std::atoi(argv[3]);
            volatile int64_t sink = 0;
            try {
                for (int warm = 0; warm <= warmups; warm++)
                    sink = bench_kernel(iterations);
                for (int repeat = 0; repeat < repeats; repeat++) {
                    auto before = std::chrono::steady_clock::now();
                    sink = bench_kernel(iterations);
                    auto after = std::chrono::steady_clock::now();
                    std::printf("elapsed %.6f\n", std::chrono::duration<double, std::milli>(after - before).count());
                }
            } catch (const std::exception &exception) {
                std::fprintf(stderr, "%s\n", exception.what());
                return 1;
            }
            std::printf("checksum %lld\n", static_cast<long long>(sink));
        #if defined(__linux__)
            if (std::FILE *status = std::fopen("/proc/self/status", "r")) {
                char line[256];
                while (std::fgets(line, sizeof line, status) != nullptr)
                    if (std::strncmp(line, "VmHWM:", 6) == 0)
                        std::printf("maxrss_kb %ld\n", std::atol(line + 6));
                std::fclose(status);
            }
        #endif
            return 0;
        }
        """;

    /// <summary>A kernel source's leading comment without its "name, language:" prefix: the report's description.</summary>
    internal static string SourceDescription(string source)
    {
        List<string> lines = [];
        foreach (string raw in source.Split('\n'))
        {
            string line = raw.Trim();
            if (!line.StartsWith("//", StringComparison.Ordinal))
                break;
            lines.Add(line.TrimStart('/').Trim());
        }

        string text = string.Join(' ', lines);
        int colon = text.IndexOf(": ", StringComparison.Ordinal);
        return colon >= 0 && colon < 40 ? text[(colon + 2)..] : text;
    }
}
