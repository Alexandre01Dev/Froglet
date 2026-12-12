using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class IlCompilationTests
{
    private delegate void SetValueByReference(ref long value);

    [Fact]
    public void CompileFunction_ExecutesTypedIntegerLoop()
    {
        FletIlCompiledFunction function = CompileFunction(
            """
            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    checksum += (index % 97) * 3;
                    index += 1;
                }
                return checksum;
            }
            """,
            "kernel");
        Func<long, long> kernel = function.CreateDelegate<Func<long, long>>();

        Assert.Equal(NativeKernel(250_000), kernel(250_000));
    }

    [Theory]
    [InlineData(4, 8)]
    [InlineData(11, 10)]
    public void CompileFunction_ExecutesTypedBranches(long value, long expected)
    {
        FletIlCompiledFunction function = CompileFunction(
            """
            fun choose(value: Int): Int {
                if (value > 10) {
                    return 10;
                }
                return value * 2;
            }
            """,
            "choose");
        Func<long, long> choose = function.CreateDelegate<Func<long, long>>();

        Assert.Equal(expected, choose(value));
    }

    [Fact]
    public void CompileFunction_ExecutesTypedBooleanOperations()
    {
        FletIlCompiledFunction function = CompileFunction(
            """
            fun isSmallAndDifferent(value: Int): Bool {
                return value < 10 && value != 5;
            }
            """,
            "isSmallAndDifferent");
        Func<long, bool> predicate = function.CreateDelegate<Func<long, bool>>();

        Assert.True(predicate(4));
        Assert.False(predicate(5));
        Assert.False(predicate(12));
    }

    [Fact]
    public void CompileFunction_ExecutesRuntimeTypeTestsWithoutVmFallback()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun isInteger(value: Any): Bool { return value is Int; }",
            "isInteger");
        Func<FletValue, bool> isInteger = function.CreateDelegate<Func<FletValue, bool>>();

        Assert.True(isInteger(FletValue.FromInteger(42)));
        Assert.False(isInteger(FletValue.FromString("42")));
    }

    [Fact]
    public void CompileFunction_ExecutesTryCatchAndThrowAsNativeIl()
    {
        FletIlCompiledFunction function = CompileFunction(
            """
            fun recover(value: Int): Int {
                try {
                    if (value < 0) {
                        throw Error("NEGATIVE", "value must be positive");
                    }
                    return value * 2;
                }
                catch (error: Error) {
                    return 7;
                }
            }
            """,
            "recover");
        Func<long, long> recover = function.CreateDelegate<Func<long, long>>();

        Assert.Equal(10, recover(5));
        Assert.Equal(7, recover(-1));
    }

    [Fact]
    public void CompileModuleInitializer_CatchesDynamicRuntimeFailuresAsNativeIl()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(
            """
            try {
                Any zero = 0;
                print(10 / zero);
            }
            catch (error: Error) {
                print(error.code);
            }
            """,
            "il-errors.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.Invoke();

        Assert.Equal($"FLET2002{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_ExecutesMultipleCatchesAndFinallyAsNativeIl()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            class SaveError extends Error {
                String savePath;
            }

            String trace = "";

            fun run(mode: Int): Int {
                try {
                    trace += "T";
                    if (mode == 1) {
                        throw SaveError("slot.flet");
                    }
                    if (mode == 2) {
                        throw Error("OTHER", "other failure");
                    }
                    return 10;
                }
                catch (error: SaveError) {
                    trace += "S";
                    return 20;
                }
                catch (error: Error) {
                    trace += "E";
                    return 30;
                }
                finally {
                    trace += "F";
                }
            }

            print(run(0), run(1), run(2), trace);
            """, "il-finally.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.Invoke();

        Assert.Equal($"10 20 30 TFTSFTEF{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_ExecutesTypeTestBindingsAsNativeIl()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            class SaveError extends Error {
                String savePath;
            }

            fun describe(error: Error): String {
                if (error is SaveError saveError) {
                    return saveError.savePath;
                }
                return error.code;
            }

            print(describe(SaveError("slot-3.json")));
            print(describe(Error("NETWORK", "offline")));
            """, "il-is-binding.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.Invoke();

        Assert.Equal($"slot-3.json{Environment.NewLine}NETWORK{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_ExecutesSafeMemberAccessAsNativeIl()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            class Player {
                String name = "frog";

                fun label(): String {
                    return this.name + " player";
                }
            }

            Player? player;
            print(player?.name ?? "Unknown");
            print(player?.label() ?? "No player");
            player = Player();
            print(player?.name ?? "Unknown");
            print(player?.label() ?? "No player");
            if (player != null) {
                print(player.name, player.label());
            }
            """, "il-safe-access.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.Invoke();

        Assert.Equal(
            $"Unknown{Environment.NewLine}No player{Environment.NewLine}" +
            $"frog{Environment.NewLine}frog player{Environment.NewLine}" +
            $"frog frog player{Environment.NewLine}",
            output.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_ExecutesSafeVoidInterfaceCallsAsNativeIl()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            interface IAction {
                fun action(): Void;
            }

            class Action : IAction {
                fun action(): Void {
                    print("action");
                }
            }

            Action? missing;
            missing?.action();
            Action? present = Action();
            present?.action();
            """, "il-safe-void-call.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.Invoke();

        Assert.Equal($"action{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileFunction_PreservesCheckedIntegerOverflow()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun increment(value: Int): Int { return value + 1; }",
            "increment");
        Func<long, long> increment = function.CreateDelegate<Func<long, long>>();

        Assert.Throws<OverflowException>(() => increment(long.MaxValue));
    }

    [Fact]
    public void CompileFunction_PreservesCheckedIntegerNegation()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun negate(value: Int): Int { return -value; }",
            "negate");
        Func<long, long> negate = function.CreateDelegate<Func<long, long>>();

        Assert.Equal(-42, negate(42));
        Assert.Throws<OverflowException>(() => negate(long.MinValue));
    }

    [Fact]
    public void CompileFunction_UsesCheckedUInt8Boundaries()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun increment(value: UInt8): UInt8 { return value + 1; }",
            "increment");
        Func<byte, byte> increment = function.CreateDelegate<Func<byte, byte>>();

        Assert.Equal(255, increment(254));
        // `value + 1` is computed wider than UInt8, so 256 is a value; it is the return contract that fails,
        // with the virtual machine's FLET2006 rather than an overflow.
        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => increment(255));
        Assert.StartsWith("FLET2006:", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CompileFunction_UsesNativeInt32Arithmetic()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun add(left: Int32, right: Int32): Int32 { return left + right; }",
            "add");
        Func<int, int, int> add = function.CreateDelegate<Func<int, int, int>>();

        Assert.Equal(42, add(19, 23));
        Assert.Throws<OverflowException>(() => add(int.MaxValue, 1));
    }

    [Fact]
    public void CompileFunction_UsesUnsignedArithmeticAndComparisons()
    {
        FletIlCompiledFunction addFunction = CompileFunction(
            "fun add(left: UInt32, right: UInt32): UInt32 { return left + right; }",
            "add");
        FletIlCompiledFunction compareFunction = CompileFunction(
            "fun greater(left: UInt32, right: UInt32): Bool { return left > right; }",
            "greater");
        Func<uint, uint, uint> add = addFunction.CreateDelegate<Func<uint, uint, uint>>();
        Func<uint, uint, bool> greater = compareFunction.CreateDelegate<Func<uint, uint, bool>>();

        Assert.Equal(42u, add(19, 23));
        Assert.Throws<OverflowException>(() => add(uint.MaxValue, 1));
        Assert.True(greater(uint.MaxValue, 1));
    }

    [Fact]
    public void CompileFunction_UsesNativeFloat32AndFloat64Arithmetic()
    {
        FletIlCompiledFunction singleFunction = CompileFunction(
            "fun scale(value: Float32): Float32 { return value * 2.0; }",
            "scale");
        FletIlCompiledFunction doubleFunction = CompileFunction(
            "fun add(left: Float64, right: Float64): Float64 { return left + right; }",
            "add");
        Func<float, float> scale = singleFunction.CreateDelegate<Func<float, float>>();
        Func<double, double, double> add = doubleFunction.CreateDelegate<Func<double, double, double>>();

        Assert.Equal(5.0f, scale(2.5f));
        Assert.Equal(4.0, add(1.5, 2.5));
    }

    [Fact]
    public void CompileFunction_ChecksFloat64ToFloat32Narrowing()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun narrow(value: Float64): Float32 { return value; }",
            "narrow");
        Func<double, float> narrow = function.CreateDelegate<Func<double, float>>();

        Assert.Equal(2.5f, narrow(2.5));
        Assert.Equal(float.PositiveInfinity, narrow(double.PositiveInfinity));
        // Out of Float32's range is the return contract, FLET2006, as on the virtual machine.
        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => narrow(double.MaxValue));
        Assert.StartsWith("FLET2006:", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CompileFunction_PreservesFloatingPointNaNComparisonSemantics()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun between(left: Float32, right: Float32): Bool { return left <= right; }",
            "between");
        Func<float, float, bool> between = function.CreateDelegate<Func<float, float, bool>>();

        Assert.True(between(1.0f, 2.0f));
        Assert.False(between(float.NaN, 2.0f));
        Assert.False(between(1.0f, float.NaN));
    }

    [Fact]
    public void CompileFunction_UsesFullUInt64DelegateSignatures()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun identity(value: UInt64): UInt64 { return value; }",
            "identity");
        Func<ulong, ulong> identity = function.CreateDelegate<Func<ulong, ulong>>();

        Assert.Equal(ulong.MaxValue, identity(ulong.MaxValue));
    }

    [Fact]
    public void CompileFunction_SupportsStringParametersConcatenationAndReturns()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun greet(name: String): String { return \"Hello \" + name; }",
            "greet");
        Func<string, string> greet = function.CreateDelegate<Func<string, string>>();

        Assert.Equal("Hello Froglet", greet("Froglet"));
    }

    [Fact]
    public void CompileFunction_SupportsStringAndNumericTruthiness()
    {
        FletIlCompiledFunction stringFunction = CompileFunction(
            """
            fun hasText(value: String): Bool {
                if (value) {
                    return true;
                }
                return false;
            }
            """,
            "hasText");
        FletIlCompiledFunction numberFunction = CompileFunction(
            """
            fun hasNumber(value: Int): Bool {
                if (value) {
                    return true;
                }
                return false;
            }
            """,
            "hasNumber");
        Func<string, bool> hasText = stringFunction.CreateDelegate<Func<string, bool>>();
        Func<long, bool> hasNumber = numberFunction.CreateDelegate<Func<long, bool>>();

        Assert.False(hasText(string.Empty));
        Assert.True(hasText("frog"));
        Assert.False(hasNumber(0));
        Assert.True(hasNumber(-1));
    }

    [Fact]
    public void CompileFunction_SupportsNullAndStringEquality()
    {
        FletIlCompiledFunction nullFunction = CompileFunction(
            "fun sameNull(): Bool { return null == null; }",
            "sameNull");
        FletIlCompiledFunction stringFunction = CompileFunction(
            "fun sameText(left: String, right: String): Bool { return left == right; }",
            "sameText");
        Func<bool> sameNull = nullFunction.CreateDelegate<Func<bool>>();
        Func<string, string, bool> sameText = stringFunction.CreateDelegate<Func<string, string, bool>>();

        Assert.True(sameNull());
        Assert.True(sameText("frog", "frog"));
        Assert.False(sameText("frog", "toad"));
    }

    [Fact]
    public void CompileFunction_PreservesFloatingPointEqualsNanSemantics()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun same(value: Float64): Bool { return value == value; }",
            "same");
        Func<double, bool> same = function.CreateDelegate<Func<double, bool>>();

        Assert.True(same(double.NaN));
    }

    [Fact]
    public void CompileFunction_SupportsExplicitVoidReturns()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun consume(value: String): Void { String copy = value; }",
            "consume");
        Action<string> consume = function.CreateDelegate<Action<string>>();

        consume("frog");

        Assert.Equal(typeof(void), function.ReturnType);
    }

    [Fact]
    public void CompileFunction_ChecksFloatingPointDivisionByZeroLikeTheVm()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun divide(left: Float64, right: Float64): Float64 { return left / right; }",
            "divide");
        Func<double, double, double> divide = function.CreateDelegate<Func<double, double, double>>();

        Assert.Equal(2.5, divide(5, 2));
        Assert.Throws<DivideByZeroException>(() => divide(1, 0));
    }

    [Fact]
    public void CompileFunction_EmitsDirectCallsBetweenTypedFunctions()
    {
        FletIlCompiledFunction function = CompileFunction(
            """
            fun doubleValue(value: Int): Int {
                return value * 2;
            }

            fun calculate(value: Int): Int {
                return doubleValue(value) + 1;
            }
            """,
            "calculate");
        Func<long, long> calculate = function.CreateDelegate<Func<long, long>>();

        Assert.Equal(43, calculate(21));
    }

    [Fact]
    public void CompileFunction_EmitsDirectRecursiveCalls()
    {
        FletIlCompiledFunction function = CompileFunction(
            """
            fun factorial(value: Int): Int {
                if (value <= 1) {
                    return 1;
                }
                return value * factorial(value - 1);
            }
            """,
            "factorial");
        Func<long, long> factorial = function.CreateDelegate<Func<long, long>>();

        Assert.Equal(720, factorial(6));
    }

    [Fact]
    public void CompileFunction_UsesClrManagedPointersForRefParameters()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun setValue(ref value: Int): Void { value = 10; }",
            "setValue");
        SetValueByReference setValue = function.CreateDelegate<SetValueByReference>();
        long value = 5;

        setValue(ref value);

        Assert.Equal(10, value);
    }

    [Fact]
    public void CompileFunction_UsesClrManagedPointersForLocalAliases()
    {
        FletIlCompiledFunction function = CompileFunction(
            """
            fun mutate(): Int {
                Int value = 5;
                ref alias = value;
                alias += 10;
                return value;
            }
            """,
            "mutate");
        Func<long> mutate = function.CreateDelegate<Func<long>>();

        Assert.Equal(15, mutate());
    }

    [Fact]
    public void CompileFunction_InvokesTypedNativeFunctionsThroughTheHostBoundary()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(
            "fun announce(value: String): Void { print(\"Value\", value); }")
            .Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileFunction("announce");
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        Action<string> announce = ilCompilation.Function!.CreateDelegate<Action<string>>();

        announce("frog");

        Assert.Equal($"Value frog{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileFunction_UsesInferredVoidReturnTypesForUnannotatedHelpers()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun doNothing(value: Int) { Int copy = value; }",
            "doNothing");
        Action<long> doNothing = function.CreateDelegate<Action<long>>();

        doNothing(42);

        Assert.Equal(typeof(void), function.ReturnType);
    }

    [Fact]
    public void CompileModuleInitializer_ExecutesTypedGlobalsAndLoops()
    {
        FletCompilationResult compilation = Compile(
            """
            Int score = 0;
            while (score < 5) {
                score = score + 1;
            }
            """);
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        Action initialize = ilCompilation.Function!.CreateDelegate<Action>();

        initialize();
    }

    [Fact]
    public void CompileModuleInitializer_ExecutesNullableAndDefaultCollectionInitializers()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            class Inventory {
                var items: List<Int>;

                init() {
                    this.items = List<Int>();
                }
            }

            class Profile {
                var name: String;

                init() {
                    this.name = "frog";
                }
            }

            Int score;
            Int? missing;
            List<Int> values;
            Inventory first;
            Inventory second;
            Profile profile;
            values.add(score + 2);
            first.items.add(values[0]);
            print(missing == null, values[0], first.items.length, second.items.length, profile.name);
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.Invoke();

        Assert.Equal($"true 2 1 0 frog{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_ExecutesNullCoalescingAssignment()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            Int? value;
            value ??= 7;
            value ??= 9;
            print(value ?? 0);
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.Invoke();

        Assert.Equal($"7{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_SharesTypedGlobalsWithCalledFunctions()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(
            """
            Int score = 1;
            addScore(4);
            print(score);

            fun addScore(amount: Int): Void {
                score = score + amount;
            }
            """)
            .Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        Action initialize = ilCompilation.Function!.CreateDelegate<Action>();

        initialize();

        Assert.Equal($"5{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileFunction_SupportsDynamicParameters()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun increment(value): Int { return value + 1; }",
            "increment");
        Func<Froglet.Runtime.FletValue, long> increment =
            function.CreateDelegate<Func<Froglet.Runtime.FletValue, long>>();

        Assert.Equal(42, increment(Froglet.Runtime.FletValue.FromInteger(41)));
    }

    [Theory]
    [InlineData("List<Int> values = [1, 2]; values.add(3); print(values);")]
    [InlineData("List<Int> values = [10, 20, 30]; print(values[::-1]);")]
    [InlineData("Map values = { frog: 1 }; print(values);")]
    [InlineData("Map values = { frog: 1 }; values[\"frog\"] = 2; print(values);")]
    [InlineData("Map values = { frog: 1 }; print(values[\"frog\"]);")]
    [InlineData("Map values = { frog: 1 }; values[\"frog\"] = 2; print(values[\"frog\"]);")]
    public void CompileModuleInitializer_SupportsDynamicCollectionFamilies(string source)
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        Action initialize = ilCompilation.Function!.CreateDelegate<Action>();

        initialize();

        Assert.NotEmpty(output.ToString());
    }

    [Fact]
    public void CompileModule_PreservesStateAcrossNativeCollectionsLoopsAndEvents()
    {
        const string source = """
            List<Int> values = [1, 2, 3];
            Map scores = { frog: 0 };
            Int total = 0;
            values.add(4);

            on game.start() {
                for (value in values) {
                    total += value;
                }
                scores["frog"] = total;
                print("start", total, values.length, scores["frog"]);
            }

            on game.update(dt: Float) {
                values[0] = values[0] + 1;
                total += 1;
                print("update", total, values[-1], scores["frog"]);
            }
            """;
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new TestGameFletModule())
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "events-il.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModule();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        FletIlCompiledModule module = ilCompilation.Module!;

        module.Initialize();
        module.InvokeEvent(TestFletEventNames.GameStart);
        module.InvokeEventValues(TestFletEventNames.GameUpdate, FletValue.FromFloat(0.016));

        Assert.Equal(
            $"start 10 4 10{Environment.NewLine}update 11 4 10{Environment.NewLine}",
            output.ToString());
    }

    [Fact]
    public void CompileModule_MatchesVmForCollectionsLoopsNativeCallsAndEvents()
    {
        const string source = """
            List<Int> values = [1, 2, 3];
            Map scores = { frog: 0 };
            Int total = 0;
            values.add(4);

            on game.start() {
                for (value in values) {
                    total += value;
                }
                scores["frog"] = total;
                print("start", total, values.length, scores["frog"]);
            }

            on game.update(dt: Float) {
                values[0] = values[0] + 1;
                total += 1;
                print("update", total, values[-1], scores["frog"]);
            }
            """;

        StringWriter vmOutput = new();
        FletHost vmHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(vmOutput), exposeGlobally: true)
            .AddModule(new TestGameFletModule())
            .Build();
        FletCompilationResult vmCompilation = FletCompilation.Create(source, "parity-vm.flet").Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join(Environment.NewLine, vmCompilation.Diagnostics));
        using FletVirtualMachine virtualMachine = new(vmCompilation.Module!, vmHost);
        Assert.True(virtualMachine.Execute().IsSuccess);
        Assert.True(virtualMachine.InvokeEvent(TestFletEventNames.GameStart).IsSuccess);
        Assert.True(virtualMachine.InvokeEvent(
            TestFletEventNames.GameUpdate,
            [FletValue.FromFloat(0.016)]).IsSuccess);

        StringWriter ilOutput = new();
        FletHost ilHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(ilOutput), exposeGlobally: true)
            .AddModule(new TestGameFletModule())
            .Build();
        FletCompilationResult ilSource = FletCompilation.Create(source, "parity-il.flet").Compile(ilHost);
        Assert.True(ilSource.IsSuccess, string.Join(Environment.NewLine, ilSource.Diagnostics));
        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(ilSource.Module!, ilHost)
            .CompileModule();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        FletIlCompiledModule ilModule = ilCompilation.Module!;
        ilModule.Initialize();
        ilModule.InvokeEvent(TestFletEventNames.GameStart);
        ilModule.InvokeEventValues(TestFletEventNames.GameUpdate, FletValue.FromFloat(0.016));

        Assert.Equal(vmOutput.ToString(), ilOutput.ToString());
    }

    [Fact]
    public void CompileModule_DispatchesMultipleEventHandlersLikeVm()
    {
        const string source = """
            on game.start() {
                print("first");
            }

            on game.start() {
                print("second");
            }
            """;

        StringWriter vmOutput = new();
        FletHost vmHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(vmOutput), exposeGlobally: true)
            .AddModule(new TestGameFletModule())
            .Build();
        FletCompilationResult vmCompilation = FletCompilation.Create(source).Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join(Environment.NewLine, vmCompilation.Diagnostics));
        using FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.InvokeEvent(TestFletEventNames.GameStart).IsSuccess);

        StringWriter ilOutput = new();
        FletHost ilHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(ilOutput), exposeGlobally: true)
            .AddModule(new TestGameFletModule())
            .Build();
        FletCompilationResult ilSource = FletCompilation.Create(source).Compile(ilHost);
        Assert.True(ilSource.IsSuccess, string.Join(Environment.NewLine, ilSource.Diagnostics));
        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(ilSource.Module!, ilHost)
            .CompileModule();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        using FletIlCompiledModule ilModule = ilCompilation.Module!;
        ilModule.Initialize();
        ilModule.InvokeEvent(TestFletEventNames.GameStart);

        Assert.Single(ilModule.EventHandlers);
        Assert.Equal(2, ilModule.EventHandlerGroups[TestFletEventNames.GameStart].Count);
        Assert.Equal(vmOutput.ToString(), ilOutput.ToString());
        Assert.Equal($"first{Environment.NewLine}second{Environment.NewLine}", ilOutput.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_SupportsGlobalFieldAndIndexReferenceWriteBack()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        const string source = """
            class Counter { var value: Int = 5; }
            fun addTen(ref value: Int): Void { value += 10; }
            Int globalValue = 1;
            Counter counter = Counter();
            List<Int> values = [2];
            addTen(ref globalValue);
            addTen(ref counter.value);
            addTen(ref values[0]);
            print(globalValue, counter.value, values[0]);
            """;
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.CreateDelegate<Action>()();

        Assert.Equal($"11 15 12{Environment.NewLine}", output.ToString());
    }

    /// <summary>
    /// A native with no argument (a game's cameraX(), mouseX()) or with four to eight (setColor's five) is called
    /// directly, its arguments in a buffer on the stack: nothing is allocated per call. They went through an object[]
    /// and a box per argument.
    /// </summary>
    [Fact]
    public void CompileFunction_CallsNativesWithNoneOrManyArgumentsWithoutAllocating()
    {
        ProbeModule probe = new();
        FletHost host = new FletHostBuilder().AddModule(probe, exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            fun frame(count: Int): Float {
                Float total = 0.0;
                Int index = 0;
                while (index < count) {
                    total = total + tick();
                    total = total + paint(1.0, 2.0, 3.0, 4.0, total);
                    index += 1;
                }
                return total;
            }
            """, "probe.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host).CompileFunction("frame");
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        Func<long, double> frame = ilCompilation.Function!.CreateDelegate<Func<long, double>>();

        Assert.Equal(1.0 + 10.0 + 0.5, frame(1));
        long before = GC.GetAllocatedBytesForCurrentThread();
        frame(10_000);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(20_002, probe.Calls);
        Assert.True(allocated < 1024, $"{allocated} bytes allocated by 20,000 native calls");
    }

    private sealed class ProbeModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("probe", new Version(1, 0, 0), FletApiVersion.V1);

        public long Calls { get; private set; }

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction("tick", 0, 0, (ref FletCallContext _, ReadOnlySpan<Froglet.Runtime.FletValue> arguments) =>
                {
                    Calls++;
                    return FletCallResult.Success(Froglet.Runtime.FletValue.FromFloat(1.0));
                }, realTimeSafe: true, mayAllocate: false,
                functionInterface: new FletNativeFunctionInterface("One.", FletTypeFacts.Float, []));
            module.NativeFunction("paint", 5, 5, (ref FletCallContext _, ReadOnlySpan<Froglet.Runtime.FletValue> arguments) =>
                {
                    Calls++;
                    double sum = 0;
                    foreach (var argument in arguments[..4])
                        sum += argument.AsFloat();
                    return FletCallResult.Success(Froglet.Runtime.FletValue.FromFloat(sum + (arguments[4].AsFloat() == 1.0 ? 0.5 : 0.0)));
                }, realTimeSafe: true, mayAllocate: false,
                functionInterface: new FletNativeFunctionInterface("A sum.", FletTypeFacts.Float,
                    [new FletNativeParameterInfo("a", FletTypeFacts.Float, false, "A."),
                        new FletNativeParameterInfo("b", FletTypeFacts.Float, false, "B."),
                        new FletNativeParameterInfo("c", FletTypeFacts.Float, false, "C."),
                        new FletNativeParameterInfo("d", FletTypeFacts.Float, false, "D."),
                        new FletNativeParameterInfo("e", FletTypeFacts.Float, false, "E.")]));
        }
    }

    [Fact]
    public void CompileModuleInitializer_SupportsNativePropertyReferences()
    {
        MutableBoxModule module = new();
        FletHost host = new FletHostBuilder().AddModule(module, exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            Box box = createBox();
            mutate(box);
            fun mutate(box: Box): Void {
                ref value = box.value;
                value += 7;
            }
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.CreateDelegate<Action>()();

        Assert.Equal(7, module.Value);
    }

    [Fact]
    public void CompileModuleInitializer_UsesGeneratedObjectValueHooks()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            class Key {
                var value: Int = 0;
                init(value: Int) { this.value = value; }
                fun equals(other: Key): Bool { return this.value == other.value; }
                fun hashCode(): Int { return this.value; }
                fun toString(): String { return "Key"; }
            }
            Key first = Key(7);
            Key second = Key(7);
            Map values = { seed: 0 };
            values[first] = 10;
            print(first, first == second, values[second]);
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.CreateDelegate<Action>()();

        Assert.Equal($"Key true 10{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_AllowsConcreteArgumentsForObjectMethods()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            class Counter {
                var value: Int = 0;
                fun add(amount: Int): Int {
                    this.value += amount;
                    return this.value;
                }
            }

            Counter counter = Counter();
            counter.add(2);
            counter.add(3);
            print(counter.value);
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.CreateDelegate<Action>()();

        Assert.Equal($"5{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_HandlesVoidObjectMethods()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            class Counter {
                var value: Int = 5;
                fun reset(): Void {
                    this.value = 0;
                }
            }

            Counter counter = Counter();
            counter.reset();
            print(counter.value);
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.CreateDelegate<Action>()();

        Assert.Equal($"0{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_DispatchesAbstractAndInterfaceMethods()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            interface Named {
                fun name(): String
            }

            abstract class Entity : Named {
                abstract fun speed(): Int

                fun describe(): String {
                    return this.name() + ":fast";
                }
            }

            class Frog extends Entity {
                fun name(): String { return "frog"; }
                fun speed(): Int { return 9; }
            }

            Named named = Frog();
            Entity entity = Frog();
            print(named.name(), entity.speed(), entity.describe());
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.CreateDelegate<Action>()();

        Assert.Equal($"frog 9 frog:fast{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_DispatchesExplicitOverridesAndSuperCalls()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            class Entity {
                fun describe(): String { return "entity"; }
            }

            class Player extends Entity {
                override fun describe(): String {
                    return super.describe() + ":player";
                }
            }

            Player player = Player();
            print(player.describe());
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.CreateDelegate<Action>()();

        Assert.Equal($"entity:player{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CreateDelegate_RejectsAnIncompatibleSignature()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun increment(value: Int): Int { return value + 1; }",
            "increment");

        Assert.Throws<ArgumentException>(() => function.CreateDelegate<Func<int, int>>());
    }

    [Fact]
    public void Invoke_ExecutesAFunctionThroughTheToolingBoundary()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun increment(value: Int): Int { return value + 1; }",
            "increment");

        object? result = function.Invoke(41L);

        Assert.Equal(typeof(long), function.ReturnType);
        Assert.Equal([typeof(long)], function.ParameterTypes);
        Assert.Equal(42L, result);
    }

    [Fact]
    public void Invoke_RejectsAnArgumentWithTheWrongClrType()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun increment(value: Int): Int { return value + 1; }",
            "increment");

        ArgumentException exception = Assert.Throws<ArgumentException>(() => function.Invoke(41));

        Assert.Contains("must be 'Int64'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CompileFunction_DoesNotEnableAnInstructionBudgetByDefault()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun increment(value: Int): Int { return value + 1; }",
            "increment");

        Assert.False(function.HasInstructionBudget);
        Assert.Equal(0, function.ExecutedInstructionCount);
        Assert.Equal(42, function.CreateDelegate<Func<long, long>>()(41));
    }

    [Theory]
    [InlineData(FletIlBudgetMode.Safe)]
    [InlineData(FletIlBudgetMode.Exact)]
    public void CompileFunction_StopsInfiniteLoopsWhenAnInstructionBudgetIsEnabled(
        FletIlBudgetMode budgetMode)
    {
        FletIlCompiledFunction function = CompileFunction(
            """
            fun forever(): Void {
                while (true) {
                }
            }
            """,
            "forever",
            new FletIlCompilationOptions
            {
                BudgetMode = budgetMode,
                InstructionBudget = 100
            });
        Action forever = function.CreateDelegate<Action>();

        FletIlInstructionBudgetExceededException exception =
            Assert.Throws<FletIlInstructionBudgetExceededException>(forever);

        Assert.Equal(100, exception.Limit);
        Assert.True(function.HasInstructionBudget);
        Assert.InRange(function.ExecutedInstructionCount, 1, 100);
    }

    [Fact]
    public void CompileFunction_SafeBudgetStopsInfiniteRecursion()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun recurse(value: Int): Int { return recurse(value + 1); }",
            "recurse",
            new FletIlCompilationOptions
            {
                BudgetMode = FletIlBudgetMode.Safe,
                InstructionBudget = 100
            });
        Func<long, long> recurse = function.CreateDelegate<Func<long, long>>();

        FletIlInstructionBudgetExceededException exception =
            Assert.Throws<FletIlInstructionBudgetExceededException>(() => recurse(0));

        Assert.Equal(100, exception.ExecutedInstructions);
    }

    [Fact]
    public void CompileFunction_ExactBudgetMatchesVmInstructionCount()
    {
        const string source = """
            fun sum(limit: Int): Int {
                Int result = 0;
                Int index = 0;
                while (index < limit) {
                    if (index % 2 == 0) {
                        result += index;
                    }
                    index += 1;
                }
                return result;
            }
            """;
        FletCompilationResult compilation = Compile(source);
        FletHost host = new FletHostBuilder().Build();
        using FletVirtualMachine virtualMachine = new(compilation.Module!, host);
        Assert.True(virtualMachine.Execute().IsSuccess);
        FletExecutionResult vmResult = virtualMachine.InvokeFunction(
            "sum",
            [FletValue.FromInteger(100)],
            new FletExecutionOptions { InstructionBudget = 10_000 });
        FletIlCompilationResult ilCompilation = new FletIlCompiler(
            compilation.Module!,
            host,
            new FletIlCompilationOptions
            {
                BudgetMode = FletIlBudgetMode.Exact,
                InstructionBudget = 10_000
            }).CompileFunction("sum");
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        long ilResult = ilCompilation.Function!.CreateDelegate<Func<long, long>>()(100);

        Assert.True(vmResult.IsSuccess, vmResult.Error?.ToString());
        Assert.Equal(vmResult.Value.AsInteger(), ilResult);
        Assert.Equal(vmResult.ExecutedInstructionCount, ilCompilation.Function.ExecutedInstructionCount);
    }

    [Theory]
    [InlineData(FletIlBudgetMode.Safe)]
    [InlineData(FletIlBudgetMode.Exact)]
    public void CompileFunction_ResetsTheInstructionBudgetForEachRootInvocation(
        FletIlBudgetMode budgetMode)
    {
        FletIlCompiledFunction function = CompileFunction(
            """
            fun sum(limit: Int): Int {
                Int result = 0;
                Int index = 0;
                while (index < limit) {
                    result += index;
                    index += 1;
                }
                return result;
            }
            """,
            "sum",
            new FletIlCompilationOptions
            {
                BudgetMode = budgetMode,
                InstructionBudget = 1_000
            });
        Func<long, long> sum = function.CreateDelegate<Func<long, long>>();

        Assert.Equal(45, sum(10));
        long firstCount = function.ExecutedInstructionCount;
        Assert.Equal(45, sum(10));

        Assert.Equal(firstCount, function.ExecutedInstructionCount);
    }

    [Fact]
    public void CompileFunction_SupportsDeferWithoutVmFallback()
    {
        FletIlCompiledFunction function = CompileFunction(
            """
            fun cleanup(): Int {
                return 1;
            }

            fun work(): Int {
                defer cleanup();
                return 7;
            }
            """,
            "work");

        Assert.Equal(7, function.CreateDelegate<Func<long>>()());
    }

    [Fact]
    public void CompileModuleInitializer_UnwindsDeferAndUsingAsNativeIl()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            class Resource : Disposable {
                fun dispose(): Int {
                    print("disposed");
                    return 0;
                }
            }

            try {
                defer print("outer cleanup");
                using Resource resource = Resource() {
                    defer print("inner cleanup");
                    throw Error("FAILED", "operation failed");
                }
            }
            catch (error: Error) {
                print("caught", error.code);
            }
            """, "il-exception-cleanup.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.Invoke();

        Assert.Equal(
            $"inner cleanup{Environment.NewLine}disposed{Environment.NewLine}" +
            $"outer cleanup{Environment.NewLine}caught FAILED{Environment.NewLine}",
            output.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_ExecutesNullCoalescingThrowAsNativeIl()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            Int? available = 7;
            Int required = available ?? throw Error("VALUE_REQUIRED", "value is required");
            print(required);

            Int? missing;
            try {
                missing ?? throw Error("VALUE_REQUIRED", "value is required");
            }
            catch (error: Error) {
                print(error.code);
            }
            """, "il-coalescing-throw.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.Invoke();

        Assert.Equal($"7{Environment.NewLine}VALUE_REQUIRED{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_ExecutesOptionalAndTypedMapsAsNativeIl()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            Optional<Int> missing;
            Optional<Int> present = Optional<Int>(5);
            Map<String, Int> scores = Map<String, Int>();
            scores["frog"] = present.orElse(0);
            print(missing.hasValue, present.hasValue, present.value, scores["frog"]);
            """, "il-optional-map.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.Invoke();

        Assert.Equal($"false true 5 5{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileModuleInitializer_ExecutesStructCopiesAndStaticMembersAsNativeIl()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            struct Point {
                Int x = 0;
                fun add(value: Int): Void { this.x += value; }
            }
            class Sequence {
                static Int value = 0;
                static fun next(): Int {
                    Sequence.value += 1;
                    return Sequence.value;
                }
            }
            Point left;
            left.add(4);
            Point right = left;
            Any boxed = left;
            right.add(3);
            left.add(1);
            Point unboxed = boxed;
            print(left.x, right.x, unboxed.x, left == right, Sequence.next(), Sequence.next());
            """, "il-struct-static.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileModuleInitializer();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);

        ilCompilation.Function!.Invoke();

        Assert.Equal($"5 7 4 false 1 2{Environment.NewLine}", output.ToString());
    }

    private static FletIlCompiledFunction CompileFunction(
        string source,
        string functionName,
        FletIlCompilationOptions? options = null)
    {
        FletCompilationResult compilation = Compile(source);
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, options: options)
            .CompileFunction(functionName);

        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        return ilCompilation.Function!;
    }

    [Fact]
    public void CompileModule_MatchesVmForSourceEventEmission()
    {
        const string source = """
            event scored(points: Int);
            on scored(points) {
                print("score", points);
            }
            emit scored(7);
            """;

        StringWriter vmOutput = new();
        FletHost vmHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(vmOutput), exposeGlobally: true)
            .Build();
        FletCompilationResult vmCompilation = FletCompilation.Create(source, "event-vm.flet").Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join(Environment.NewLine, vmCompilation.Diagnostics));
        using FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);

        StringWriter ilOutput = new();
        FletHost ilHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(ilOutput), exposeGlobally: true)
            .Build();
        FletCompilationResult ilSource = FletCompilation.Create(source, "event-il.flet").Compile(ilHost);
        Assert.True(ilSource.IsSuccess, string.Join(Environment.NewLine, ilSource.Diagnostics));
        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(ilSource.Module!, ilHost).CompileModule();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        ilCompilation.Module!.Initialize();

        Assert.Equal($"score 7{Environment.NewLine}", vmOutput.ToString());
        Assert.Equal(vmOutput.ToString(), ilOutput.ToString());
    }

    /// <summary>
    /// Duration and Angle are carried by the IL as Float64 (they are Floats at run time): arithmetic, comparisons,
    /// mixed with Float, through functions, records, lists and printing, the same output as the virtual machine.
    /// </summary>
    [Fact]
    public void CompileModule_MatchesVmForDurationsAndAngles()
    {
        const string source = """
            fun halve(d: Duration): Duration { return d / 2.0; }
            fun spin(a: Angle, times: Int): Angle {
                Angle total = a;
                Int i = 1;
                while (i < times) { total = total + a; i += 1; }
                return total;
            }
            Duration elapsed = 0ms;
            Angle heading = 0deg;
            Int index = 0;
            while (index < 100) {
                elapsed = elapsed + 16ms;
                heading = heading + 3deg;
                if (elapsed >= 1s) { elapsed = elapsed - 1s; }
                if (heading >= 360deg) { heading = heading - 360deg; }
                index += 1;
            }
            print(elapsed, heading, halve(1500ms), spin(90deg, 5), 2s * 1.5, 1500ms < 2s, 1s == 1000ms);
            Duration left = 250ms;
            Angle turn = 45deg;
            List<Duration> waits = [1s, 250ms, halve(left)];
            Duration sum = 0s;
            for (w in waits) { sum = sum + w; }
            print(left, turn, sum, waits.length, left > 100ms);
            """;

        StringWriter vmOutput = new();
        FletHost vmHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(vmOutput), exposeGlobally: true)
            .Build();
        FletCompilationResult vmCompilation = FletCompilation.Create(source, "units-vm.flet").Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join(Environment.NewLine, vmCompilation.Diagnostics));
        using FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);

        StringWriter ilOutput = new();
        FletHost ilHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(ilOutput), exposeGlobally: true)
            .Build();
        FletCompilationResult ilSource = FletCompilation.Create(source, "units-il.flet").Compile(ilHost);
        Assert.True(ilSource.IsSuccess, string.Join(Environment.NewLine, ilSource.Diagnostics));
        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(ilSource.Module!, ilHost).CompileModule();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        ilCompilation.Module!.Initialize();

        Assert.NotEmpty(vmOutput.ToString());
        Assert.Equal(vmOutput.ToString(), ilOutput.ToString());
    }

    /// <summary>
    /// Slices go through one FletList.Slice on both runtimes: a list of Ints stays a list of Ints, a slice is a
    /// new list, and Python's rules (negative bounds and steps, clamping, a step as large as a long) hold on both.
    /// </summary>
    [Fact]
    public void CompileModule_MatchesVmForListSlices()
    {
        const string source = """
            List<Int> ints = [10, 11, 12, 13, 14, 15, 16, 17, 18, 19];
            print(ints[2:5], ints[:3], ints[-3:], ints[::-1], ints[8:2:-2], ints[-100:100:3], ints[5:5]);
            print(ints[100:-100:-4], ints[1::9223372036854775807], ints[8::-9223372036854775807], ints[::4]);
            List<Int> part = ints[1:4];
            part.add(99);
            part[0] = -1;
            print(part, ints.length, ints[1], part[1:][::-1]);
            List<Float> floats = [1.5, 2.5, 3.5, 4.5];
            print(floats[1:], floats[::-2], floats[3:0:-1]);
            List<String> words = ["a", "b", "c", "d", "e"];
            print(words[1:4:2], words[-2:], words[:0]);
            Int lo = -3;
            Int hi = 100;
            Int a = 7;
            Int b = 2;
            List<Int> tail = ints[lo:hi];
            tail[0] = 0;
            print(tail, ints[lo:hi], ints[a:b], ints[b:a], words[b - 1:a], floats[lo + 1:hi]);
            """;

        StringWriter vmOutput = new();
        FletHost vmHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(vmOutput), exposeGlobally: true)
            .Build();
        FletCompilationResult vmCompilation = FletCompilation.Create(source, "slices-vm.flet").Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join(Environment.NewLine, vmCompilation.Diagnostics));
        using FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);

        StringWriter ilOutput = new();
        FletHost ilHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(ilOutput), exposeGlobally: true)
            .Build();
        FletCompilationResult ilSource = FletCompilation.Create(source, "slices-il.flet").Compile(ilHost);
        Assert.True(ilSource.IsSuccess, string.Join(Environment.NewLine, ilSource.Diagnostics));
        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(ilSource.Module!, ilHost).CompileModule();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        ilCompilation.Module!.Initialize();

        Assert.Contains("[12, 13, 14] [10, 11, 12] [17, 18, 19]", vmOutput.ToString());
        Assert.Equal(vmOutput.ToString(), ilOutput.ToString());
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

    private static long NativeKernel(long iterations)
    {
        long checksum = 0;
        for (long index = 0; index < iterations; index++)
            checksum += index % 97 * 3;
        return checksum;
    }

    private sealed class MutableBoxModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("box", new Version(1, 0, 0), FletApiVersion.V1);

        public long Value { get; private set; }

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction(
                "createBox",
                0,
                0,
                static (ref FletCallContext context, ReadOnlySpan<Froglet.Runtime.FletValue> arguments) =>
                    FletCallResult.Success(Froglet.Runtime.FletValue.FromNativeObject("Box", 1)),
                false,
                true,
                new FletNativeFunctionInterface("Creates a mutable box.", "Box", []));
            module.NativeProperty(
                "Box",
                "value",
                GetValue,
                true,
                false,
                new FletNativeMemberInterface("Gets or sets the value.", FletTypeFacts.Int),
                SetValue);
        }

        private FletCallResult GetValue(
            ref FletCallContext context,
            ReadOnlySpan<Froglet.Runtime.FletValue> arguments) =>
            FletCallResult.Success(Froglet.Runtime.FletValue.FromInteger(Value));

        private FletCallResult SetValue(
            ref FletCallContext context,
            ReadOnlySpan<Froglet.Runtime.FletValue> arguments)
        {
            Value = arguments[1].AsInteger();
            return FletCallResult.Success(Froglet.Runtime.FletValue.FromInteger(Value));
        }
    }
}
