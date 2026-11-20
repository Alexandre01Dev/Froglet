using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The runtime contract of a record field, exercised through the language for each shape the contract
/// resolver recognises. Written as a truth table rather than against an implementation: a resolved contract
/// that accepted one value more than the full check would be the worst kind of regression, silent and
/// type-unsafe.
/// </summary>
public sealed class RuntimeTypeContractTests
{
    private static readonly FletHost Host = new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();

    [Theory]
    // Int accepts an integer; a string and a non-integral float do not fit it.
    [InlineData("Int", "1", true)]
    [InlineData("Int", "\"x\"", false)]
    [InlineData("Int", "1.5", false)]
    // Nullable Int still rejects the wrong type when a value is present.
    [InlineData("Int?", "1", true)]
    [InlineData("Int?", "\"x\"", false)]
    // Float, String and Bool each keep to their own kind.
    [InlineData("Float", "1.5", true)]
    [InlineData("Float", "\"x\"", false)]
    [InlineData("String", "\"x\"", true)]
    [InlineData("String", "1", false)]
    [InlineData("Bool", "true", true)]
    [InlineData("Bool", "1", false)]
    // Any takes any value that is present.
    [InlineData("Any", "1", true)]
    [InlineData("Any", "\"x\"", true)]
    [InlineData("Any", "true", true)]
    // A Length is its own kind and a bare number is not one.
    [InlineData("Length", "4px", true)]
    [InlineData("Length", "4", false)]
    [InlineData("Length", "\"4px\"", false)]
    public void ARecordFieldAcceptsExactlyWhatItsTypeAllows(string fieldType, string candidate, bool accepted)
    {
        // The candidate reaches the field through an `Any` local, which the checker cannot narrow, so the
        // contract really is answered at runtime. Asserted rather than assumed: were compilation to start
        // refusing one of these shapes, the test would say so instead of passing without reaching a backend.
        string source = $$"""
            record Holder { value: {{fieldType}} }
            Any candidate = {{candidate}};
            var built = Holder(value: candidate);
            """;

        FletCompilationResult compilation = FletCompilation.Create(source).Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));

        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, Host).Execute();
        if (accepted)
        {
            Assert.True(execution.IsSuccess, execution.Error?.ToString());
            return;
        }

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2005", execution.Error?.Code);
    }

    [Fact]
    public void ANullableValueCannotReachATypedFieldAtAll()
    {
        // Worth pinning, because it says where the runtime null handling of a contract actually matters: it
        // is unreachable from a Froglet program through a record field. The checker refuses the assignment
        // outright, so the runtime rule is a defence rather than a path a program can take. Anyone later
        // finding the null branch of a resolved contract "untested" should read this instead of removing it.
        const string source = """
            record Holder { value: Int }
            Any? candidate = null;
            var built = Holder(value: candidate);
            """;

        FletCompilationResult compilation = FletCompilation.Create(source).Compile(Host);
        Assert.False(compilation.IsSuccess);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1275");
    }

    [Fact]
    public void ARecordFieldTypedByAnotherRecordComparesDefinitionsNotShapes()
    {
        // A resolved record contract compares definitions by reference. Two records with identical fields
        // must still be told apart, which is the property the record identity work rests on.
        const string accepted = """
            record Point { x: Int }
            record Other { x: Int }
            record Holder { value: Point }
            Any candidate = Point(x: 1);
            var built = Holder(value: candidate);
            print(str(built.value.x));
            """;

        FletCompilationResult first = FletCompilation.Create(accepted).Compile(Host);
        Assert.True(first.IsSuccess, string.Join("\n", first.Diagnostics));
        Assert.True(new FletVirtualMachine(first.Module!, Host).Execute().IsSuccess);

        const string refused = """
            record Point { x: Int }
            record Other { x: Int }
            record Holder { value: Point }
            Any candidate = Other(x: 1);
            var built = Holder(value: candidate);
            """;

        FletCompilationResult second = FletCompilation.Create(refused).Compile(Host);
        Assert.True(second.IsSuccess, string.Join("\n", second.Diagnostics));
        FletExecutionResult execution = new FletVirtualMachine(second.Module!, Host).Execute();
        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2005", execution.Error?.Code);
    }

    [Fact]
    public void AContractTheResolverDoesNotRecogniseStillAnswersCorrectly()
    {
        // Result is deliberately left to the full check rather than resolved, so this keeps that path
        // exercised: narrowing the resolver later cannot quietly take the fallback with it.
        const string accepted = """
            record Holder { value: Result<Int, String> }
            Any candidate = Ok(1);
            var built = Holder(value: candidate);
            print(str(built.value));
            """;

        FletCompilationResult first = FletCompilation.Create(accepted).Compile(Host);
        Assert.True(first.IsSuccess, string.Join("\n", first.Diagnostics));
        Assert.True(new FletVirtualMachine(first.Module!, Host).Execute().IsSuccess);

        const string refused = """
            record Holder { value: Result<Int, String> }
            Any candidate = "not a result";
            var built = Holder(value: candidate);
            """;

        FletCompilationResult second = FletCompilation.Create(refused).Compile(Host);
        Assert.True(second.IsSuccess, string.Join("\n", second.Diagnostics));
        FletExecutionResult execution = new FletVirtualMachine(second.Module!, Host).Execute();
        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2005", execution.Error?.Code);
    }
}
