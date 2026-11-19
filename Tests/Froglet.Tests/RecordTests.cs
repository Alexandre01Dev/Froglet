using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class RecordTests
{
    private static readonly FletHost Host = new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();

    [Fact]
    public void Parse_RecordDeclarationsAndCopyWithUpdates()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            record Person { name: String, age: Int }
            var person = Person(name: "Ada", age: 37);
            var next = person with { age: 38, name: "Ada Lovelace" };
            """);

        Assert.Empty(tree.Diagnostics);
        RecordDeclarationSyntax record = Assert.IsType<RecordDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.Equal(SyntaxKind.RecordKeyword, record.RecordKeyword.Kind);
        RecordWithExpressionSyntax withExpression = Assert.IsType<RecordWithExpressionSyntax>(
            Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[2]).Initializer);
        Assert.Equal(SyntaxKind.WithKeyword, withExpression.WithKeyword.Kind);
        Assert.Equal(2, withExpression.Updates.Count);
    }

    [Fact]
    public void Parse_PreservesRecordAndWithAsContextualIdentifiers()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            fun record(value: Int): Int { return value; }
            var with = 1;
            """);

        Assert.Empty(tree.Diagnostics);
        Assert.IsType<FunctionDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[1]);
    }

    [Fact]
    public void Execute_RecordsAreStructuralImmutableAndFlowThroughFunctionsResultsAndCollections()
    {
        using FletVirtualMachine vm = Start(Compile("""
            struct Point {
                Int x = 0;
                fun set(x: Int): Void { this.x = x; }
            }
            record Person { name: String, age: Int }
            record Envelope { tags: List }
            record Holder { point: Point }
            enum Selection { Person(Person), None }
            enum Direction { North, South }
            record Compass { heading: Direction }

            fun identity(value: Person): Person { return value; }
            fun rename(value: Person): Person {
                return value with { name: "Ada Lovelace" };
            }
            fun describe(result: Result<Person, String>): String {
                return match (result) {
                    Ok(person) => person.name,
                    Err(_) => "error"
                };
            }
            fun describeSelection(selection: Selection): String {
                return match (selection) {
                    Selection.Person(person) => person.name,
                    Selection.None => "none"
                };
            }

            Person original = Person(age: 37, name: "Ada");
            var compass = Compass(heading: .North);
            var turned = compass with { heading: .South };
            var headingName = match (turned.heading) {
                Direction.North => "north",
                Direction.South => "south"
            };
            var inferred = Person(name: "Ada", age: 37);
            var renamed = rename(identity(original));
            var updated = original with { age: 38 };
            var emptyUpdate = original with {};
            var matched = match (true) { true => original, false => updated };
            var matchAge = matched.age;
            var people: List<Person> = [original, updated, renamed];
            var listName = people[0].name;
            Result<Person, String> result = Ok(original);
            var resultName = describe(result);
            var enumName = describeSelection(Selection.Person(original));
            Map lookup = {(original): "found"};
            var mapValue = lookup[Person(name: "Ada", age: 37)];
            var same = original == inferred;
            var emptyUpdateEqual = original == emptyUpdate;
            var different = original != updated;

            var tags = [1];
            var envelope = Envelope(tags: tags);
            envelope.tags.add(2);
            var shallowMutation = envelope.tags[1];

            var point = Point();
            point.x = 1;
            var holder = Holder(point: point);
            point.x = 2;
            var beforeExtractMutation = holder.point.x;
            var extractedPoint = holder.point;
            extractedPoint.x = 3;
            var afterExtractMutation = holder.point.x;
            """));

        AssertGlobal(vm, "listName", FletValue.FromString("Ada"));
        AssertGlobal(vm, "matchAge", FletValue.FromInteger(37));
        AssertGlobal(vm, "headingName", FletValue.FromString("south"));
        AssertGlobal(vm, "resultName", FletValue.FromString("Ada"));
        AssertGlobal(vm, "enumName", FletValue.FromString("Ada"));
        AssertGlobal(vm, "mapValue", FletValue.FromString("found"));
        AssertGlobal(vm, "same", FletValue.True);
        AssertGlobal(vm, "emptyUpdateEqual", FletValue.True);
        AssertGlobal(vm, "different", FletValue.True);
        AssertGlobal(vm, "shallowMutation", FletValue.FromInteger(2));
        AssertGlobal(vm, "beforeExtractMutation", FletValue.FromInteger(1));
        AssertGlobal(vm, "afterExtractMutation", FletValue.FromInteger(1));
        Assert.True(vm.TryGetGlobal("original", out FletValue original));
        Assert.True(vm.TryGetGlobal("inferred", out FletValue inferred));
        Assert.True(vm.TryGetGlobal("updated", out FletValue updated));
        Assert.True(vm.TryGetGlobal("renamed", out FletValue renamed));
        Assert.Equal("Person(Ada, 37)", original.ToDisplayString());
        Assert.Equal(original, inferred);
        Assert.Equal(original.GetHashCode(), inferred.GetHashCode());
        Assert.Equal("Person(Ada, 38)", updated.ToDisplayString());
        Assert.Equal("Person(Ada Lovelace, 37)", renamed.ToDisplayString());
    }

    [Fact]
    public void Execute_ConstructorAndWithExpressionsEvaluateOnceInSourceOrder()
    {
        using FletVirtualMachine vm = Start(Compile("""
            record Pair { first: Int, second: Int }
            var trace = 0;
            fun mark(value: Int): Int {
                trace = trace * 10 + value;
                return value;
            }
            fun create(): Pair {
                trace = trace * 10 + 7;
                return Pair(second: mark(2), first: mark(1));
            }
            var original = create();
            var constructionTrace = trace;
            trace = 0;
            fun subject(): Pair {
                trace = trace * 10 + 3;
                return original;
            }
            var updated = subject() with { second: mark(4), first: mark(5) };
            var updateTrace = trace;
            """));

        AssertGlobal(vm, "constructionTrace", FletValue.FromInteger(721));
        AssertGlobal(vm, "updateTrace", FletValue.FromInteger(345));
        Assert.True(vm.TryGetGlobal("original", out FletValue original));
        Assert.True(vm.TryGetGlobal("updated", out FletValue updated));
        Assert.Equal("Pair(1, 2)", original.ToDisplayString());
        Assert.Equal("Pair(5, 4)", updated.ToDisplayString());
    }

    [Fact]
    public void Execute_DeepNestedRecordEqualityAndHashingAreStackSafe()
    {
        using FletVirtualMachine vm = Start(Compile("""
            record Chain { child: Chain? }
            var left: Chain? = null;
            var right: Chain? = null;
            for (index in 0..300) {
                left = Chain(child: left);
                right = Chain(child: right);
            }
            var equal = left == right;
            """));

        AssertGlobal(vm, "equal", FletValue.True);
        Assert.True(vm.TryGetGlobal("left", out FletValue left));
        Assert.True(vm.TryGetGlobal("right", out FletValue right));
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
        Assert.Contains("<depth-limit>", left.ToDisplayString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("record Person { name: String }\nrecord Person { age: Int }", "FLET1270")]
    [InlineData("record Person { name: String }\nvar p = Person(unknown: \"Ada\");", "FLET1271")]
    [InlineData("record Person { name: String }\nvar p = Person(name: \"Ada\", name: \"Grace\");", "FLET1272")]
    [InlineData("record Person { name: String }\nvar p = Person(name: 3);", "FLET1275")]
    [InlineData("record Person { name: String, age: Int }\nvar p = Person(name: \"Ada\");", "FLET1276")]
    [InlineData("record Person { name: String }\nvar p = Person(\"Ada\");", "FLET1276")]
    [InlineData("record Person { age: Int }\nvar p = Person(age: 1);\nvar q = p with { age: \"bad\" };", "FLET1275")]
    [InlineData("record Person { name: String }\n" +
                "var p = Person(name: \"Ada\");\nvar q = p with { other: 1 };", "FLET1271")]
    [InlineData("record Person { name: String }\n" +
                "var p = Person(name: \"Ada\");\nvar q = p with { name: \"A\", name: \"B\" };", "FLET1272")]
    [InlineData("var q = 1 with { value: 2 };", "FLET1273")]
    public void Compile_ReportsRecordDiagnostics(string source, string code)
    {
        FletCompilationResult result = FletCompilation.Create(source).Compile(Host);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
        Assert.Null(result.Module);
    }

    [Fact]
    public void Compile_RecordFieldMutationAndRefAreRejected()
    {
        FletCompilationResult assignment = FletCompilation.Create("""
            record Person { name: String }
            var person = Person(name: "Ada");
            person.name = "Grace";
            """).Compile(Host);
        Assert.Contains(assignment.Diagnostics, diagnostic => diagnostic.Code == "FLET1274");
        Assert.Null(assignment.Module);

        FletCompilationResult reference = FletCompilation.Create("""
            record Person { name: String }
            fun mutate(ref value: String): Void { value = "Grace"; }
            var person = Person(name: "Ada");
            mutate(ref person.name);
            """).Compile(Host);
        Assert.Contains(reference.Diagnostics, diagnostic => diagnostic.Code == "FLET1274");
        Assert.Null(reference.Module);
    }

    [Fact]
    public void Il_UsesExplicitRecordFallbackAndVmRemainsExecutable()
    {
        FletCompilationResult compilation = Compile("""
            record Person { name: String, age: Int }
            var ada = Person(name: "Ada", age: 37);
            fun birthday(person: Person): Person { return person with { age: person.age + 1 }; }
            """);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("birthday");
        Assert.False(il.IsSuccess);
        Assert.Equal(FletIlFallbackCode.RecordUnsupported, il.Reason?.Code);

        using FletVirtualMachine vm = Start(compilation);
        Assert.True(vm.TryGetGlobal("ada", out FletValue ada));
        FletExecutionResult result = vm.InvokeFunction("birthday", [ada]);
        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal("Person(Ada, 38)", result.Value.ToDisplayString());
    }

    private static FletCompilationResult Compile(string source)
    {
        FletCompilationResult result = FletCompilation.Create(source).Compile(Host);
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
        return result;
    }

    private static FletVirtualMachine Start(FletCompilationResult compilation)
    {
        FletVirtualMachine vm = new(compilation.Module!, Host);
        FletExecutionResult result = vm.Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return vm;
    }

    private static void AssertGlobal(FletVirtualMachine vm, string name, FletValue expected)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue actual), $"Global '{name}' was not found.");
        Assert.Equal(expected, actual);
    }
}
