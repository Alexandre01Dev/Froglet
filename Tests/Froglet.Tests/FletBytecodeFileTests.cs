using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Files;
using Xunit;

namespace Froglet.Tests;

/// <summary>The versioned bytecode file (FletBytecodeFile): what it keeps, and what it refuses to read.</summary>
public sealed class FletBytecodeFileTests
{
    public static TheoryData<string> CorpusIds()
    {
        TheoryData<string> data = new();
        foreach ((string id, _, _, _) in CorpusTests.Programs())
            data.Add(id);
        return data;
    }

    /// <summary>
    /// Every program of the corpus, written, read back by a host whose native functions have other numbers, runs
    /// as it did from source; written again it gives the same bytes. Stripped, it still runs the same.
    /// </summary>
    [Theory]
    [MemberData(nameof(CorpusIds))]
    public void ACorpusProgramReadBackRunsAsItsSourceDid(string id)
    {
        (_, string path, string expected, string? errorCode) = CorpusTests.Programs().Single(program => program.Id == id);
        foreach (bool strip in new[] { false, true })
        {
            FletHost writer = Host(TextWriter.Null);
            BytecodeModule module = Compile(File.ReadAllText(path), path, writer);
            FletBytecodeWriteOptions options = new() { Strip = strip, SourceRoot = Path.GetDirectoryName(path) };
            byte[] bytes = FletBytecodeFile.Write(module, writer, options);

            StringWriter output = new();
            FletHost reader = Host(output, reordered: true);
            BytecodeModule read = FletBytecodeFile.Read(bytes, reader);
            Assert.Equal(bytes, FletBytecodeFile.Write(read, reader, options));
            Assert.Equal(Path.GetFileName(path), read.Source.FilePath);
            if (strip)
                Assert.Empty(read.DebugInfo.SequencePoints);

            using FletVirtualMachine vm = new(read, reader);
            FletExecutionResult run = vm.Execute();
            Assert.Equal(expected, output.ToString().ReplaceLineEndings("\n"));
            Assert.Equal(errorCode, run.Error?.Code);
        }
    }

    /// <summary>
    /// The code an async function is lowered to keeps its spans within its source, even when the function closes the
    /// source: the corpus program streams-pipeline failed to read back on Linux (FLET6001) because std.streams, with
    /// LF line endings, ends three characters after the brace closing a catch, where a lowered `return` was anchored.
    /// </summary>
    [Fact]
    public void AnAsyncFunctionThatEndsItsSourceKeepsItsSpansWithinItAndReadsBack()
    {
        const string source = "main().detach();\nfun main() {\n    try {\n        await Future.resolved(1);\n" +
            "        print(\"done\");\n    } catch (error) {\n        print(error);\n    }\n}\n";
        FletHost writer = Host(TextWriter.Null);
        BytecodeModule module = Compile(source, "ends.flet", writer);
        foreach (Instruction instruction in module.Instructions)
        {
            Assert.True(instruction.Span.End <= module.Sources[instruction.SourceIndex].Length,
                $"{instruction.OpCode} at ({instruction.Span.Start}, {instruction.Span.Length}) past the end of source " +
                $"{instruction.SourceIndex}.");
        }

        StringWriter output = new();
        FletHost reader = Host(output, reordered: true);
        using FletVirtualMachine vm = new(FletBytecodeFile.Read(FletBytecodeFile.Write(module, writer), reader), reader);
        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal("done\n", output.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void AFileReadBackKeepsWhatTheRuntimeChecksAndTheDebuggerShows()
    {
        const string source = """
            record Point { x: Int, y: Int }
            enum Shape { Circle(Float), Square(Int) }
            interface Named {
                fun name(): String
            }
            abstract class Base : Named {
                abstract fun legs(): Int
            }
            class Animal extends Base {
                private var count: Int = 4;
                private static Int created = 0;
                init(count: Int) { this.count = count; }
                fun name(): String { return "animal"; }
                fun legs(): Int { return this.count; }
            }
            fun make(seed: Int) {
                var total = seed;
                return fun(): Int { total = total + 1; return total; };
            }
            var next = make(41);
            print(str(next()), Animal(2).name(), str(Point(x: 1, y: 2).y));
            """;
        FletHost host = Host(TextWriter.Null);
        BytecodeModule module = Compile(source, "/home/someone/game/mods/main.flet", host);
        BytecodeModule read = FletBytecodeFile.Read(
            FletBytecodeFile.Write(module, host, new FletBytecodeWriteOptions { SourceRoot = "/home/someone/game" }), host);

        Assert.Equal("mods/main.flet", read.Source.FilePath);
        Assert.Equal(module.Constants, read.Constants);
        Assert.Equal(module.Instructions, read.Instructions);
        Assert.Equal(module.GlobalNames, read.GlobalNames);
        Assert.Equal(module.ExportedGlobals, read.ExportedGlobals);
        Assert.Equal(module.Records.Single(record => record.Name == "Point").RuntimeTypeKey, read.Records.Single(record => record.Name == "Point").RuntimeTypeKey);
        Assert.Equal(module.Records.Single(record => record.Name == "Point").Fields, read.Records.Single(record => record.Name == "Point").Fields);
        Assert.Equal(
            module.Enums.Single(definition => definition.Name == "Shape").Variants.Select(variant => variant.PayloadTypes),
            read.Enums.Single(definition => definition.Name == "Shape").Variants.Select(variant => variant.PayloadTypes));
        FletClass animal = read.Classes.Single(definition => definition.Name == "Animal");
        FletClass original = module.Classes.Single(definition => definition.Name == "Animal");
        Assert.Equal(original.Fields, animal.Fields);
        Assert.Equal(original.StaticFields, animal.StaticFields);
        Assert.Equal(original.Methods, animal.Methods);
        Assert.Equal(original.AssignableTypeNames, animal.AssignableTypeNames);
        Assert.Equal(original.Constructors.Count, animal.Constructors.Count);
        Assert.Equal(original.Constructor!.FunctionId, animal.Constructor!.FunctionId);
        Assert.Equal(original.Constructor.Parameters, animal.Constructor.Parameters);
        Assert.Equal(
            ReferenceEquals(original.Constructors[0], original.Constructor),
            ReferenceEquals(animal.Constructors[0], animal.Constructor));
        for (int function = 0; function < module.Functions.Count; function++)
        {
            Assert.Equal(module.Functions[function].Parameters, read.Functions[function].Parameters);
            Assert.Equal(module.Functions[function].Captures, read.Functions[function].Captures);
            Assert.Equal(module.Functions[function].CapturedLocals, read.Functions[function].CapturedLocals);
            Assert.Equal(module.Functions[function].RuntimeReturnTypeName, read.Functions[function].RuntimeReturnTypeName);
            Assert.Equal(module.Functions[function].CellTypeNames?.OrderBy(cell => cell.Key),
                read.Functions[function].CellTypeNames?.OrderBy(cell => cell.Key));
            Assert.Equal(module.Functions[function].CaptureTypeNames, read.Functions[function].CaptureTypeNames);
            Assert.Equal(module.Functions[function].LocalTypeNames?.OrderBy(local => local.Key),
                read.Functions[function].LocalTypeNames?.OrderBy(local => local.Key));
            Assert.Equal(module.DebugInfo.GetLocals(function), read.DebugInfo.GetLocals(function));
        }
        Assert.Equal(module.DebugInfo.SequencePoints, read.DebugInfo.SequencePoints);
        Assert.Equal(module.DebugInfo.ValuePoints, read.DebugInfo.ValuePoints);
    }

    [Fact]
    public void EveryOpcodeAndKindHasExactlyOneTag()
    {
        Assert.Equal(Enum.GetValues<OpCode>().Order(), FletBytecodeFile.OpCodeByTag.Order());
        Assert.Equal(Enum.GetValues<FletValueKind>().Order(), FletBytecodeFile.ValueKindByTag.Order());
        Assert.Equal(Enum.GetValues<LengthUnit>().Order(), FletBytecodeFile.LengthUnitByTag.Order());
        Assert.Equal(Enum.GetValues<FletCaptureSource>().Order(), FletBytecodeFile.CaptureSourceByTag.Order());
        Assert.Equal(Enum.GetValues<FletFieldDefaultKind>().Order(), FletBytecodeFile.FieldDefaultByTag.Order());
        Assert.Equal(Enum.GetValues<FletValuePointKind>().Order(), FletBytecodeFile.ValuePointByTag.Order());
        // Tags are frozen: the first and last opcodes of version 1 keep their numbers whatever the enum becomes.
        Assert.Equal(OpCode.LoadConstant, FletBytecodeFile.OpCodeByTag[0]);
        Assert.Equal(OpCode.CallNative, FletBytecodeFile.OpCodeByTag[35]);
        Assert.Equal(OpCode.CastType, FletBytecodeFile.OpCodeByTag[80]);
    }

    /// <summary>
    /// Every shorter file is refused, except one cut just before an optional section (the declared local types after
    /// the debug information): that is the file an earlier minor version wrote, and it reads.
    /// </summary>
    [Fact]
    public void EveryShorterFileIsRefusedAsMalformed()
    {
        FletHost host = Host(TextWriter.Null);
        byte[] bytes = FletBytecodeFile.Write(Compile(Sample, "main.flet", host), host);
        int localTypes = OffsetOfSection(bytes, FletBytecodeFile.SectionLocalTypes);
        Assert.True(localTypes > 0);
        for (int length = 0; length < bytes.Length; length++)
        {
            if (length == localTypes)
            {
                Assert.All(FletBytecodeFile.Read(bytes.AsSpan(0, length), host).Functions,
                    function => Assert.Null(function.LocalTypeNames));
                continue;
            }
            FletBytecodeFormatException refused = Assert.Throws<FletBytecodeFormatException>(
                () => FletBytecodeFile.Read(bytes.AsSpan(0, length), host));
            Assert.Equal("FLET6001", refused.Code);
        }
    }

    /// <summary>
    /// The declared type of each local slot (a typed parameter, `this`, a typed variable, a const) travels in the
    /// optional section 0x83 of format 1.2, kept by a stripped file. A file without it, as format 1.1 wrote, reads
    /// without them and runs the same: a reader skips what it does not know, so files and readers of either minor
    /// version mix (FrogLight's --watch hands FletVm a new file while the old one runs).
    /// </summary>
    [Fact]
    public void TheDeclaredTypesOfLocalsTravelEvenInAStrippedFile()
    {
        const string source = """
            class Box {
                var size: Int = 2;
                fun scaled(by: Float): Float { Float result = this.size; result = result * by; return result; }
            }
            fun total(count: Int, ref sum: Int): Int {
                const label = "n";
                var untyped = 1;
                Int typed = count + untyped;
                sum = sum + typed;
                return typed + label.length;
            }
            var sum = 0;
            print(str(total(3, ref sum)), str(sum), str(Box().scaled(1.5)));
            """;
        FletHost host = Host(TextWriter.Null);
        BytecodeModule module = Compile(source, "main.flet", host);
        FletFunction total = module.Functions.Single(function => function.Name == "total");
        // count, then `ref sum` (no type: a ref slot holds a reference), label, untyped, typed.
        Assert.Equal([(0, "Int"), (2, "String"), (4, "Int")],
            total.LocalTypeNames!.OrderBy(local => local.Key).Select(local => (local.Key, local.Value)));
        FletFunction scaled = module.Functions.Single(function => function.Name.EndsWith("scaled", StringComparison.Ordinal));
        Assert.Equal([(0, "Box"), (1, "Float"), (2, "Float")],
            scaled.LocalTypeNames!.OrderBy(local => local.Key).Select(local => (local.Key, local.Value)));

        byte[] bytes = FletBytecodeFile.Write(module, host, new FletBytecodeWriteOptions { Strip = true });
        Assert.Equal(2, BitConverter.ToUInt16(bytes, 6));
        BytecodeModule read = FletBytecodeFile.Read(bytes, host);
        for (int function = 0; function < module.Functions.Count; function++)
        {
            Assert.Equal(module.Functions[function].LocalTypeNames?.OrderBy(local => local.Key),
                read.Functions[function].LocalTypeNames?.OrderBy(local => local.Key));
        }

        int localTypes = OffsetOfSection(bytes, FletBytecodeFile.SectionLocalTypes);
        byte[] earlier = bytes[..localTypes];
        earlier[6] = 1;
        BytecodeModule old = FletBytecodeFile.Read(earlier, host);
        Assert.All(old.Functions, function => Assert.Null(function.LocalTypeNames));
        Assert.Equal(Run(source, bytes: null), Run(source, earlier));
        Assert.Equal(Run(source, bytes: null), Run(source, bytes));
    }

    /// <summary>What a program prints, compiled from source or read from <paramref name="bytes"/>.</summary>
    private static string Run(string source, byte[]? bytes)
    {
        StringWriter output = new();
        FletHost host = Host(output);
        BytecodeModule module = bytes is null ? Compile(source, "main.flet", host) : FletBytecodeFile.Read(bytes, host);
        using FletVirtualMachine vm = new(module, host);
        Assert.Null(vm.Execute().Error);
        return output.ToString().ReplaceLineEndings("\n");
    }

    /// <summary>Where the section tagged <paramref name="tag"/> starts in a file, or -1.</summary>
    private static int OffsetOfSection(byte[] bytes, byte tag)
    {
        int position = 12;
        while (position < bytes.Length)
        {
            int start = position;
            byte found = bytes[position++];
            int length = 0;
            for (int shift = 0; ; shift += 7)
            {
                byte part = bytes[position++];
                length |= (part & 0x7F) << shift;
                if (part < 0x80)
                    break;
            }
            if (found == tag)
                return start;
            position += length;
        }
        return -1;
    }

    /// <summary>
    /// Corrupted files, a few bytes changed at random: reading either gives a module or refuses with
    /// FLET6001/FLET6003, never another exception and never an allocation beyond the file's size.
    /// </summary>
    [Fact]
    public void ACorruptedFileIsReadOrRefusedButNeverCrashesTheReader()
    {
        FletHost host = Host(TextWriter.Null);
        byte[][] files =
        [
            FletBytecodeFile.Write(Compile(Sample, "main.flet", host), host),
            FletBytecodeFile.Write(Compile(Sample, "main.flet", host), host, new FletBytecodeWriteOptions { Strip = true })
        ];
        Random random = new(20261205);
        int refusals = 0;
        for (int round = 0; round < 4000; round++)
        {
            byte[] bytes = (byte[])files[round % files.Length].Clone();
            int changes = 1 + random.Next(4);
            for (int change = 0; change < changes; change++)
            {
                int at = 12 + random.Next(bytes.Length - 12);
                bytes[at] = random.Next(3) switch
                {
                    0 => (byte)random.Next(256),
                    1 => (byte)(bytes[at] ^ (1 << random.Next(8))),
                    _ => 0xFF
                };
            }
            try
            {
                FletBytecodeFile.Read(bytes, host);
            }
            catch (FletBytecodeFormatException exception)
            {
                Assert.Contains(exception.Code, new[] { "FLET6001", "FLET6003" });
                refusals++;
            }
        }
        Assert.InRange(refusals, 1000, 4000);
    }

    [Fact]
    public void AnotherMajorVersionIsRefusedAndALaterMinorOneIsRead()
    {
        FletHost host = Host(TextWriter.Null);
        byte[] bytes = FletBytecodeFile.Write(Compile(Sample, "main.flet", host), host);
        Assert.Equal("FLBC"u8.ToArray(), bytes[..4]);

        byte[] major = (byte[])bytes.Clone();
        major[4] = 2;
        FletBytecodeFormatException refused = Assert.Throws<FletBytecodeFormatException>(
            () => FletBytecodeFile.Read(major, host));
        Assert.Equal("FLET6002", refused.Code);
        Assert.Contains($"format 2.{FletBytecodeFile.FormatMinor}", refused.Message);

        // A later minor version may add optional sections at the end: this reader skips them.
        byte[] minor = [.. bytes, 0x80 | 0x7F, 3, 1, 2, 3];
        minor[6] = 9;
        Assert.NotNull(FletBytecodeFile.Read(minor, host));

        byte[] required = [.. bytes, 0x7F, 0];
        Assert.Equal("FLET6001", Assert.Throws<FletBytecodeFormatException>(() => FletBytecodeFile.Read(required, host)).Code);

        byte[] notBytecode = "PK\u0003\u0004 not bytecode at all"u8.ToArray();
        Assert.Contains("not a Froglet bytecode file",
            Assert.Throws<FletBytecodeFormatException>(() => FletBytecodeFile.Read(notBytecode, host)).Message);
    }

    [Fact]
    public void ANativeFunctionTheHostDoesNotProvideIsNamedWhenReading()
    {
        FletHost host = Host(TextWriter.Null);
        byte[] bytes = FletBytecodeFile.Write(Compile("include std.env as env;\nprint(env.get(\"HOME\") ?? \"unset\");","main.flet", host), host);

        Assert.Contains("std.env.get", FletBytecodeFile.ReadNativeImports(bytes));
        FletHost bare = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        FletBytecodeFormatException refused = Assert.Throws<FletBytecodeFormatException>(
            () => FletBytecodeFile.Read(bytes, bare));
        Assert.Equal("FLET6003", refused.Code);
        Assert.Contains("'std.env.get', which this host does not provide", refused.Message);
    }

    [Fact]
    public void AModuleWithAnExternCannotBeWritten()
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AllowNativeLibraries(options => options.AddSearchDirectory(Path.GetTempPath()))
            .Build();
        BytecodeModule module = Compile("extern \"m\" fun cos(x: Float): Float\nprint(1);", "main.flet", host);

        FletBytecodeFormatException refused = Assert.Throws<FletBytecodeFormatException>(
            () => FletBytecodeFile.Write(module, host));
        Assert.Equal("FLET6004", refused.Code);
        Assert.Contains("'cos'", refused.Message);
    }

    [Fact]
    public void TheSameModuleAlwaysGivesTheSameBytes()
    {
        FletHost first = Host(TextWriter.Null);
        FletHost second = Host(TextWriter.Null);
        Assert.Equal(
            FletBytecodeFile.Write(Compile(Sample, "main.flet", first), first),
            FletBytecodeFile.Write(Compile(Sample, "main.flet", second), second));
    }

    internal const string Sample = """
        record Point { x: Int, y: Int }
        enum Shape { Circle(Float), Rect(Float, Float) }
        class Counter {
            private var value: Int = 0;
            fun add(amount: Int): Int { this.value = this.value + amount; return this.value; }
        }
        fun area(shape: Shape): Float {
            return match (shape) {
                Shape.Circle(radius) => 3.0 * radius * radius,
                Shape.Rect(width, height) => width * height
            };
        }
        var counter = Counter();
        var items = [1, 2, 3];
        var names = {"a": 1};
        var total = 0;
        for (item in items) { total = counter.add(item); }
        try {
            throw Error("FAILED", "boom");
        }
        catch (error: Error) {
            print(error.code, error.message);
        }
        var width = 4px + 2px;
        print(str(area(Shape.Rect(3.0, 4.0))), str(total), str(Point(x: 1, y: 2).y), str(names["a"]));
        """;

    internal static BytecodeModule Compile(string source, string path, FletHost host)
    {
        FletCompilationResult result = FletCompilation.Create(source, path).Compile(host);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        return result.Module!;
    }

    /// <summary>The standard library, files and the environment; reordered, the native functions get other ids.</summary>
    internal static FletHost Host(TextWriter output, bool reordered = false)
    {
        FletHostBuilder builder = new();
        if (reordered)
        {
            builder.AddModule(new StandardEnvModule()).AddModule(new StandardFsModule())
                .AddModule(new StandardFletModule(output), exposeGlobally: true);
        }
        else
        {
            builder.AddModule(new StandardFletModule(output), exposeGlobally: true)
                .AddModule(new StandardFsModule()).AddModule(new StandardEnvModule());
        }
        return builder.Build();
    }
}
