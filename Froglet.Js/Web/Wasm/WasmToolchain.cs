using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Froglet.Js.Web.Wasm;

/// <summary>
/// clang for wasm32 with no C library: <c>--target=wasm32 -O3 -nostdlib -ffreestanding -fno-builtin</c>, linked by
/// LLVM's wasm-ld with no entry point (the exports are the <c>export_name</c> functions). LLVM's own clang has the
/// target; no wasi-sdk nor emscripten is needed, since the code calls nothing but its imports. Each C text is
/// compiled once: the result is kept under the temporary folder (or FROG_WASM_CACHE) by its hash.
/// </summary>
internal static class WasmToolchain
{
    public sealed record Result(byte[]? Wasm, bool Missing, string? Error);

    public static Result Compile(string c)
    {
        string? clang = FindClang();
        if (clang is null)
            return new Result(null, true, null);
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clang + "\n" + c)))[..32];
        string cache = Environment.GetEnvironmentVariable("FROG_WASM_CACHE") is { Length: > 0 } configured
            ? configured
            : Path.Combine(Path.GetTempPath(), "frog-wasm");
        string wasm = Path.Combine(cache, hash + ".wasm");
        if (File.Exists(wasm))
            return new Result(File.ReadAllBytes(wasm), false, null);
        Directory.CreateDirectory(cache);
        string source = Path.Combine(cache, hash + ".c");
        File.WriteAllText(source, c);
        string partial = wasm + "." + Environment.ProcessId + ".tmp";
        ProcessStartInfo start = new(clang)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string argument in new[]
                 {
                     "--target=wasm32", "-O3", "-nostdlib", "-ffreestanding", "-fno-builtin", "-w",
                     "-Wl,--no-entry", "-Wl,--export=__heap_base", "-Wl,--strip-all", "-Wl,--gc-sections", "-o", partial, source
                 })
        {
            start.ArgumentList.Add(argument);
        }
        try
        {
            using Process process = Process.Start(start)!;
            Task<string> error = process.StandardError.ReadToEndAsync();
            process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(120_000))
            {
                process.Kill(entireProcessTree: true);
                return new Result(null, false, "clang did not finish within two minutes");
            }
            if (process.ExitCode != 0)
            {
                string message = error.Result.Trim();
                // A clang without the wasm32 target or without wasm-ld is a missing toolchain, not a bad program.
                bool missing = message.Contains("unable to create target", StringComparison.OrdinalIgnoreCase) ||
                    message.Contains("wasm-ld", StringComparison.OrdinalIgnoreCase) &&
                    message.Contains("not", StringComparison.OrdinalIgnoreCase) &&
                    !message.Contains("undefined symbol", StringComparison.OrdinalIgnoreCase);
                return new Result(null, missing, $"clang failed ({source}): {message}");
            }
            File.Move(partial, wasm, overwrite: true);
            return new Result(File.ReadAllBytes(wasm), false, null);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
        {
            return new Result(null, true, exception.Message);
        }
    }

    private static string? FindClang()
    {
        if (Environment.GetEnvironmentVariable("FROG_CLANG") is { Length: > 0 } configured)
            return File.Exists(configured) ? configured : null;
        string executable = OperatingSystem.IsWindows() ? "clang.exe" : "clang";
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (directory.Length == 0)
                continue;
            string candidate = Path.Combine(directory.Trim('"'), executable);
            if (File.Exists(candidate))
                return candidate;
        }
        string[] known = OperatingSystem.IsWindows()
            ? [@"C:\Program Files\LLVM\bin\clang.exe"]
            : ["/usr/bin/clang", "/usr/local/bin/clang", "/opt/homebrew/opt/llvm/bin/clang"];
        return known.FirstOrDefault(File.Exists);
    }
}
