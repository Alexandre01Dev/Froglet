using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The host's native-object registry keeps every registered CLR object alive. A host that creates objects per
/// frame or per request has to be able to drop them, and a dropped handle must never come back for another object.
/// </summary>
public sealed class NativeObjectReleaseTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ObjectsReleasedByAScript_DoNotAccumulateInTheHost(bool useIl)
    {
        const string source = """
            Int total = 0;
            Int released = 0;
            for (i in 0..1000) {
                Ball ball = makeBall(i);
                total += ball.size;
                if (popBall(ball)) {
                    released += 1;
                }
            }
            print(total, released);
            """;
        BallModule balls = new();
        StringWriter output = new();
        FletHost host = CreateHost(balls, output);

        Run(source, host, useIl);

        Assert.Equal($"499500 1000{Environment.NewLine}", output.ToString());
        Assert.Equal(1000, balls.Created.Count);
        Assert.Equal(0, host.NativeObjectCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReleasedHandle_IsNeverIssuedAgain(bool useIl)
    {
        // Handles used to be "count + 1": once the first ball is released, the second would have received the
        // first one's handle and the stale value would have read the second ball's size.
        const string source = """
            Ball first = makeBall(1);
            print(popBall(first), popBall(first));
            Ball second = makeBall(2);
            print(second.size);
            print(first.size);
            """;
        StringWriter output = new();
        FletHost host = CreateHost(new BallModule(), output);

        Exception failure = Assert.ThrowsAny<Exception>(() => Run(source, host, useIl));

        Assert.Contains("is not registered for type 'Ball'", failure.Message);
        Assert.Equal($"true false{Environment.NewLine}2{Environment.NewLine}", output.ToString());
        Assert.Equal(1, host.NativeObjectCount);
    }

    [Fact]
    public void TheHost_CanReleaseAnObjectItDestroyed_AndRegisteringItAgainGivesANewHandle()
    {
        const string source = """
            Ball ball = makeBall(5);
            Ball same = makeBall(0);
            """;
        BallModule balls = new();
        FletHost host = CreateHost(balls, TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("ball", out FletValue ball));
        Assert.Equal(2, host.NativeObjectCount);

        Assert.True(host.ReleaseNativeObject(balls.Created[0]));
        Assert.False(host.ReleaseNativeObject(balls.Created[0]));
        Assert.False(host.ReleaseNativeObject(ball));
        Assert.False(host.ReleaseNativeObject(FletValue.FromInteger(1)));
        Assert.Equal(1, host.NativeObjectCount);

        Assert.True(vm.TryGetGlobal("same", out FletValue same));
        Assert.True(host.ReleaseNativeObject(same));
        Assert.Equal(0, host.NativeObjectCount);
    }

    private static void Run(string source, FletHost host, bool useIl)
    {
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        if (useIl)
        {
            FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
            Assert.True(il.IsSuccess, il.FailureReason);
            using FletIlCompiledModule module = il.Module!;
            try
            {
                module.Initialize();
            }
            catch (System.Reflection.TargetInvocationException exception) when (exception.InnerException is not null)
            {
                throw exception.InnerException;
            }
            return;
        }

        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();
        if (!execution.IsSuccess)
            throw new InvalidOperationException(execution.Error?.ToString());
    }

    private static FletHost CreateHost(BallModule balls, TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddModule(balls, exposeGlobally: true)
        .Build();

    private sealed class BallModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("balls", new Version(1, 0, 0), FletApiVersion.V1);

        public List<Ball> Created { get; } = [];

        public void Register(FletModuleBuilder module)
        {
            module.NativeObjectType<Ball>("Ball", "A ball the host creates.");
            module.NativeFunction("makeBall", 1, 1, MakeBall,
                functionInterface: new FletNativeFunctionInterface(
                    "Creates a ball.",
                    "Ball",
                    [new FletNativeParameterInfo("size", FletTypeFacts.Int)]));
            module.NativeFunction("popBall", 1, 1, PopBall,
                functionInterface: new FletNativeFunctionInterface(
                    "Releases a ball and returns whether it was still registered.",
                    FletTypeFacts.Bool,
                    [new FletNativeParameterInfo("ball", "Ball")]));
            module.NativeProperty("Ball", "size", Size,
                memberInterface: new FletNativeMemberInterface("The ball's size.", FletTypeFacts.Int));
        }

        private FletCallResult MakeBall(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
        {
            Ball ball = new(arguments[0].AsInteger());
            Created.Add(ball);
            return FletCallResult.Success(context.RegisterNativeObject("Ball", ball));
        }

        private static FletCallResult PopBall(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromBoolean(context.ReleaseNativeObject(arguments[0])));

        private static FletCallResult Size(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromInteger(
                context.ResolveNativeObject<Ball>("Ball", arguments[0]).Size));
    }

    private sealed class Ball(long size)
    {
        public long Size { get; } = size;
    }
}
