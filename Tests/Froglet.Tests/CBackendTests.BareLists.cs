using Froglet.Compilation;
using Froglet.Compilation.C;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The gradual <c>List</c>, of elements of any kind: whole programs run natively under ASan and UBSan and
/// compared with the virtual machine, and the conversions that would read one list as two layouts refused.
/// </summary>
public sealed partial class CBackendTests
{
    [Theory]
    // The corpus programs' shape: a global literal, its length, indexed reads and a range over it.
    [InlineData("""
        List items = ["frog", "toad"];
        for (i in 0..items.length) {
            print("item", i, items[i]);
        }
        Int result = items.length;
        """)]
    // Elements of every kind, written over, appended, read from the end, sliced, searched and iterated.
    [InlineData("""
        List numbers = [10, 20, 30, 40, 50, 60];
        print("last", numbers[-1], numbers[:-1], numbers[-3:], numbers[::-1], numbers[::-2]);
        List mixed = [1, "two", 3.5, true, null];
        mixed[0] = "one";
        mixed.add([1, 2]);
        mixed.add({ key: 7 });
        print(mixed, mixed.length, mixed.contains("two"), mixed.contains(2), mixed.indexOf(3.5));
        Int total = 0;
        for (value in numbers) { total = total + value; }
        Int result = total * 10 + mixed.length;
        """)]
    // A list that holds itself shows the cycle marker, and the cycle collector frees it.
    [InlineData("""
        List loop = [1, "one"];
        loop.add(loop);
        print(loop, loop.length);
        Int result = loop.length;
        """)]
    // Passed to and returned from functions, and built from one empty literal.
    [InlineData("""
        fun grown(values: List, extra: Any): List {
            values.add(extra);
            return values;
        }
        fun sum(values: List): Int {
            Int total = 0;
            for (value in values) { total = total + value; }
            return total;
        }
        List empty = [];
        List filled = grown(grown(empty, 4), 5);
        print(filled, empty.length);
        Int result = sum(filled);
        """)]
    // List<Any> is the same list: passed where a List is taken and back, and an empty literal still typed by
    // the check that follows it.
    [InlineData("""
        fun first(values: List): Any { return values[0]; }
        List<Any> anything = [1, "a"];
        anything.add(2.5);
        List same = anything;
        List<Int> counts = [];
        counts.add(4);
        print(anything, first(anything), same.length, counts);
        Int result = counts[0] + same.length;
        """)]
    // An out-of-range index fails as the virtual machine fails.
    [InlineData("""
        List items = ["frog"];
        print(items[0]);
        print(items[3]);
        Int result = items.length;
        """)]
    public void TheGradualListGivesTheVirtualMachinesAnswer(string source) => AssertProgramMatchesVirtualMachine(source);

    [Theory]
    // A typed list read as a gradual one: the same list would be stored two ways.
    [InlineData("""
        List<String> typed = ["a"];
        List loose = typed;
        Int result = loose.length;
        """)]
    // A gradual list read as a typed one: the virtual machine checks each element, the layouts differ.
    [InlineData("""
        List loose = ["a"];
        List<String> typed = loose;
        Int result = typed.length;
        """)]
    // A dynamic value checked against List: it may be a list of any layout.
    [InlineData("""
        Any value = [1, 2];
        List loose = value;
        Int result = loose.length;
        """)]
    public void ReadingOneListAsTwoLayoutsIsRefused(string source)
    {
        FletCompilationResult compilation = FletCompilation.Create(source, "program.flet").Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletCCompilationResult emitted = new FletCCompiler(compilation.Module!, Host).CompileProgram();
        Assert.False(emitted.IsSuccess);
        Assert.StartsWith("FLETC15", emitted.FailureReason!.Code);
    }
}
