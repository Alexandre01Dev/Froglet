using Xunit;
using static Froglet.Tests.TypeSystemTestKit;

namespace Froglet.Tests;

/// <summary>
/// A record keeps one identity across modules, whether or not the module that handles a value of it imports the
/// record by name. A value reaches such a module through a signature (a callback parameter, an enum payload, a
/// return type, an event contract), and the module names the record by its signature name, <c>Box.in.lib3</c>.
/// </summary>
public sealed class RecordImportIdentityTests
{
    /// <summary>lib3 declares the records, lib2 carries them in an enum, the entry imports neither record.</summary>
    private static string WriteLibraries(TemporaryProject project)
    {
        project.Write("lib3.flet", """
            export record Box<T> { v: T }
            export record Plain { v: String }
            export fun wrapWith<M, T>(v: T, build: fun(Box<T>): M): M {
                Box<T> b = Box(v: v);
                return build(b);
            }
            export fun plainWith<M>(v: String, build: fun(Plain): M): M { return build(Plain(v: v)); }
            export fun makeBox(v: String): Box<String> { return Box(v: v); }
            export fun makePlain(v: String): Plain { return Plain(v: v); }
            export fun boxReader(): fun(Box<String>): String { return fun(b: Box<String>) => b.v; }
            export fun plainMaker(): fun(String): Plain { return fun(v: String) => Plain(v: v); }
            export event plained(p: Plain);
            export fun emitPlain(v: String): Void { emit plained(Plain(v: v)); }
            """);
        project.Write("lib2.flet", """
            import lib3.{ Box, Plain }
            export enum E { Carry(Box<String>), Flat(Plain) }
            export fun open(e: E): String {
                return match (e) { E.Carry(b) => b.v, E.Flat(p) => p.v };
            }
            """);
        return Path.Combine(project.RootPath, "main.flet");
    }

    private static void AssertEntryPrints(string entrySource, string expected)
    {
        using TemporaryProject project = new();
        string entry = WriteLibraries(project);
        project.Write("main.flet", entrySource);
        AssertBothBackendsPrint(File.ReadAllText(entry), expected, entry);
    }

    private static IReadOnlyList<string> EntryErrors(string entrySource, out string messages)
    {
        using TemporaryProject project = new();
        string entry = WriteLibraries(project);
        project.Write("main.flet", entrySource);
        Froglet.Compilation.FletCompilationResult compilation =
            Froglet.Compilation.FletCompilation.Create(File.ReadAllText(entry), entry)
                .Compile(CreateHost(TextWriter.Null));
        Assert.False(compilation.IsSuccess, "The program was expected not to compile.");
        messages = string.Join(Environment.NewLine, compilation.Diagnostics);
        return compilation.Diagnostics.Select(diagnostic => diagnostic.Code).ToArray();
    }

    [Fact]
    public void GenericRecord_ReachingTheEntryThroughACallbackOnly_KeepsItsIdentity()
    {
        // The reported program: FLET2005 "record type identity does not match" at E.Carry(b) unless the entry
        // also imported Box.
        AssertEntryPrints("""
            import lib3.{ wrapWith }
            import lib2.{ E, open }
            var e = wrapWith("x", fun(b) => E.Carry(b));
            print("ok");
            print(open(e));
            """, "ok\nx\n");
    }

    [Fact]
    public void NonGenericRecord_ReachingTheEntryThroughACallbackOnly_KeepsItsIdentity()
    {
        AssertEntryPrints("""
            import lib3.{ plainWith }
            import lib2.{ E, open }
            var e = plainWith("p", fun(p) => E.Flat(p));
            print(open(e));
            """, "p\n");
    }

    [Fact]
    public void UnimportedRecords_AreReadMatchedAndPassedOnInTheEntry()
    {
        AssertEntryPrints("""
            import lib3.{ makeBox, makePlain, boxReader, plainMaker }
            import lib2.{ E, open }
            var b = makeBox("r");
            print(b.v);
            print(open(E.Carry(b)));
            var e = E.Flat(makePlain("m"));
            print(match (e) { E.Carry(c) => c.v, E.Flat(p) => p.v });
            var read = boxReader();
            print(read(makeBox("f")));
            var make = plainMaker();
            print(make("h").v);
            print(open(E.Flat(make("g"))));
            """, "r\nr\nm\nf\nh\ng\n");
    }

    [Fact]
    public void UnimportedRecord_StaysDistinctFromASameNamedRecordOfTheEntry()
    {
        // Before: lib3's Box read as the entry's own Box, so a well-typed program failed at run time.
        AssertEntryPrints("""
            import lib3.{ wrapWith }
            import lib2.{ E, open }
            record Box { v: Int }
            Box mine = Box(v: 3);
            print(str(mine.v));
            print(open(wrapWith("o", fun(b) => E.Carry(b))));
            """, "3\no\n");

        // Same shape, different record: nominal identity rejects it at compile time, naming where it comes from.
        IReadOnlyList<string> codes = EntryErrors("""
            import lib3.{ makePlain }
            record Plain { v: String }
            Plain mine = makePlain("bad");
            """, out string messages);
        Assert.Equal(["FLET1215"], codes);
        Assert.Contains("'Plain.in.lib3'", messages);
        Assert.Contains("'Plain'", messages);

        codes = EntryErrors("""
            import lib3.{ makeBox }
            record Box { v: Int }
            Box mine = makeBox("bad");
            """, out messages);
        Assert.Equal(["FLET1215"], codes);
        Assert.Contains("'Box.in.lib3<String>'", messages);
    }

    [Fact]
    public void EventHandlers_SeeTheContractsRecordsAsTheEntryNamesThem()
    {
        AssertEntryPrints("""
            import lib3.{ plained, emitPlain }
            on plained(p) { print(p.v); }
            emitPlain("untyped");
            """, "untyped\n");
        AssertEntryPrints("""
            import lib3.{ plained, emitPlain, Plain }
            on plained(p: Plain) { print(p.v); }
            emitPlain("imported");
            """, "imported\n");
        AssertEntryPrints("""
            include lib3 as l;
            import lib3.{ plained, Plain }
            on plained(p: l.Plain) { print(p.v); }
            l.emitPlain("aliased");
            """, "aliased\n");

        IReadOnlyList<string> codes = EntryErrors("""
            import lib3.{ plained, emitPlain }
            record Plain { v: String }
            on plained(p: Plain) { print(p.v); }
            emitPlain("wrong");
            """, out string messages);
        Assert.Equal(["FLET1264"], codes);
        Assert.Contains("'Plain.in.lib3'", messages);
    }

    [Fact]
    public void SignatureNames_CannotBeWrittenInSource()
    {
        // `in` is a keyword, so a signature name is never a type path a program can write.
        IReadOnlyList<string> codes = EntryErrors("""
            import lib3.{ makePlain }
            Plain.in.lib3 p = makePlain("x");
            """, out _);
        Assert.NotEmpty(codes);
        codes = EntryErrors("""
            import lib3.{ makePlain }
            var p = Plain.in.lib3(v: "x");
            """, out _);
        Assert.NotEmpty(codes);
    }

    [Fact]
    public void RecordsOfModulesSharingAFileName_KeepDistinctSignatureNames()
    {
        using TemporaryProject project = new();
        project.Write("a/util.flet", """
            export record Item { v: String }
            export fun makeA(v: String): Item { return Item(v: v); }
            export fun readA(item: Item): String { return "a:" + item.v; }
            """);
        project.Write("b/util.flet", """
            export record Item { v: String }
            export fun makeB(v: String): Item { return Item(v: v); }
            export fun readB(item: Item): String { return "b:" + item.v; }
            """);
        string entry = project.Write("main.flet", """
            import a.util.{ makeA, readA }
            import b.util.{ makeB, readB }
            print(readA(makeA("1")));
            print(readB(makeB("2")));
            print(makeA("3").v + makeB("4").v);
            """);
        AssertBothBackendsPrint(File.ReadAllText(entry), "a:1\nb:2\n34\n", entry);

        project.Write("main.flet", """
            import a.util.{ makeA }
            import b.util.{ readB }
            print(readB(makeA("crossed")));
            """);
        Froglet.Compilation.FletCompilationResult crossed =
            Froglet.Compilation.FletCompilation.Create(File.ReadAllText(entry), entry)
                .Compile(CreateHost(TextWriter.Null));
        Assert.Equal(["FLET1216"], crossed.Diagnostics.Select(diagnostic => diagnostic.Code));
        string message = crossed.Diagnostics[0].ToString();
        Assert.Contains("'Item.in.util'", message);
        Assert.Contains("'Item.in.util_2'", message);
    }

    [Theory]
    // The C backend has no generics yet, so the native programs carry the non-generic record only.
    [InlineData("""
        import lib3.{ makePlain, readPlain }
        import lib2.{ E, open }
        var p = makePlain("r");
        print(p.v);
        print(open(E.Flat(p)));
        print(readPlain(p));
        """)]
    [InlineData("""
        import lib3.{ makePlain }
        import lib2.{ E }
        var e = E.Flat(makePlain("m"));
        print(match (e) { E.Flat(p) => p.v, E.Empty => "none" });
        """)]
    public void UnimportedRecords_AgreeNatively(string entrySource)
    {
        using TemporaryProject project = new();
        project.Write("lib3.flet", """
            export record Plain { v: String }
            export fun makePlain(v: String): Plain { return Plain(v: v); }
            export fun readPlain(p: Plain): String { return "read " + p.v; }
            """);
        project.Write("lib2.flet", """
            import lib3.{ Plain }
            export enum E { Flat(Plain), Empty }
            export fun open(e: E): String {
                return match (e) { E.Flat(p) => p.v, E.Empty => "none" };
            }
            """);
        string entry = project.Write("main.flet", entrySource);
        CBackendSumTypeTests.AssertProgramAgrees(File.ReadAllText(entry), entry);
    }
}
