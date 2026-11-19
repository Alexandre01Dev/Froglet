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
    public void Il_LowersRecordOperationsAndAgreesWithTheVm()
    {
        // Construction, field read and copy-with, all inside the module initializer so that no function
        // signature mentions a record: those still fall back, and this test is about the four opcodes.
        const string source = """
            record Person { name: String, age: Int }
            var ada = Person(name: "Ada", age: 36);
            var older = ada with { age: 37 };
            var renamed = older with { name: "Ada Lovelace" };
            print(ada.name);
            print(str(ada.age));
            print(renamed.name);
            print(str(renamed.age));
            print(str(ada == older));
            print(str(ada == Person(name: "Ada", age: 36)));
            """;

        StringWriter vmOutput = new();
        FletHost vmHost = CreateHost(vmOutput);
        FletCompilationResult vmCompilation = FletCompilation.Create(source).Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join("\n", vmCompilation.Diagnostics));
        FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);

        StringWriter ilOutput = new();
        FletHost ilHost = CreateHost(ilOutput);
        FletCompilationResult ilCompilation = FletCompilation.Create(source).Compile(ilHost);
        Assert.True(ilCompilation.IsSuccess, string.Join("\n", ilCompilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(ilCompilation.Module!, ilHost).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule ilModule = il.Module!;
        ilModule.Initialize();

        Assert.Equal(
            "Ada\n36\nAda Lovelace\n37\nfalse\ntrue\n",
            vmOutput.ToString().ReplaceLineEndings("\n"));
        Assert.Equal(
            vmOutput.ToString().ReplaceLineEndings("\n"),
            ilOutput.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Il_RefusesARecordFieldValueTheCheckerCannotProveLikeTheVm()
    {
        // A value taken out of a List is dynamic, so the checker cannot prove the field's type and both
        // backends have to check it when the record is built. They must refuse the same program: the
        // helper reuses the virtual machine's own assignability rule rather than a second copy of it.
        const string source = """
            record Person { age: Int }
            fun pick(flag: Bool) {
                if (flag) {
                    return "old";
                }
                return 1;
            }
            var built = Person(age: pick(true));
            """;

        FletCompilationResult compilation = FletCompilation.Create(source).Compile(Host);
        // Asserted rather than tolerated: if the checker ever refuses this statically, this test must fail
        // loudly instead of quietly passing without exercising either backend.
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));

        FletVirtualMachine vm = new(compilation.Module!, Host);
        FletExecutionResult vmResult = vm.Execute();
        Assert.False(vmResult.IsSuccess);
        Assert.Equal("FLET2005", vmResult.Error?.Code);

        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule ilModule = il.Module!;
        Exception failure = Assert.ThrowsAny<Exception>(() => ilModule.Initialize());
        Assert.Contains("FLET2005", failure.ToString(), StringComparison.Ordinal);
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true).Build();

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
    public void RuntimeRecordIdentity_IsSharedByVmInstancesOfTheSameCompiledModule()
    {
        const string source = """
            record Person { name: String }
            var person = Person(name: "Ada");
            fun read(value: Person): String { return value.name; }
            fun identity(value: Person): Person { return value; }
            """;
        FletCompilationResult compilation = Compile(source);
        using FletVirtualMachine firstVm = Start(compilation);
        using FletVirtualMachine secondVm = Start(compilation);
        Assert.True(firstVm.TryGetGlobal("person", out FletValue person));

        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("read");
        Assert.False(il.IsSuccess);
        Assert.Equal(FletIlFallbackCode.RecordUnsupported, il.Reason?.Code);

        FletExecutionResult result = secondVm.InvokeFunction("read", [person]);
        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal(FletValue.FromString("Ada"), result.Value);
        FletExecutionResult returned = secondVm.InvokeFunction("identity", [person]);
        Assert.True(returned.IsSuccess, returned.Error?.ToString());
        Assert.Equal(person, returned.Value);
    }

    [Fact]
    public void RuntimeRecordIdentity_IsDifferentForIndependentCompilations()
    {
        const string source = """
            record Person { name: String }
            var person = Person(name: "Ada");
            fun read(value: Person): String { return value.name; }
            fun returnAsPerson(value: Any): Person { return value; }
            export class Holder {
                Person? value;
            }
            export Holder holder = Holder();
            fun wrap(value: Any): Result<Any, String> { return Ok(value); }
            fun readResult(value: Result<Person, String>): String {
                return match (value) { Ok(person) => person.name, Err(message) => message };
            }
            """;
        FletCompilationResult firstCompilation = Compile(source);
        FletCompilationResult secondCompilation = Compile(source);
        using FletVirtualMachine firstVm = Start(firstCompilation);
        using FletVirtualMachine secondVm = Start(secondCompilation);
        Assert.True(firstVm.TryGetGlobal("person", out FletValue foreignPerson));

        FletExecutionResult argumentResult = secondVm.InvokeFunction("read", [foreignPerson]);
        Assert.False(argumentResult.IsSuccess);
        Assert.Equal("FLET2005", argumentResult.Error?.Code);
        Assert.DoesNotContain('\u001F', argumentResult.Error!.Message);
        FletFieldHandle field = secondVm.GetExportedObject("holder").GetField("value");
        ArgumentException fieldError = Assert.Throws<ArgumentException>(() => field.SetValue(foreignPerson));
        Assert.DoesNotContain('\u001F', fieldError.Message);
        Assert.True(secondVm.TryGetGlobal("person", out FletValue localPerson));
        field.SetValue(localPerson);
        Assert.Equal(localPerson, field.GetValue());

        FletExecutionResult returnResult = secondVm.InvokeFunction("returnAsPerson", [foreignPerson]);
        Assert.False(returnResult.IsSuccess);
        Assert.Equal("FLET2006", returnResult.Error?.Code);
        Assert.DoesNotContain('\u001F', returnResult.Error!.Message);

        FletExecutionResult wrapped = firstVm.InvokeFunction("wrap", [foreignPerson]);
        Assert.True(wrapped.IsSuccess, wrapped.Error?.ToString());
        FletExecutionResult resultArgument = secondVm.InvokeFunction("readResult", [wrapped.Value]);
        Assert.False(resultArgument.IsSuccess);
        Assert.Equal("FLET2005", resultArgument.Error?.Code);
        Assert.DoesNotContain('\u001F', resultArgument.Error!.Message);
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
    public void Execute_DisplayBudgetBoundsSharedDagAndRendersReachableCycles()
    {
        using FletVirtualMachine vm = Start(Compile("""
            record Tree { left: Tree?, right: Tree? }
            record Loop { links: List }
            struct TreeWrapper { Tree? tree; }
            class SelfText {
                fun toString(): String { return str(this); }
            }
            var tree = Tree(left: null, right: null);
            for (index in 0..15) {
                tree = Tree(left: tree, right: tree);
            }
            var dagText = str(tree);
            var wrapper = TreeWrapper();
            wrapper.tree = tree;
            var wrappedDagText = str(wrapper);
            var selfText = SelfText();
            var selfDisplay = str(selfText);
            var links = [];
            var loop = Loop(links: links);
            links.add(loop);
            var cycleText = str(loop);
            var many = [];
            for (index in 0..5000) { many.add(1); }
            var wideText = str(many);
            """));

        Assert.True(vm.TryGetGlobal("dagText", out FletValue dagText));
        Assert.True(dagText.AsString().Length <= 16_384);
        Assert.Contains("<output-limit>", dagText.AsString(), StringComparison.Ordinal);
        Assert.True(vm.TryGetGlobal("wrappedDagText", out FletValue wrappedDagText));
        Assert.True(wrappedDagText.AsString().Length <= 16_384);
        Assert.Contains("<output-limit>", wrappedDagText.AsString(), StringComparison.Ordinal);
        Assert.True(vm.TryGetGlobal("selfDisplay", out FletValue selfDisplay));
        Assert.Equal("<cycle>", selfDisplay.AsString());
        Assert.True(vm.TryGetGlobal("cycleText", out FletValue cycleText));
        Assert.Contains("<cycle>", cycleText.AsString(), StringComparison.Ordinal);
        Assert.True(vm.TryGetGlobal("wideText", out FletValue wideText));
        Assert.True(wideText.AsString().Length <= 16_384);
        Assert.Contains("<output-limit>", wideText.AsString(), StringComparison.Ordinal);
        string huge = new('x', 20_000);
        string displayed = FletValue.FromString(huge).ToDisplayString();
        Assert.True(displayed.Length <= 16_384);
        Assert.EndsWith("<output-limit>", displayed, StringComparison.Ordinal);
    }

    [Fact]
    public void Execute_RecordsReachableThroughMutableContainersKeepConsistentEqualityAndHashing()
    {
        using FletVirtualMachine vm = Start(Compile("""
            record Loop { links: List, tag: Int }
            var links = [];
            var loop = Loop(links: links, tag: 1);
            links.add(loop);
            var otherLinks = [];
            var otherLoop = Loop(links: otherLinks, tag: 1);
            otherLinks.add(otherLoop);
            var shared = Loop(links: links, tag: 1);
            var flat = Loop(links: [], tag: 2);
            var sameFlat = Loop(links: [], tag: 2);
            """));

        Assert.True(vm.TryGetGlobal("loop", out FletValue loop));
        Assert.True(vm.TryGetGlobal("otherLoop", out FletValue otherLoop));
        Assert.True(vm.TryGetGlobal("shared", out FletValue shared));
        Assert.True(vm.TryGetGlobal("flat", out FletValue flat));
        Assert.True(vm.TryGetGlobal("sameFlat", out FletValue sameFlat));

        // Record/enum traversal never crosses a List or Map, so a record reachable from its own list
        // field is not a structural cycle: equality and hashing terminate instead of recursing.
        Assert.True(loop.Equals(loop));
        Assert.Equal(loop.GetHashCode(), loop.GetHashCode());
        // List fields carry reference identity, so two separately built loops stay distinct values.
        Assert.False(loop.Equals(otherLoop));
        // The same list instance in two records makes them equal, and the hash must follow.
        Assert.True(loop.Equals(shared));
        Assert.Equal(loop.GetHashCode(), shared.GetHashCode());
        Assert.False(flat.Equals(sameFlat));

        FletValue[] values = [loop, otherLoop, shared, flat, sameFlat];
        foreach (FletValue left in values)
        {
            foreach (FletValue right in values)
            {
                if (left.Equals(right))
                    Assert.Equal(left.GetHashCode(), right.GetHashCode());
            }
        }

        Dictionary<FletValue, int> keyed = [];
        for (int index = 0; index < values.Length; index++)
            keyed[values[index]] = index;
        Assert.Equal(4, keyed.Count);
        Assert.Equal(2, keyed[loop]);
        Assert.Contains("<cycle>", loop.ToDisplayString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Execute_DisplayBudgetIsThreadSafeAndIndependentBetweenTopLevelCalls()
    {
        FletValue value = FletValue.FromString(new string('x', 20_000));
        string?[] displays = new string?[8];
        Parallel.For(0, displays.Length, index => displays[index] = value.ToDisplayString());
        Assert.All(displays, display =>
        {
            Assert.NotNull(display);
            Assert.True(display.Length <= 16_384);
            Assert.EndsWith("<output-limit>", display, StringComparison.Ordinal);
        });
        Assert.Equal("ok", FletValue.FromString("ok").ToDisplayString());
    }

    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    public void Execute_RuntimeRecordIdentitySurvivesDeepGenericTypeNesting(int nesting)
    {
        string resultType = "Person";
        string value = "Person(name: \"Ada\")";
        for (int depth = 0; depth < nesting; depth++)
        {
            resultType = $"Result<{resultType}, String>";
            value = $"Ok({value})";
        }
        FletCompilationResult compilation = Compile($"record Person {{ name: String }}\n" +
            $"{resultType} nested = {value};\n" +
            $"fun accept(value: {resultType}): Int {{ return 1; }}");
        using FletVirtualMachine firstVm = Start(compilation);
        using FletVirtualMachine sameModuleVm = Start(compilation);
        Assert.True(firstVm.TryGetGlobal("nested", out FletValue nested));
        Assert.True(sameModuleVm.InvokeFunction("accept", [nested]).IsSuccess);
        using FletVirtualMachine otherCompilation = Start(Compile($"record Person {{ name: String }}\n" +
            $"{resultType} nested = {value};\n" +
            $"fun accept(value: {resultType}): Int {{ return 1; }}"));
        FletExecutionResult rejected = otherCompilation.InvokeFunction("accept", [nested]);
        Assert.False(rejected.IsSuccess);
        Assert.Equal("FLET2005", rejected.Error?.Code);
        Assert.DoesNotContain('\u001F', rejected.Error!.Message);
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
        Assert.Contains("<output-limit>", left.ToDisplayString(), StringComparison.Ordinal);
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
