using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Syntax;
using Xunit;
using static Froglet.Tests.TypeSystemTestKit;

namespace Froglet.Tests;

/// <summary>Newtypes (phase A7): <c>type UserId = Int</c> is distinct statically and erased at runtime.</summary>
public sealed class NewtypeTests
{
    [Fact]
    public void Parse_RecognizesNewtypesAndLeavesTypeUsableAsAnIdentifier()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            type UserId = Int
            export type Names = List<String>
            var type = 1;
            type = 2;
            fun kind(type: Int): Int { return type; }
            """);

        Assert.Empty(tree.Diagnostics);
        NewtypeDeclarationSyntax newtype = Assert.IsType<NewtypeDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.Equal("UserId", newtype.Identifier.Text);
        Assert.Equal("Int", newtype.UnderlyingType.Name);
        ExportDeclarationSyntax export = Assert.IsType<ExportDeclarationSyntax>(tree.Root.Statements[1]);
        Assert.Equal("List<String>",
            Assert.IsType<NewtypeDeclarationSyntax>(export.Declaration).UnderlyingType.Name);
        Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[2]);
    }

    [Fact]
    public void Newtypes_BuildReadAndFlowThroughSignaturesOnBothBackends()
    {
        const string source = """
            type UserId = Int
            type Email = String
            type AdminId = UserId
            record Account { id: UserId, email: Email }
            fun next(id: UserId): UserId { return UserId(id.value + 1); }
            fun describe(account: Account): String {
                return account.email.value + "#" + str(account.id.value);
            }
            fun lookup(ids: List<UserId>, wanted: UserId): Bool { return ids.contains(wanted); }
            var first = UserId(41);
            UserId second = next(first);
            var admin = AdminId(second);
            UserId? missing = null;
            var account = Account(id: second, email: Email("ada@example.org"));
            Map<UserId, String> names = { };
            names.set(first, "Ada");
            print(str(second.value));
            print(describe(account));
            print(str(admin.value.value));
            print(str(lookup([first, second], UserId(42))));
            print(names.get(UserId(41), "none"));
            print(str(missing?.value ?? -1));
            print(str(first == UserId(41)));
            print(str(second));
            """;

        AssertBothBackendsPrint(source, "42\nada@example.org#42\n42\ntrue\nAda\n-1\ntrue\n42\n");
    }

    [Fact]
    public void Newtypes_AreDistinctFromTheirUnderlyingTypeAndFromEachOther()
    {
        Assert.Contains("FLET1215", CompileErrors("""
            type UserId = Int
            UserId id = 5;
            """));
        Assert.Contains("FLET1215", CompileErrors("""
            type UserId = Int
            Int raw = UserId(5);
            """));
        Assert.Contains("FLET1216", CompileErrors("""
            type UserId = Int
            type OrderId = Int
            fun ship(order: OrderId): Int { return order.value; }
            var shipped = ship(UserId(1));
            """));
        Assert.Contains("FLET1216", CompileErrors("""
            type UserId = Int
            fun square(value: Int): Int { return value * value; }
            var squared = square(UserId(3));
            """));
        Assert.Contains("FLET1224", CompileErrors("""
            type UserId = Int
            var sum = UserId(1) + UserId(2);
            """));
        Assert.Contains("FLET1215", CompileErrors("""
            type UserId = Int
            var id = UserId("five");
            """));
        Assert.Contains("FLET1234", CompileErrors("""
            type Small = UInt8
            var big = Small(300);
            """));
    }

    [Fact]
    public void Newtypes_ReportInvalidDeclarationsAndUses()
    {
        AssertOnlyError("""
            type UserId = Int
            var id = UserId(1, 2);
            """, "FLET1288");
        AssertOnlyError("""
            type UserId = Int
            var id = UserId(1);
            var text = id.toString;
            """, "FLET1288");
        AssertOnlyError("""
            type UserId = Int
            var id = UserId(1);
            id.value = 2;
            """, "FLET1288");
        Assert.Contains("FLET1288", CompileErrors("type Maybe = Int?"));
        Assert.Contains("FLET1288", CompileErrors("""
            type A = List<B>
            type B = A
            """));
        Assert.Contains("FLET1288", CompileErrors("type Int = String"));
        Assert.Contains("FLET1288", CompileErrors("""
            record UserId { value: Int }
            type UserId = Int
            """));
        Assert.Contains("FLET1270", CompileErrors("""
            type UserId = Int
            record UserId { value: Int }
            """));
        Assert.Contains("FLET1288", CompileErrors("""
            fun local(): Int {
                type Inner = Int
                return 1;
            }
            """));
        Assert.Contains("FLET1225", CompileErrors("""
            type UserId = Int
            UserId<Int> id = UserId(1);
            """));
        Assert.Contains("FLET1279", CompileErrors("""
            type UserId = Int
            fun isUser(value: Any): Bool { return value is UserId; }
            """));
    }

    [Fact]
    public void ErasedNewtypes_CheckTheUnderlyingTypeAtDynamicBoundariesLikeTheUnderlyingType()
    {
        // A dynamic value reaching a UserId parameter is checked against Int, exactly as it would be against an
        // Int parameter: the newtype program and the plain one fail the same way on each backend.
        (string? vmCode, string ilFailure) newtype = RunRefused("""
            type UserId = Int
            fun take(id: UserId): Int { return id.value; }
            fun pick(): Any { return "not an id"; }
            var broken = take(pick());
            """);
        (string? vmCode, string ilFailure) plain = RunRefused("""
            fun take(id: Int): Int { return id; }
            fun pick(): Any { return "not an id"; }
            var broken = take(pick());
            """);

        Assert.Equal("FLET2005", newtype.vmCode);
        Assert.Equal(plain.vmCode, newtype.vmCode);
        Assert.Equal(plain.ilFailure, newtype.ilFailure);
    }

    private static (string? VmCode, string IlFailure) RunRefused(string source)
    {
        FletCompilationResult compilation = Compile(source);
        FletHost host = CreateHost(TextWriter.Null);
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult vmResult = vm.Execute();
        Assert.False(vmResult.IsSuccess);

        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule ilModule = il.Module!;
        Exception failure = Assert.ThrowsAny<Exception>(() => ilModule.Initialize());
        return (vmResult.Error?.Code, (failure.InnerException ?? failure).Message);
    }

    [Fact]
    public void Newtypes_CostNothingForTheCBackend()
    {
        // Building and reading a newtype emit no instruction of their own, so a kernel over a newtype of Int
        // is the kernel over Int.
        FletCompilationResult compilation = Compile("""
            type Count = Int
            fun kernel(iterations: Int): Int {
                var total = Count(iterations);
                var step = Count(total.value * 2);
                return step.value + total.value;
            }
            var unused = kernel(1);
            """);
        FletCCompilationResult emitted = new FletCCompiler(compilation.Module!).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
    }

    [Fact]
    public void Newtypes_CrossModuleBoundaries()
    {
        using TemporaryProject project = new();
        string entry = project.Write("main.flet", """
            include lib.ids as ids;
            import lib.ids.{ UserId, describe };

            var id = UserId(7);
            ids.UserId same = id;
            print(describe(same));
            print(str(ids.UserId(8).value + id.value));
            """);
        project.Write("lib/ids.flet", """
            export type UserId = Int
            export fun describe(id: UserId): String { return "user " + str(id.value); }
            """);

        AssertBothBackendsPrint(File.ReadAllText(entry), "user 7\n15\n", entry);
    }
}
