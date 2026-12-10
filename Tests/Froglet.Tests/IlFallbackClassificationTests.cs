using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Locks the structured IL fallback contract: every rejection carries a stable code, the support
/// matrix stays complete, and closed fallbacks stay closed.
/// </summary>
public sealed class IlFallbackClassificationTests
{
    [Fact]
    public void SupportMatrix_DescribesEveryFallbackCodeExactlyOnce()
    {
        FletIlFallbackCode[] declaredCodes = Enum.GetValues<FletIlFallbackCode>();

        Assert.Equal(declaredCodes.Length, FletIlSupportMatrix.Entries.Count);
        foreach (FletIlFallbackCode code in declaredCodes)
        {
            FletIlSupportEntry entry = FletIlSupportMatrix.GetEntry(code);
            Assert.Equal(code, entry.Code);
            Assert.Equal($"FLETIL{(int)code}", entry.Id);
            Assert.False(string.IsNullOrWhiteSpace(entry.Construct));
            Assert.False(string.IsNullOrWhiteSpace(entry.Description));
        }
        Assert.Equal(
            FletIlSupportMatrix.Entries.OrderBy(entry => (int)entry.Code).Select(entry => entry.Code),
            FletIlSupportMatrix.Entries.Select(entry => entry.Code));
        Assert.Equal(
            FletIlSupportMatrix.Entries.Count,
            FletIlSupportMatrix.Entries.Select(entry => entry.Id).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void SupportMatrix_PinsStableIdentifiersForPublishedCodes()
    {
        Assert.Equal("FLETIL1001", FletIlSupportMatrix.GetId(FletIlFallbackCode.DynamicCodeUnavailable));
        Assert.Equal("FLETIL1301", FletIlSupportMatrix.GetId(FletIlFallbackCode.GlobalTypeUnknown));
        Assert.Equal("FLETIL1308", FletIlSupportMatrix.GetId(FletIlFallbackCode.NumericPromotionUnavailable));
        Assert.Equal("FLETIL1401", FletIlSupportMatrix.GetId(FletIlFallbackCode.UnsupportedOpcode));
        Assert.Equal(
            FletIlSupportLevel.VmByPolicy,
            FletIlSupportMatrix.GetEntry(FletIlFallbackCode.DynamicCodeUnavailable).SupportLevel);
        Assert.Equal(
            FletIlSupportLevel.VmByPolicy,
            FletIlSupportMatrix.GetEntry(FletIlFallbackCode.NumericPromotionUnavailable).SupportLevel);
    }

    [Fact]
    public void SupportMatrix_ClaimsEveryDeclaredOpcode()
    {
        OpCode[] declared = Enum.GetValues<OpCode>();

        Assert.Equal(declared.Length, FletIlSupportMatrix.SupportedOpcodes.Count);
        Assert.Equal(declared.ToHashSet(), FletIlSupportMatrix.SupportedOpcodes.ToHashSet());
    }

    [Fact]
    public void CompileFunction_UnknownRootFunction_ReportsRootFunctionNotFound()
    {
        FletCompilationResult compilation = Compile("fun known(): Int { return 1; }");

        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!)
            .CompileFunction("missing");

        Assert.False(ilCompilation.IsSuccess);
        Assert.Equal(FletIlFallbackCode.RootFunctionNotFound, ilCompilation.Reason!.Code);
        Assert.Equal(FletIlFallbackCategory.Request, ilCompilation.Reason.Category);
        Assert.Equal(FletIlSupportLevel.Rejected, ilCompilation.Reason.SupportLevel);
        Assert.StartsWith("[FLETIL1101] ", ilCompilation.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public void CompileFunction_GlobalReadWithoutModuleInference_ReportsGlobalTypeUnknown()
    {
        FletCompilationResult compilation = Compile(
            """
            var total = 41;
            fun read(): Int {
                return total + 1;
            }
            """);

        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!)
            .CompileFunction("read");

        Assert.False(ilCompilation.IsSuccess);
        FletIlFallbackReason reason = ilCompilation.Reason!;
        Assert.Equal(FletIlFallbackCode.GlobalTypeUnknown, reason.Code);
        Assert.Equal(FletIlFallbackCategory.TypeInference, reason.Category);
        Assert.Equal(FletIlSupportLevel.TemporarilyLimited, reason.SupportLevel);
        Assert.Equal("read", reason.FunctionName);
        Assert.Equal("il-test.flet", reason.FilePath);
        Assert.NotNull(reason.Span);
    }

    [Fact]
    public void CompileFunction_UnsafeSignedUnsignedMix_ReportsNumericPromotionUnavailable()
    {
        FletCompilationResult compilation = Compile(
            """
            fun mix(a: Int, b: UInt64): Number {
                return a + b;
            }
            """);

        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!)
            .CompileFunction("mix");

        Assert.False(ilCompilation.IsSuccess);
        FletIlFallbackReason reason = ilCompilation.Reason!;
        Assert.Equal(FletIlFallbackCode.NumericPromotionUnavailable, reason.Code);
        Assert.Equal(FletIlSupportLevel.VmByPolicy, reason.SupportLevel);
        Assert.Equal("mix", reason.FunctionName);
        Assert.Equal("Add", reason.Construct);
        Assert.NotNull(reason.Span);
    }

    [Fact]
    public void CompileFunction_NonStringErrorArgument_ReportsRuntimeTypeCheckUnprovable()
    {
        FletCompilationResult compilation = Compile(
            """
            fun boom(code: Int): Int {
                throw Error(code, "boom");
            }
            """);

        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!)
            .CompileFunction("boom");

        Assert.False(ilCompilation.IsSuccess);
        Assert.Equal(FletIlFallbackCode.RuntimeTypeCheckUnprovable, ilCompilation.Reason!.Code);
        Assert.Equal("boom", ilCompilation.Reason.FunctionName);
    }

    [Fact]
    public void CompileModule_RefusalOfEveryMode_IsLoweredOnce()
    {
        // A jump out of the function's body (matching the built-in Result against an Any subject) is refused with
        // or without the generated types, so the unrefined lowering is not run a second time only to refuse it again.
        FletCompilationResult compilation = Compile(
            """
            fun inspect(value: Any): Int {
                return match (value) {
                    Result.Ok(_) => 1,
                    Result.Err(_) => 0,
                    _ => -1
                };
            }
            var result = inspect(1);
            """);

        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!).CompileModule();

        Assert.False(ilCompilation.IsSuccess);
        Assert.Equal(FletIlFallbackCode.InvalidJumpTarget, ilCompilation.Reason!.Code);
        Assert.Equal(1, FletIlCompiler.LastCompilationPasses);
        Assert.Null(FletIlCompiler.LastRefinementFailure);
    }

    [Fact]
    public void CompileModule_RefusalThatMayDependOnTypes_IsLoweredAgainUnrefined()
    {
        FletCompilationResult compilation = Compile(
            """
            fun boom(code: Int): Int {
                throw Error(code, "boom");
            }

            var result = boom(1);
            """);

        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!).CompileModule();

        Assert.False(ilCompilation.IsSuccess);
        Assert.Equal(FletIlFallbackCode.RuntimeTypeCheckUnprovable, ilCompilation.Reason!.Code);
        Assert.Equal(2, FletIlCompiler.LastCompilationPasses);
        Assert.StartsWith("[FLETIL1311] ", FletIlCompiler.LastRefinementFailure, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyRefusalsBlindToNominalTypesSkipTheUnrefinedLowering()
    {
        // A conversion between nominal types, a type the inference could not settle or a merge it could not
        // join may succeed without the generated types, so each of those still goes through the unrefined
        // lowering; only these are refused the same way in both.
        FletIlFallbackCode[] skipped = Enum.GetValues<FletIlFallbackCode>()
            .Where(FletIlCompiler.IsRefusedInEveryMode)
            .ToArray();

        Assert.Equal(
            [
                FletIlFallbackCode.RootFunctionNotFound, FletIlFallbackCode.RootFunctionAmbiguous,
                FletIlFallbackCode.UnsupportedOpcode, FletIlFallbackCode.UnsupportedConstantKind,
                FletIlFallbackCode.AsyncUnsupported,
                FletIlFallbackCode.FunctionTooLarge, FletIlFallbackCode.InvalidJumpTarget
            ],
            skipped);
        Assert.False(FletIlCompiler.IsRefusedInEveryMode(FletIlFallbackCode.CallArgumentTypeMismatch));
        Assert.False(FletIlCompiler.IsRefusedInEveryMode(FletIlFallbackCode.ReturnTypeMismatch));
        Assert.False(FletIlCompiler.IsRefusedInEveryMode(FletIlFallbackCode.FieldStoreTypeMismatch));
        Assert.False(FletIlCompiler.IsRefusedInEveryMode(FletIlFallbackCode.ControlFlowStackMismatch));
        Assert.False(FletIlCompiler.IsRefusedInEveryMode(FletIlFallbackCode.ClosureUnsupported));
    }

    [Fact]
    public void CompileModule_RejectedCallee_PreservesRootCauseCode()
    {
        FletCompilationResult compilation = Compile(
            """
            fun boom(code: Int): Int {
                throw Error(code, "boom");
            }

            var result = boom(1);
            """);

        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!)
            .CompileModule();

        Assert.False(ilCompilation.IsSuccess);
        FletIlFallbackReason reason = ilCompilation.Reason!;
        Assert.Equal(FletIlFallbackCode.RuntimeTypeCheckUnprovable, reason.Code);
        Assert.Contains("Called function 'boom' is not IL-compatible", reason.Message, StringComparison.Ordinal);
        Assert.StartsWith("[FLETIL1311] ", ilCompilation.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public void CompileModule_UntypedCalleeParameter_NoLongerFallsBack()
    {
        const string source = """
            fun describe(value) {
                return value;
            }

            print(describe(21), describe("frog"));
            """;

        StringWriter vmOutput = new();
        FletHost vmHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(vmOutput), exposeGlobally: true)
            .Build();
        FletCompilationResult vmCompilation = FletCompilation.Create(source, "untyped-vm.flet").Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join(Environment.NewLine, vmCompilation.Diagnostics));
        using Froglet.Runtime.FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);

        StringWriter ilOutput = new();
        FletHost ilHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(ilOutput), exposeGlobally: true)
            .Build();
        FletCompilationResult ilSource = FletCompilation.Create(source, "untyped-il.flet").Compile(ilHost);
        Assert.True(ilSource.IsSuccess, string.Join(Environment.NewLine, ilSource.Diagnostics));
        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(ilSource.Module!, ilHost).CompileModule();

        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        ilCompilation.Module!.Initialize();
        Assert.Equal(vmOutput.ToString(), ilOutput.ToString());
    }

    [Fact]
    public void CompileFunction_TypedRootCallingUntypedCallee_ExecutesOnIl()
    {
        FletCompilationResult compilation = Compile(
            """
            fun identity(value) {
                return value;
            }

            fun caller(seed: Int): Int {
                return identity(seed) * 2;
            }
            """);

        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!)
            .CompileFunction("caller");

        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        Func<long, long> caller = ilCompilation.Function!.CreateDelegate<Func<long, long>>();
        Assert.Equal(42, caller(21));
    }

    private static FletCompilationResult Compile(string source)
    {
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "il-test.flet").Compile(host);
        Assert.True(
            compilation.IsSuccess,
            string.Join(Environment.NewLine, compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        return compilation;
    }
}
