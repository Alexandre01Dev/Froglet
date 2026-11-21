using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Syntax;
using Xunit;
using static Froglet.Tests.TypeSystemTestKit;

namespace Froglet.Tests;

/// <summary>Simple generics for functions, records and enums (phase A7): parsed, checked, erased.</summary>
public sealed class GenericTests
{
    [Fact]
    public void Parse_KeepsTypeParameterListsOnFunctionsRecordsAndEnums()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            fun first<T>(items: List<T>): T? { return null; }
            record Pair<A, B> { first: A, second: B }
            enum Tree<T> { Leaf(T), Node(Tree<T>, Tree<T>), Empty }
            """);

        Assert.Empty(tree.Diagnostics);
        FunctionDeclarationSyntax function = Assert.IsType<FunctionDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.Equal(["T"], function.TypeParameters!.Names);
        RecordDeclarationSyntax record = Assert.IsType<RecordDeclarationSyntax>(tree.Root.Statements[1]);
        Assert.Equal(["A", "B"], record.TypeParameters!.Names);
        EnumDeclarationSyntax enumDeclaration = Assert.IsType<EnumDeclarationSyntax>(tree.Root.Statements[2]);
        Assert.Equal(["T"], enumDeclaration.TypeParameters!.Names);
        Assert.Contains(record.TypeParameters, record.DescendantsAndSelf());
    }

    [Fact]
    public void GenericFunctions_InferTheirTypeArgumentsAndAgreeOnBothBackends()
    {
        const string source = """
            fun first<T>(items: List<T>): T? {
                if (items.length == 0) {
                    return null;
                }
                return items[0];
            }
            fun identity<T>(value: T): T { return value; }
            fun orElse<T>(value: T?, fallback: T): T {
                if (value != null) {
                    return value;
                }
                return fallback;
            }
            fun apply<T, U>(items: List<T>, transform: fun(T): U): List<U> {
                var result = List<U>();
                for (item in items) {
                    result.add(transform(item));
                }
                return result;
            }
            Int? head = first([3, 4, 5]);
            String? none = first(List<String>());
            Int total = orElse(head, 0) + identity(10);
            String label = orElse(none, "empty");
            List<String> labels = apply([1, 2, 3], fun(x: Int): String => "n" + str(x));
            print(str(head ?? -1));
            print(str(total));
            print(label);
            print(str(labels));
            print(str(first<Float>([1.5, 2.5]) ?? 0.0));
            """;

        AssertBothBackendsPrint(source, "3\n13\nempty\n[n1, n2, n3]\n1.5\n");
    }

    [Fact]
    public void GenericRecords_InferExplicitAndContextualArgumentsAndAgreeOnBothBackends()
    {
        const string source = """
            record Pair<A, B> { first: A, second: B }
            fun swap<A, B>(pair: Pair<A, B>): Pair<B, A> {
                return Pair(first: pair.second, second: pair.first);
            }
            var inferred = Pair(first: 1, second: "one");
            Pair<String, Int> swapped = swap(inferred);
            var explicit = Pair<Int, String>(first: 2, second: "two");
            Pair<Number, String?> widened = inferred;
            var updated = inferred with { second: "uno" };
            Int sum = inferred.first + explicit.first + swapped.second;
            print(str(inferred));
            print(str(swapped));
            print(str(updated));
            print(str(sum));
            print(str(inferred == Pair(first: 1, second: "one")));
            print(str(widened == inferred));
            """;

        AssertBothBackendsPrint(source,
            "Pair(1, one)\nPair(one, 1)\nPair(1, uno)\n4\ntrue\ntrue\n");
    }

    [Fact]
    public void GenericEnums_BindTypedPayloadsInMatchesAndAgreeOnBothBackends()
    {
        const string source = """
            enum Tree<T> { Leaf(T), Node(Tree<T>, Tree<T>), Empty }
            enum Maybe<T> { Some(T), Nothing }
            fun sum(tree: Tree<Int>): Int {
                return match (tree) {
                    Tree.Leaf(value) => value,
                    Tree.Node(left, right) => sum(left) + sum(right),
                    Tree.Empty => 0
                };
            }
            fun leftmost<T>(tree: Tree<T>): Maybe<T> {
                return match (tree) {
                    Tree.Leaf(value) => Maybe.Some(value),
                    Tree.Node(left, _) => leftmost(left),
                    Tree.Empty => Maybe.Nothing
                };
            }
            var tree = Tree.Node(Tree.Leaf(1), Tree.Node(Tree.Leaf(2), Tree.Empty));
            Tree<Int> annotated = Tree.Empty;
            Tree<Number> widened = tree;
            Maybe<String> word = Maybe.Some("frog");
            var found = leftmost(tree);
            print(str(sum(tree)));
            print(str(sum(annotated)));
            print(str(found));
            print(str(leftmost(Tree.Node(Tree.Empty, Tree.Leaf("x")))));
            print(match (word) { Maybe.Some(text) => text + "!", Maybe.Nothing => "?" });
            print(str(widened == tree));
            """;

        AssertBothBackendsPrint(source, "3\n0\nSome(1)\nNothing\nfrog!\ntrue\n");
    }

    [Fact]
    public void GenericBodies_KeepTheirParametersInClosuresNestedCallsAndContextualVariants()
    {
        // A closure created inside a generic body mentions T in its own signature: its runtime contract is erased
        // through the enclosing function, and the contextual `.Empty` takes its arguments from the expected type.
        const string source = """
            enum Tree<T> { Leaf(T), Empty }
            fun twice<T>(value: T, step: fun(T): T): T {
                var again = fun(x: T): T => step(step(x));
                return again(value);
            }
            fun first<T>(items: List<T>): T? {
                if (items.length == 0) {
                    return null;
                }
                return items[0];
            }
            fun wrap<T>(value: T): List<T> {
                var items = List<T>();
                items.add(value);
                return items;
            }
            Tree<Int> empty = .Empty;
            Int nested = first(wrap(first(wrap(7)) ?? 0)) ?? 0;
            print(str(twice(3, fun(x: Int): Int => x * 2)));
            print(twice("a", fun(x: String): String => x + "b"));
            print(str(nested));
            print(str(empty));
            """;

        AssertBothBackendsPrint(source, "12\nabb\n7\nEmpty\n");
    }

    [Fact]
    public void TypeParameters_AreOpaqueInsideTheDeclaration()
    {
        Assert.Contains("FLET1224", CompileErrors("fun inc<T>(value: T): T { return value + 1; }"));
        Assert.Contains("FLET1217", CompileErrors("fun cast<T>(value: T): Int { return value; }"));
        Assert.Contains("FLET1217", CompileErrors("fun make<T>(): T { return 1; }"));
        Assert.Contains("FLET1217", CompileErrors("fun absent<T>(): T { return null; }"));
        // A type parameter may be stored, compared, returned as T? and handed to Any.
        Compile("""
            fun same<T>(left: T, right: T): Bool { return left == right; }
            fun maybe<T>(value: T, keep: Bool): T? {
                T copy = value;
                if (keep) {
                    return copy;
                }
                return null;
            }
            fun show<T>(value: T): String { return str(value); }
            """);
    }

    [Fact]
    public void Inference_ReportsArgumentAndResultMismatchesWithInstantiatedTypes()
    {
        Assert.Contains("FLET1216", CompileErrors("""
            fun same<T>(left: T, right: T): T { return left; }
            var bad = same(1, "one");
            """));
        Assert.Contains("FLET1215", CompileErrors("""
            fun first<T>(items: List<T>): T? { return null; }
            String? text = first([1, 2]);
            """));
        Assert.Contains("FLET1215", CompileErrors("""
            enum Tree<T> { Leaf(T), Empty }
            Tree<Number> wide = Tree.Leaf(1.5);
            Tree<Int> narrow = wide;
            """));
        Assert.Contains("FLET1275", CompileErrors("""
            record Box<T> { value: T }
            var box = Box(value: 1);
            var changed = box with { value: "one" };
            """));
        Assert.Contains("FLET1275", CompileErrors("""
            record Box<T> { value: T }
            var box = Box<Int>(value: "one");
            """));
    }

    [Fact]
    public void Declarations_RejectInvalidTypeParameterLists()
    {
        Assert.Contains("FLET1277", CompileErrors("fun twice<T, T>(value: T): T { return value; }"));
        Assert.Contains("FLET1277", CompileErrors("fun shadow<Int>(value: Int): Int { return value; }"));
        Assert.Contains("FLET1277", CompileErrors("""
            class Holder {
                fun keep<T>(value: T): T { return value; }
            }
            """));
        Assert.Contains("FLET1277", CompileErrors("""
            fun outer(): Int {
                fun inner<T>(value: T): T { return value; }
                return 1;
            }
            """));
        Assert.Contains("FLET1278", CompileErrors("""
            record Pair<A, B> { first: A, second: B }
            Pair<Int> half = Pair(first: 1, second: 2);
            """));
        Assert.Contains("FLET1278", CompileErrors("""
            record Pair<A, B> { first: A, second: B }
            fun take(pair: Pair): Int { return 1; }
            """));
        Assert.Contains("FLET1278", CompileErrors("""
            fun id<T>(value: T): T { return value; }
            var two = id<Int, Int>(2);
            """));
        Assert.Contains("FLET1278", CompileErrors("fun keep<T>(value: T<Int>): Int { return 1; }"));
    }

    [Fact]
    public void ErasedTypes_CannotBeTestedAtRuntimeOrUsedAsValues()
    {
        Assert.Contains("FLET1279", CompileErrors("""
            record Box<T> { value: T }
            fun isIntBox(value: Any): Bool { return value is Box<Int>; }
            """));
        Assert.Contains("FLET1279", CompileErrors("fun isT<T>(value: Any): Bool { return value is T; }"));
        Assert.Contains("FLET1279", CompileErrors("""
            fun id<T>(value: T): T { return value; }
            var f = id;
            """));
    }

    [Fact]
    public void ErasedContracts_LetDynamicValuesThroughAndKeepNominalIdentity()
    {
        // A type parameter erases to Any? in the runtime contract, so a dynamic value of any kind passes; the
        // record's own identity is still checked at an annotated boundary.
        const string source = """
            record Box<T> { value: T }
            record Other { value: Int }
            fun unwrap<T>(box: Box<T>): T { return box.value; }
            fun pick(flag: Bool): Any {
                if (flag) {
                    return Box(value: "text");
                }
                return Other(value: 1);
            }
            var text = unwrap(pick(true));
            print(text);
            """;
        AssertBothBackendsPrint(source, "text\n");

        FletCompilationResult failing = Compile("""
            record Box<T> { value: T }
            record Other { value: Int }
            fun unwrap<T>(box: Box<T>): T { return box.value; }
            fun pick(): Any { return Other(value: 1); }
            var broken = unwrap(pick());
            """);
        FletHost host = CreateHost(TextWriter.Null);
        using FletVirtualMachine vm = new(failing.Module!, host);
        FletExecutionResult vmResult = vm.Execute();
        Assert.False(vmResult.IsSuccess);
        Assert.Equal("FLET2005", vmResult.Error?.Code);

        FletIlModuleCompilationResult il = new FletIlCompiler(failing.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule ilModule = il.Module!;
        Exception failure = Assert.ThrowsAny<Exception>(() => ilModule.Initialize());
        Assert.Contains("FLET2005", failure.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Il_LowersAGenericFunctionOnItsOwnAndAgreesWithTheVm()
    {
        FletCompilationResult compilation = Compile("""
            fun firstOr<T>(items: List<T>, fallback: T): T {
                if (items.length == 0) {
                    return fallback;
                }
                return items[0];
            }
            var unused = firstOr([1], 0);
            var sample = ["a", "b"];
            """);
        FletHost host = CreateHost(TextWriter.Null);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileFunction("firstOr");
        Assert.True(il.IsSuccess, il.Reason?.ToString());

        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("sample", out FletValue items));
        FletExecutionResult vmResult = vm.InvokeFunction("firstOr", [items, FletValue.FromString("z")]);
        Assert.True(vmResult.IsSuccess, vmResult.Error?.ToString());
        FletValue ilResult = Assert.IsType<FletValue>(il.Function!.InvokeFletValues(items, FletValue.FromString("z")));
        Assert.Equal(vmResult.Value, ilResult);
        Assert.Equal(FletValue.FromString("a"), ilResult);
    }

    [Fact]
    public void CBackend_RefusesAGenericFunctionWithAStructuredReason()
    {
        FletCompilationResult compilation = Compile("""
            fun identity<T>(value: T): T { return value; }
            var unused = identity(1);
            """);
        FletCCompilationResult emitted = new FletCCompiler(compilation.Module!).CompileFunction("identity");
        Assert.False(emitted.IsSuccess);
        Assert.StartsWith("FLETC15", emitted.FailureReason!.Code, StringComparison.Ordinal);
    }

    [Fact]
    public void GenericDeclarations_CrossModuleBoundaries()
    {
        using TemporaryProject project = new();
        string entry = project.Write("main.flet", """
            include lib.pairs as pairs;
            import lib.pairs.{ Pair, makePair };

            var pair = makePair(1, "one");
            Pair<String, Int> flipped = pairs.flip(pair);
            pairs.Pair<Int, String> again = pairs.Pair(first: 2, second: "two");
            print(str(flipped));
            print(str(again.first + pair.first));
            """);
        project.Write("lib/pairs.flet", """
            export record Pair<A, B> { first: A, second: B }
            export fun makePair<A, B>(first: A, second: B): Pair<A, B> {
                return Pair(first: first, second: second);
            }
            export fun flip<A, B>(pair: Pair<A, B>): Pair<B, A> {
                return Pair(first: pair.second, second: pair.first);
            }
            """);

        AssertBothBackendsPrint(File.ReadAllText(entry), "Pair(one, 1)\n3\n", entry);
    }
}
