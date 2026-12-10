using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Js.Web;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Js.Tests;

/// <summary>
/// <c>@compute</c> (Docs/froglet/compute.md): the web build compiles the marked functions to WebAssembly and the
/// module calls them there, with the same results and the same failures as the virtual machine and as the
/// JavaScript functions it keeps as the fallback. The WebAssembly part needs LLVM's clang (wasm32) on the machine:
/// without it the build warns (FLETJS022) and the tests that look for the instance check the fallback only.
/// </summary>
public sealed class WebComputeTests
{
    private const string Kernels = """
        include std.math as math;

        @compute
        fun dist(ax: Float, ay: Float, bx: Float, by: Float): Float {
            return math.sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
        }

        @compute
        fun mix(n: Int): Int {
            var h = 17;
            for (i in 0..n) { h = (h * 31 + i) % 1000003; }
            return h;
        }

        @compute
        fun positive(x: Float): Bool { return x > 0.0 && !math.isNaN(x); }

        fun helper(x: Float): Float { return math.floor(x * 2.5) + math.round(-2.5) + math.pow(1.0, 0.0 / 1.0); }

        @compute
        fun usesHelper(x: Float): Float { return helper(x) + Float(Int(x)) + min(x, 2.0) + clamp(x, -1.0, 1.0); }

        @compute
        fun total(xs: List<Float>): Float {
            var s = 0.0;
            for (i in 0..len(xs)) { s = s + xs[i]; }
            return s;
        }

        @compute
        fun scale(xs: List<Float>, k: Float) {
            for (i in 0..len(xs)) { xs[i] *= k; }
        }

        @compute
        fun bump(xs: List<Int>, at: Int): Int {
            xs[at] = xs[at] + 1;
            return xs[-1];
        }

        @compute
        fun swapInto(a: List<Float>, b: List<Float>): Float {
            b[0] = a[0] + 1.0;
            return a[0];
        }

        export fun main() {
            print(dist(0.0, 0.0, 3.0, 4.0));
            print(mix(1000));
            print(positive(-1.0));
            print(positive(2.0));
            print(usesHelper(3.7));
            print(usesHelper(-0.2));
            var a = [1.0, 2.5, -3.0];
            print(total(a));
            scale(a, 2.0);
            print(a);
            var b = [1, 2, 3];
            print(bump(b, 0));
            print(b);
            var c = [5.0];
            print(swapInto(c, c));
            print(c);
            for (x in a) { print(x); }
        }
        """;

    [Fact]
    public async Task ComputeFunctions_PrintWhatTheVirtualMachinePrints()
    {
        string vm = RunVmPrints(Kernels);
        (string js, bool wasm) = Compile(Kernels);
        if (wasm)
            Assert.Contains("new WebAssembly.Module", js);
        Run run = await RunMain(js);
        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal(vm, run.Output);
        // The run went through the instance: its exports were called.
        if (wasm)
            Assert.True(run.WasmCalls > 0, "no call reached the WebAssembly instance");
    }

    [Fact]
    public async Task WithoutWebAssembly_TheJavaScriptFunctionsServe()
    {
        string vm = RunVmPrints(Kernels);
        (string js, _) = Compile(Kernels);
        Run run = await RunMain(js, withoutWebAssembly: true);
        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal(vm, run.Output);
        Assert.Equal(0, run.WasmCalls);
    }

    [Fact]
    public async Task ThePageSwitch_SendsComputeFunctionsToTheirJavaScriptVersion()
    {
        // globalThis.frogletCompute.wasm = false: the instance is there, but no call reaches it, and the results are
        // the same: one compute function compared with itself, without a second copy in the source.
        string vm = RunVmPrints(Kernels);
        (string js, bool wasm) = Compile(Kernels);
        if (wasm)
            Assert.Contains("globalThis.frogletCompute", js);
        Run run = await RunMain(js, wasmSwitchedOff: true);
        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal(vm, run.Output);
        Assert.Equal(0, run.WasmCalls);
    }

    [Theory]
    [InlineData("print(times(4611686018427387904, 2));", "FLET2003")]
    [InlineData("print(divide(1, 0));", "FLET2002")]
    [InlineData("print(fdivide(1.0, 0.0));", "FLET2002")]
    [InlineData("print(at([1.0, 2.0], 5));", "FLET2501")]
    [InlineData("print(toInt(99999999999999999999999.0));", "FLET2009")]
    [InlineData("print(steps(0));", "FLET2505")]
    public async Task ATrap_FailsAsTheVirtualMachineFails(string call, string code)
    {
        string source = """
            @compute
            fun times(a: Int, b: Int): Int { return a * b; }
            @compute
            fun divide(a: Int, b: Int): Int { return a / b; }
            @compute
            fun fdivide(a: Float, b: Float): Float { return a / b; }
            @compute
            fun at(xs: List<Float>, i: Int): Float { return xs[i]; }
            @compute
            fun toInt(x: Float): Int { return Int(x); }
            @compute
            fun steps(s: Int): Int {
                var n = 0;
                for (i in 0..10 step s) { n = n + 1; }
                return n;
            }
            export fun main() {
                print(times(3, 4));
            """ + "\n    " + call + "\n}\n";
        string vm = RunVmPrints(source, out string? vmError);
        Assert.Equal(code, vmError);
        (string js, _) = Compile(source);
        Run run = await RunMain(js);
        Assert.Equal(vm, run.Output);
        Assert.StartsWith(code + ":", run.Error);
    }

    [Fact]
    public async Task AnIntBeyondTwoToThe53_IsExact()
    {
        string source = """
            @compute
            fun twice(a: Int): Int { return a + a; }
            export fun main() {
                print(twice(4503599627370496));
                print(twice(9007199254740993));
                print(twice(-3));
            }
            """;
        string vm = RunVmPrints(source);
        (string js, _) = Compile(source);
        Run run = await RunMain(js);
        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal(vm, run.Output);
    }

    [Theory]
    [InlineData("@compute\nfun f(s: String): Int { return len(s); }", "FLETJS020", "parameter 's' is a String")]
    [InlineData("@compute\nfun f(x: Int): Int { print(x); return x; }", "FLETJS020", "std.print")]
    [InlineData("fun g(x: Int): String { return str(x); }\n@compute\nfun f(x: Int): Int { return len(g(x)); }", "FLETJS020", "through 'g'")]
    [InlineData("var counter = 0;\nexport fun tick() { counter = counter + 1; }\n@compute\nfun f(x: Int): Int { return x + counter; }", "FLETJS020", "module variable")]
    [InlineData("@compute\nfun f(x: Int): List<Int> { return [x]; }", "FLETJS020", "returns a List<Int>")]
    [InlineData("@compute\nfun f(xs: List<Float>): Float {\n    var s = 0.0;\n    for (x in xs) { s = s + x; }\n    return s;\n}", "FLETJS020", "for (x in list)")]
    [InlineData("@compute\nconst K = 3;\nfun f(x: Int): Int { return x + K; }", "FLETJS021", "above a top-level function")]
    [InlineData("@compute(fast = true)\nfun f(x: Int): Int { return x; }", "FLETJS021", "no argument")]
    public void OutsideTheSubset_IsAnErrorThatSaysWhy(string declarations, string code, string fragment)
    {
        string source = declarations + "\nexport fun main() { print(f(" + (declarations.Contains("s: String") ? "\"ab\"" :
            declarations.Contains("xs: List") ? "[1.0]" : "1") + ")); }\n";
        FletWebCompilationResult result = FletWebCompiler.CompileSource(source);
        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == code);
        Assert.Contains(fragment, diagnostic.Message);
    }

    [Fact]
    public void TheAnnotation_LeavesTheBytecodeAsItIs()
    {
        // The native builds and the CCMEL host surface read bytecode: @compute must not change one instruction,
        // constant or function, only the web build reads it.
        const string body = """
            fun dist(a: Float, b: Float): Float {
                if (a > b) { return a - b; }
                return b - a;
            }
            print(dist(1.0, 4.0));
            """;
        BytecodeModule plain = CompileModule(body);
        BytecodeModule marked = CompileModule("@compute\n" + body);
        Assert.Equal(plain.Functions.Select(f => f.Name), marked.Functions.Select(f => f.Name));
        Assert.Equal(plain.Instructions.Select(i => (i.OpCode, i.Operand, i.Operand2)),
            marked.Instructions.Select(i => (i.OpCode, i.Operand, i.Operand2)));
        Assert.Equal(plain.Constants.Count, marked.Constants.Count);
    }

    [Fact]
    public async Task ComputeBeforeFun_IsTheAnnotation()
    {
        string source = """
            include std.math as math;
            compute fun dist(a: Float, b: Float): Float {
                if (a > b) { return a - b; }
                return b - a;
            }
            export compute fun hyp(x: Float, y: Float): Float { return math.sqrt(x * x + y * y); }
            fun compute(x: Int): Int { return x + 1; }
            export fun main() {
                const compute2 = compute(41);
                print(dist(1.0, 3.5) + hyp(3.0, 4.0));
                print(compute2);
            }
            """;
        string vm = RunVmPrints(source);
        Assert.Equal("7.5\n42\n", vm);
        (string js, bool wasm) = Compile(source);
        if (wasm)
            Assert.Contains("// @compute: dist, hyp run as WebAssembly", js);
        Run run = await RunMain(js);
        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal(vm, run.Output);
        // The same bytecode as @compute and as no mark at all.
        const string body = "fun dist(a: Float, b: Float): Float { return a - b; }\nprint(dist(1.0, 4.0));\n";
        BytecodeModule plain = CompileModule(body);
        BytecodeModule keyword = CompileModule("compute " + body);
        Assert.Equal(plain.Instructions.Select(i => (i.OpCode, i.Operand, i.Operand2)),
            keyword.Instructions.Select(i => (i.OpCode, i.Operand, i.Operand2)));
    }

    [Fact]
    public async Task AModuleConstant_IsReadAsItsLiteral()
    {
        string source = """
            include std.math as math;
            const RING = 100.0;
            const SLICES = 8;
            @compute
            fun slice(dx: Float, dy: Float): Int {
                var a = math.atan2(dx, -dy) * 180.0 / math.PI;
                if (a < 0.0) { a = a + 360.0; }
                return Int(math.floor(a / (360.0 / Float(SLICES)))) % SLICES + Int(RING);
            }
            export fun main() {
                print(slice(1.0, 0.5));
                print(slice(-3.0, -2.0));
            }
            """;
        string vm = RunVmPrints(source);
        (string js, bool wasm) = Compile(source);
        Run run = await RunMain(js);
        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal(vm, run.Output);
        if (wasm)
            Assert.True(run.WasmCalls > 0);
    }

    [Fact]
    public void OnTheVirtualMachine_ComputeIsANormalFunction() =>
        Assert.Equal("26\n", RunVmPrints("""
            @compute
            fun sq(x: Int): Int { return x * x; }
            export fun main() { print(sq(5) + 1); }
            """));

    // ───────────────────────────── harness ─────────────────────────────

    private static BytecodeModule CompileModule(string source)
    {
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        FletCompilationResult compiled = FletCompilation.Create(source).Compile(host);
        Assert.True(compiled.IsSuccess, string.Join("\n", compiled.Diagnostics));
        return compiled.Module!;
    }

    private static (string Js, bool Wasm) Compile(string source)
    {
        FletWebCompilationResult result = FletWebCompiler.CompileSource(source);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        return (result.JavaScript!, result.Diagnostics.All(d => d.Code != "FLETJS022"));
    }

    private static string RunVmPrints(string source) => RunVmPrints(source, out _);

    private static string RunVmPrints(string source, out string? error)
    {
        using StringWriter output = new() { NewLine = "\n" };
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
        FletCompilationResult compiled = FletCompilation.Create(source).Compile(host);
        Assert.True(compiled.IsSuccess, string.Join("\n", compiled.Diagnostics));
        using FletVirtualMachine vm = new(compiled.Module!, host);
        FletExecutionResult execution = vm.Execute();
        if (execution.IsSuccess)
            execution = vm.InvokeFunction("main");
        error = execution.Error?.Code;
        return output.ToString();
    }

    private sealed record Run(string Output, string Error, int ExitCode, int WasmCalls);

    /// <summary>
    /// The module imported after the harness wraps WebAssembly.Instance to count the calls its exports get (or
    /// removes WebAssembly), then its main called; the count is the last line of stderr.
    /// </summary>
    private static async Task<Run> RunMain(string module, bool withoutWebAssembly = false, bool wasmSwitchedOff = false)
    {
        string folder = Directory.CreateTempSubdirectory("froglet-wasm-").FullName;
        try
        {
            string path = Path.Combine(folder, "module.mjs");
            await File.WriteAllTextAsync(path, module, new UTF8Encoding(false));
            string harness = (wasmSwitchedOff ? "globalThis.frogletCompute = { wasm: false };\n" : "") + (withoutWebAssembly
                    ? "delete globalThis.WebAssembly;\n"
                    : """
                      const I = WebAssembly.Instance;
                      WebAssembly.Instance = function (m, i) {
                          const x = new I(m, i), e = {};
                          for (const k in x.exports) {
                              const v = x.exports[k];
                              e[k] = typeof v == "function" ? (...a) => { globalThis.__calls = (globalThis.__calls | 0) + 1; return v(...a); } : v;
                          }
                          return { exports: e };
                      };

                      """) +
                $"const m = await import({JsonSerializer.Serialize(new Uri(path).AbsoluteUri)});\n" +
                """
                try { m.main(); } catch (e) {
                    process.stderr.write((typeof e?.code === "string" ? e.message : "Uncoded JavaScript error: " + e) + "\n");
                    process.exitCode = 1;
                }
                process.stderr.write("calls " + (globalThis.__calls | 0));
                """;
            ProcessStartInfo start = new("node")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false
            };
            start.ArgumentList.Add("--input-type=module");
            start.ArgumentList.Add("-");
            start.Environment.Remove("NODE_OPTIONS");
            Process process;
            try
            {
                process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Node.js.");
            }
            catch (Win32Exception exception)
            {
                throw new InvalidOperationException("The web build's tests require Node.js (node on PATH).", exception);
            }
            using (process)
            {
                using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
                Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
                Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
                await process.StandardInput.WriteAsync(harness.AsMemory(), timeout.Token);
                process.StandardInput.Close();
                await process.WaitForExitAsync(timeout.Token);
                string error = await stderr;
                int last = error.LastIndexOf("calls ", StringComparison.Ordinal);
                int calls = last >= 0 && int.TryParse(error[(last + 6)..].Trim(), out int count) ? count : -1;
                return new Run(await stdout, last >= 0 ? error[..last] : error, process.ExitCode, calls);
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
