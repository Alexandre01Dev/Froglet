using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A native member called on a typed String, Bool or number. Typed IL holds such a value as a CLR scalar, not as a
/// Froglet value, and used to refuse the whole module (FLETIL1317) instead of boxing the receiver.
/// </summary>
public sealed class IlTypedNativeReceiverTests
{
    [Theory]
    [InlineData("""
        fun measure(text: String): Int { return text.length; }
        fun empty(text: String): Bool { return text.isEmpty; }
        String word = "froglet";
        print(measure(word), empty(word), empty(""), word.length);
        """, "7 false true 7")]
    [InlineData("""
        fun shout(text: String): String { return text.toUpper(); }
        fun middle(text: String, start: Int): String { return text.substring(start, 2); }
        fun has(text: String, part: String): Bool { return text.contains(part); }
        fun rename(text: String): String { return text.replace("let", "s").trim(); }
        String word = "froglet";
        print(shout(word), middle(word, 2), has(word, "let"), has(word, "toad"), rename(" ${word} "));
        """, "FROGLET og true false frogs")]
    [InlineData("""
        fun lengths(words: List<String>): Int {
            Int total = 0;
            for (word in words) {
                String typed = word;
                total += typed.length;
            }
            return total;
        }
        print(lengths(["frog", "toad", "newt"]));
        """, "12")]
    public void NativeMemberOnATypedScalar_RunsOnIlAndMatchesTheVm(string source, string expected)
    {
        StringWriter vmOutput = new();
        FletHost vmHost = CreateHost(vmOutput);
        FletCompilationResult vmCompilation = FletCompilation.Create(source).Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join(Environment.NewLine, vmCompilation.Diagnostics));
        FletExecutionResult vm = new FletVirtualMachine(vmCompilation.Module!, vmHost).Execute();
        Assert.True(vm.IsSuccess, vm.Error?.ToString());

        StringWriter ilOutput = new();
        FletHost ilHost = CreateHost(ilOutput);
        FletCompilationResult ilCompilation = FletCompilation.Create(source).Compile(ilHost);
        Assert.True(ilCompilation.IsSuccess, string.Join(Environment.NewLine, ilCompilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(ilCompilation.Module!, ilHost).CompileModule();
        Assert.True(il.IsSuccess, il.FailureReason);
        using (FletIlCompiledModule module = il.Module!)
            module.Initialize();

        Assert.Equal(expected + Environment.NewLine, vmOutput.ToString());
        Assert.Equal(vmOutput.ToString(), ilOutput.ToString());
    }

    /// <summary>
    /// The String members and <c>str</c> typed IL answers with the call the standard library makes: at their edges
    /// (empty strings, text beyond ASCII, a bound reached exactly or passed, a refused search) they print and fail
    /// as on the virtual machine, error code and message included.
    /// </summary>
    [Theory]
    [InlineData("""
        fun probe(text: String, part: String): String {
            return "${text.length} ${text.isEmpty} ${text.contains(part)} ${text.startsWith(part)} " +
                "${text.endsWith(part)} ${text.indexOf(part)} ${text.toUpper()} ${text.toLower()} [${text.trim()}]";
        }
        print(probe("", ""));
        print(probe("", "a"));
        print(probe(" Été à l'étang ", "é"));
        print(probe("grenouille 🐸 ", "🐸"));
        print(probe("ǅemal ß", "ß"));
        """)]
    [InlineData("""
        fun cut(text: String, start: Int, length: Int): String { return text.substring(start, length); }
        fun tail(text: String, start: Int): String { return text.substring(start); }
        fun swap(text: String, search: String, replacement: String): String { return text.replace(search, replacement); }
        fun attempt(step: Int): Void {
            try {
                if (step == 0) { print("[" + cut("frog", 4, 0) + "]", "[" + tail("frog", 4) + "]", cut("🐸frog", 2, 4)); }
                if (step == 1) { print(cut("frog", 2, 3)); }
                if (step == 2) { print(cut("frog", -1, 1)); }
                if (step == 3) { print(cut("frog", 1, -1)); }
                if (step == 4) { print(tail("frog", 5)); }
                if (step == 5) { print(tail("frog", 9223372036854775807)); }
                if (step == 6) { print(swap("frog", "", "x")); }
                if (step == 7) { print(swap("frogfrog", "og", ""), swap("", "a", "b"), swap("été", "é", "e")); }
            } catch (error: Error) {
                print(step, error.code, error.message);
            }
        }
        Int step = 0;
        while (step < 8) {
            attempt(step);
            step += 1;
        }
        """)]
    [InlineData("""
        fun show(number: Int, flag: Bool, ratio: Float, text: String): String {
            return str(number) + "|" + str(flag) + "|" + str(ratio) + "|" + str(text) + "|" + String(number);
        }
        print(show(0, true, 0.1, ""));
        print(show(-9223372036854775807 - 1, false, -2.5, "été"));
        print(show(9223372036854775807, true, 1.0 / 3.0, "🐸"));
        """)]
    public void StringMembersAndStr_AtTheirEdges_MatchTheVm(string source)
    {
        (string vm, string il) = RunOnBoth(source);
        Assert.NotEqual("", vm);
        Assert.Equal(vm, il);
    }

    /// <summary>
    /// <c>str</c> inside a toString hook runs while a display is under way: it appends to that display, which may
    /// cut it short, exactly as the native does, rather than formatting on its own.
    /// </summary>
    [Fact]
    public void StrInsideADisplay_SharesTheDisplaysLimit_AsOnTheVm()
    {
        const string source = """
            class Tag {
                Int number = 0;
                String label = "";
                init(number: Int, label: String) {
                    this.number = number;
                    this.label = label;
                }
                fun toString(): String { return str(this.label) + str(this.number); }
            }
            List<Tag> tags = [];
            Int index = 0;
            while (index < 3000) {
                tags.add(Tag(index, "tag-"));
                index += 1;
            }
            String shown = str(tags);
            print(shown.length, shown.substring(0, 30), shown.substring(shown.length - 30));
            print(str(12345), str("after"));
            """;
        (string vm, string il) = RunOnBoth(source);
        Assert.Contains("<output-limit>", vm);
        Assert.Equal(vm, il);
    }

    /// <summary>
    /// A String literal in the code that builds a thrown error is read from a field of the module rather than by
    /// ldstr (which the JIT resolves on every pass there); the error is the same and is caught by its type.
    /// </summary>
    [Fact]
    public void LiteralsOfAThrownError_ReachTheCatch_AsOnTheVm()
    {
        const string source = """
            class BadValue extends Error {
                String detail = "";
            }
            fun check(value: Int): Int {
                if (value % 3 == 0) {
                    throw Error("BAD_VALUE", "value is a multiple of three");
                }
                if (value % 3 == 1) {
                    throw Error("PLAIN", "a plain text, " + "joined " + str(value));
                }
                return value;
            }
            fun refuse(): Int { throw BadValue("BAD_VALUE"); }
            fun plain(): Int { throw Error("only a message"); }
            Int total = 0;
            Int value = 0;
            while (value < 7) {
                try {
                    total += check(value);
                } catch (error: Error) {
                    print(value, error.code, error.message, error.code == "BAD_VALUE");
                }
                value += 1;
            }
            try {
                refuse();
            } catch (error: BadValue) {
                print("bad value", error.code, error.detail);
            }
            try {
                plain();
            } catch (error: Error) {
                print("plain", error.code, error.message);
            }
            print(total, "value is a multiple of three");
            """;
        (string vm, string il) = RunOnBoth(source);
        Assert.Contains("BAD_VALUE value is a multiple of three true", vm);
        Assert.Equal(vm, il);
    }

    /// <summary>
    /// A host that registers its own <c>str</c>, String <c>contains</c> or <c>length</c> keeps it: typed IL answers
    /// only the standard library's members inline.
    /// </summary>
    [Fact]
    public void AHostsOwnStringMembers_AreCalled_NotTheStandardOnes()
    {
        FletHost host = new FletHostBuilder().AddModule(new ShadowStringModule(), exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            fun shown(number: Int): String { return str(number); }
            fun has(text: String): Bool { return text.contains("zz"); }
            fun size(text: String): Int { return text.length; }
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        FletIlCompilationResult shown = new FletIlCompiler(compilation.Module!, host).CompileFunction("shown");
        FletIlCompilationResult has = new FletIlCompiler(compilation.Module!, host).CompileFunction("has");
        FletIlCompilationResult size = new FletIlCompiler(compilation.Module!, host).CompileFunction("size");
        Assert.True(shown.IsSuccess, shown.FailureReason);
        Assert.True(has.IsSuccess, has.FailureReason);
        Assert.True(size.IsSuccess, size.FailureReason);

        Assert.Equal("custom", shown.Function!.CreateDelegate<Func<long, string>>()(7));
        Assert.True(has.Function!.CreateDelegate<Func<string, bool>>()("frog"));
        Assert.Equal(99, size.Function!.CreateDelegate<Func<string, long>>()("frog"));
    }

    private static (string Vm, string Il) RunOnBoth(string source)
    {
        StringWriter vmOutput = new();
        FletHost vmHost = CreateHost(vmOutput);
        FletCompilationResult vmCompilation = FletCompilation.Create(source).Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join(Environment.NewLine, vmCompilation.Diagnostics));
        FletExecutionResult vm = new FletVirtualMachine(vmCompilation.Module!, vmHost).Execute();
        Assert.True(vm.IsSuccess, vm.Error?.ToString());

        StringWriter ilOutput = new();
        FletHost ilHost = CreateHost(ilOutput);
        FletCompilationResult ilCompilation = FletCompilation.Create(source).Compile(ilHost);
        Assert.True(ilCompilation.IsSuccess, string.Join(Environment.NewLine, ilCompilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(ilCompilation.Module!, ilHost).CompileModule();
        Assert.True(il.IsSuccess, il.FailureReason);
        using (FletIlCompiledModule module = il.Module!)
            module.Initialize();
        return (vmOutput.ToString(), ilOutput.ToString());
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();

    private sealed class ShadowStringModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("shadow", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction("str", 1, 1,
                static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                    FletCallResult.Success(FletValue.FromString("custom")),
                false, true,
                new FletNativeFunctionInterface("A host's own str.", FletTypeFacts.String,
                    [new FletNativeParameterInfo("value", FletTypeFacts.Any, false, "Any value.")]));
            module.NativeMethod(FletTypeFacts.String, "contains", 1, 1,
                static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                    FletCallResult.Success(FletValue.FromBoolean(true)),
                true, false,
                new FletNativeMemberInterface("Always true.", FletTypeFacts.Bool,
                    [new FletNativeParameterInfo("search", FletTypeFacts.String, false, "Ignored.")]));
            module.NativeProperty(FletTypeFacts.String, "length",
                static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                    FletCallResult.Success(FletValue.FromInteger(99)),
                true, false,
                new FletNativeMemberInterface("Always 99.", FletTypeFacts.Int));
        }
    }
}
