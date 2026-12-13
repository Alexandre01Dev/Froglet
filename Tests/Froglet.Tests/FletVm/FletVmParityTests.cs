using System.Text;
using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests.FletVm;

/// <summary>
/// The virtual machine written in Froglet (Tools/FletVm, the C# machine ported to Froglet) against the C# one. Every
/// program of the corpus (Tests/Froglet.Corpus) is compiled, written as a .fletbc file and run by the C# machine; then
/// the Froglet machine reads that file and runs it, itself running on the C# machine and on the typed IL tier. Both must
/// print the same lines and end with the same error (code and message), which Tools/FletVm/Driver.flet prints as a last
/// line <c>#fletvm-error CODE: message</c>.
/// <para>
/// A program that uses what the port does not have (the collections beside List and Map, futures, workers) is refused
/// with a code starting with FLETVM: <see cref="Refused"/> lists those programs and why, so that a refusal appearing
/// anywhere else fails, and what such a program printed before the refusal must still match.
/// </para>
/// </summary>
public sealed class FletVmParityTests
{
    /// <summary>The corpus programs the port refuses, with the refusal code each ends with.</summary>
    private static readonly IReadOnlyDictionary<string, string> Refused = new Dictionary<string, string>
    {
        // Workers are a host facility a sandboxed mod does not get.
        ["example-workers-move"] = "FLETVM02",
        ["workers-channels"] = "FLETVM02",
    };

    public static TheoryData<string> ProgramIds()
    {
        TheoryData<string> ids = [];
        foreach ((string id, _, _, _) in CorpusTests.Programs())
            ids.Add(id);
        return ids;
    }

    private static readonly Lazy<PortOnVm> VmPort = new(() => new PortOnVm());

    private static readonly Lazy<PortOnIl> IlPort = new(() => new PortOnIl());

    [Theory]
    [MemberData(nameof(ProgramIds))]
    public void AProgramRunsOnTheFrogletMachineAsOnTheCSharpOne(string id)
    {
        (string expected, string bytecodePath) = Prepare(id);
        try
        {
            AssertSameRun(id, expected, VmPort.Value.Run(bytecodePath));
        }
        finally
        {
            File.Delete(bytecodePath);
        }
    }

    [Theory]
    [MemberData(nameof(ProgramIds))]
    public void AProgramRunsOnTheFrogletMachineCompiledToIlAsOnTheCSharpOne(string id)
    {
        (string expected, string bytecodePath) = Prepare(id);
        try
        {
            AssertSameRun(id, expected, IlPort.Value.Run(bytecodePath));
        }
        finally
        {
            File.Delete(bytecodePath);
        }
    }

    /// <summary>
    /// What the port refuses is refused cleanly: an opcode it does not run stops the run with FLETVM01 and a message
    /// that names the opcode, never a crash or a wrong result.
    /// </summary>
    [Fact]
    public void AsyncAndFuturesRunAsOnTheCSharpMachine()
    {
        string source = """
            async fun addOne(x: Int): Int {
                Int v = await Future.resolved(x);
                return v + 1;
            }
            async fun run(): Void {
                Int a = await addOne(41);
                print("got", a);
                Future<Int> f = Future.resolved(10);
                f.then(fun(r: Result<Int, Error>): Void {
                    match (r) {
                        Ok(n) => { print("then", n); }
                        Err(e) => { print("err", e.code); }
                    }
                });
            }
            run().detach();
            """;
        (string expected, string bytecodePath) = PrepareSource("async-futures", source);
        try
        {
            AssertSameRun("async-futures", expected, VmPort.Value.Run(bytecodePath));
            AssertSameRun("async-futures", expected, IlPort.Value.Run(bytecodePath));
        }
        finally
        {
            File.Delete(bytecodePath);
        }
    }

    [Fact]
    public void IntsOrderExactlyPastTwoToThe53AsOnTheCSharpMachine()
    {
        // 2^53 + 1 and 2^53 round to one double: compared as doubles they would be equal. Every path compares two
        // Ints as 64-bit Ints: globals, parameters, a loop's compare and branch, the ends of Int64. An Int against a
        // Float still compares as two doubles, as C# and C compare a long with a double.
        string source = """
            fun bump(value: Int): Int { return value + 1; }
            fun greater(a: Int, b: Int): Bool { return a > b; }
            fun less(a: Int, b: Int): Bool { return a < b; }
            var big = 9007199254740992;
            var next = bump(big);
            print(next > big, next >= big, next < big, next <= big, big < next, big >= next);
            print(greater(next, big), less(big, next), greater(big, next), less(next, big));
            var count = 0;
            var index = big;
            while (index < bump(big)) {
                count += 1;
                index += 1;
            }
            print(count);
            for (k in 0..3) {
                if (big + k > big) { print("above", k); }
            }
            var top = 9223372036854775807;
            var below = top - 1;
            print(top > below, below < top, top <= below, top >= top);
            var bottom = -9223372036854775807 - 1;
            print(bottom < bump(bottom), bump(bottom) > bottom);
            var exactFloat = 9007199254740992.0;
            print(next > exactFloat, next >= exactFloat);
            """;
        (string expected, string bytecodePath) = PrepareSource("int-order-past-2-53", source);
        try
        {
            Assert.Equal(
                "true true false false true false\ntrue true false false\n1\nabove 1\nabove 2\n" +
                "true true false true\ntrue true\nfalse true\n",
                expected.ReplaceLineEndings("\n"));
            AssertSameRun("int-order-past-2-53", expected, VmPort.Value.Run(bytecodePath));
            AssertSameRun("int-order-past-2-53", expected, IlPort.Value.Run(bytecodePath));
        }
        finally
        {
            File.Delete(bytecodePath);
        }
    }

    [Fact]
    public void ListSortAndCoreStdlibRunAsOnTheCSharpMachine()
    {
        string source = """
            var nums = [5, 1, 4, 2, 3];
            nums.sort();
            print(nums);
            nums.sort(fun(a: Int, b: Int): Int { return b - a; });
            print(nums);
            nums.resize(7, 0);
            print(nums);
            nums.truncate(3);
            print(nums);
            print(3.14159.toFixed(2), (7).toFixed(1));
            var bytes = toUtf8("héllo");
            print(bytes.length, "héllo".utf8Length, fromUtf8(bytes));
            """;
        (string expected, string bytecodePath) = PrepareSource("sort-and-stdlib", source);
        try
        {
            AssertSameRun("sort-and-stdlib", expected, VmPort.Value.Run(bytecodePath));
            AssertSameRun("sort-and-stdlib", expected, IlPort.Value.Run(bytecodePath));
        }
        finally
        {
            File.Delete(bytecodePath);
        }
    }

    private static void AssertSameRun(string id, string expected, string actual)
    {
        int refusal = actual.IndexOf("#fletvm-error FLETVM", StringComparison.Ordinal);
        if (Refused.TryGetValue(id, out string? code))
        {
            Assert.True(refusal >= 0, $"{id} was expected to be refused with {code}, and ran:\n{actual}");
            Assert.StartsWith($"#fletvm-error {code}:", actual[refusal..]);
            Assert.StartsWith(actual[..refusal], expected);
            return;
        }
        if (refusal >= 0)
            Assert.Fail($"{id} was refused:\n{actual[refusal..]}");
        if (expected != actual)
            Assert.Fail(global::Froglet.Tests.SelfHost.FletSelfHostParityTests.FirstDifference(id, expected, actual));
    }

    /// <summary>The program's expected output (with its error line) and the path of its .fletbc file.</summary>
    private static (string Expected, string BytecodePath) Prepare(string id)
    {
        (string _, string path, string _, string? _) = CorpusTests.Programs().Single(program => program.Id == id);
        return PrepareSource(id, File.ReadAllText(path), path);
    }

    internal static (string Expected, string BytecodePath) PrepareSource(string id, string source, string? path = null)
    {
        path ??= Path.Combine(Path.GetTempPath(), id + ".flet");
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source, path).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        BytecodeModule module = compilation.Module!;
        byte[] bytes = FletBytecodeFile.Write(module, host, new FletBytecodeWriteOptions { SourceRoot = Path.GetDirectoryName(path) });
        string bytecodePath = Path.Combine(Path.GetTempPath(), $"fletvm-{id}-{Guid.NewGuid():N}.fletbc");
        File.WriteAllBytes(bytecodePath, bytes);

        using FletVirtualMachine machine = new(module, host);
        FletExecutionResult result = machine.Execute();
        StringBuilder expected = new(output.ToString().ReplaceLineEndings("\n"));
        if (result.Error is { } error)
            expected.Append($"#fletvm-error {error.Code}: {error.Message}\n");
        return (expected.ToString(), bytecodePath);
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();

    private const string DriverSource =
        "import Driver.{runFile};\n\nfun parity(path: String): Int {\n    return runFile(path);\n}\n";

    private static string DriverPath() => Path.Combine(RepositoryRoot(), "Tools", "FletVm", "parity_driver.flet");

    private static FletHost CreatePortHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AllowNativeLibraries()
        .Build();

    /// <summary>Tools/FletVm compiled once and run on the C# machine; each program is a call of its runFile.</summary>
    private sealed class PortOnVm
    {
        private readonly StringWriter _output = new();
        private readonly FletVirtualMachine _machine;
        private readonly object _gate = new();

        public PortOnVm()
        {
            FletHost host = CreatePortHost(_output);
            FletCompilationResult compilation = FletCompilation.Create(DriverSource, DriverPath()).Compile(host);
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
            _machine = new FletVirtualMachine(compilation.Module!, host);
            FletExecutionResult initialization = _machine.Execute(Unlimited);
            Assert.True(initialization.IsSuccess, initialization.Error?.ToString());
        }

        public string Run(string bytecodePath)
        {
            lock (_gate)
            {
                _output.GetStringBuilder().Clear();
                FletExecutionResult call = _machine.InvokeFunction("parity", [FletValue.FromString(bytecodePath)], Unlimited);
                Assert.True(call.IsSuccess, call.Error?.ToString() + _output);
                return _output.ToString().ReplaceLineEndings("\n");
            }
        }
    }

    /// <summary>Tools/FletVm compiled once by the typed IL tier; each program is a call of its runFile.</summary>
    internal sealed class PortOnIl
    {
        private readonly StringWriter _output = new();
        private readonly FletIlCompiledModule _module;
        private readonly object _gate = new();

        public PortOnIl()
        {
            FletHost host = CreatePortHost(_output);
            FletCompilationResult compilation = FletCompilation.Create(DriverSource, DriverPath()).Compile(host);
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
            FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule("parity");
            Assert.True(il.IsSuccess, $"The IL tier refused Tools/FletVm: {il.Reason?.Id} {il.Reason}");
            _module = il.Module!;
            _module.Initialize();
        }

        public string Run(string bytecodePath)
        {
            lock (_gate)
            {
                _output.GetStringBuilder().Clear();
                FletExecutionResult call = _module.InvokeFunction("parity", [FletValue.FromString(bytecodePath)], Unlimited);
                Assert.True(call.IsSuccess, call.Error?.ToString() + _output);
                return _output.ToString().ReplaceLineEndings("\n");
            }
        }
    }

    // No instruction budget, as `frog run` gives none.
    private static readonly FletExecutionOptions Unlimited = new() { InstructionBudget = long.MaxValue };

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                return directory.FullName;
        }
        throw new InvalidOperationException("The repository root was not found above the test assembly.");
    }
}
