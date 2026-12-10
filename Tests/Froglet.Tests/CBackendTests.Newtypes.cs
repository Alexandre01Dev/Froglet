using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Compilation.C;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Newtypes on the native backend: erased to their underlying type, as the virtual machine and the typed IL
/// already hold them. std.ui's <c>Style</c> (a newtype over String) is the case that matters — every page
/// with a MOSS class — but the erasure is checked over an Int and over a record too, so it is not Style's alone.
/// </summary>
public sealed partial class CBackendTests
{
    [Theory]
    // Over String: built, passed, returned, read through `.value`, compared.
    [InlineData("""
        type Label = String
        fun join(a: Label, b: Label): Label { return Label(a.value + " " + b.value); }
        fun kernel(iterations: Int): Int {
            Label done = Label("done");
            Label acc = Label("");
            Int index = 0;
            while (index < iterations) {
                acc = join(acc, Label(str(index % 10)));
                index += 1;
            }
            Int bonus = 0;
            if (done == Label("done")) { bonus = 1000; }
            return acc.value.length + bonus;
        }
        """, 40)]
    // Over Int: arithmetic through `.value`, a newtype held in a list.
    [InlineData("""
        type Meters = Int
        fun twice(m: Meters): Meters { return Meters(m.value * 2); }
        fun kernel(iterations: Int): Int {
            List<Meters> all = [];
            Int index = 0;
            while (index < iterations) {
                all.add(twice(Meters(index)));
                index += 1;
            }
            Int total = 0;
            for (m in all) { total += m.value; }
            return total;
        }
        """, 100)]
    // Over a record: the record's fields read through `.value`.
    [InlineData("""
        record Point { x: Int, y: Int }
        type Origin = Point
        fun shift(o: Origin, by: Int): Origin { return Origin(Point(x: o.value.x + by, y: o.value.y - by)); }
        fun kernel(iterations: Int): Int {
            Origin o = Origin(Point(x: 1, y: 2));
            Int index = 0;
            while (index < iterations) {
                o = shift(o, index % 3);
                index += 1;
            }
            return o.value.x * 1000 + o.value.y;
        }
        """, 50)]
    public void NewtypesAreErasedToTheirUnderlyingTypeNatively(string source, long argument) =>
        AssertNativeMatchesVirtualMachine(source, argument);

    [Fact]
    public void ANewtypeOverStringIsNoLongerRefusedEvenWithoutACCompiler()
    {
        BytecodeModule module = Compile("""
            type Label = String
            fun kernel(iterations: Int): Int {
                Label l = Label("x" + str(iterations));
                return l.value.length;
            }
            """);
        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
    }
}

public sealed partial class CLibraryTests
{
    /// <summary>
    /// std.ui's Style natively (FLETC1501 before), under the three ways a module reaches it: a page holding styles,
    /// building them in functions as MOSS's generated module does, passing them, adding and removing them.
    /// </summary>
    [Theory]
    [InlineData("include std.ui as ui;", "ui.")]
    [InlineData("include std.ui;", "")]
    [InlineData("import std.ui.{Style, addStyle, removeStyle, className};", "")]
    public void APageWithStdUiStylesBuildsAsALibrary(string include, string q)
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        string source = $$"""
            include std.dom;
            {{include}}

            fun card(raised: Bool): {{q}}Style {
                String classes = "card";
                if (raised) { classes = classes + " raised"; }
                return {{q}}Style(classes);
            }
            fun dim(): {{q}}Style { return {{q}}Style("dim"); }

            fun pick(lit: Bool): {{q}}Style {
                if (lit) { return card(true); }
                return dim();
            }

            record Views { style: fun(String, Bool): {{q}}Style }

            fun styled(views: Views, flag: Bool): Element {
                const e = document.createElement("span");
                {{q}}addStyle(e, views.style("scrim", flag));
                return e;
            }

            export fun start() {
                const e = document.createElement("div");
                e.appendChild(styled(Views(style: fun(name: String, flag: Bool): {{q}}Style { return card(flag); }), true));
                const chosen: fun(Bool): {{q}}Style = pick;
                {{q}}addStyle(e, chosen(true));
                {{q}}removeStyle(e, card(false));
                e.className = {{q}}className(pick(false));
                // A value-producing if: the two arms merge at a label, the jump's edge widened.
                {{q}}addStyle(e, if (e.id == "") card(false) else dim());
                const n = if (e.id == "x") 1 else 2;
                {{q}}addStyle(e, if (n == 1) dim() else card(n == 2));
            }
            """;
        FletCLibraryResult library = FletCLibrary.CompileSource(source, "<memory>", "page", pageHost,
            out FletCompilationResult compilation, "page.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
    }
}
