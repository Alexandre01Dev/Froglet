using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Hosting;
using Froglet.Mods;
using Froglet.Runtime;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

/// <summary>The load-time verifier of untrusted bytecode (FletBytecodeVerifier): what it accepts and what it refuses.</summary>
public sealed class FletBytecodeVerifierTests
{
    /// <summary>Whatever the compiler produces is accepted: the verifier refuses only code it could not have produced.</summary>
    [Theory]
    [MemberData(nameof(FletBytecodeFileTests.CorpusIds), MemberType = typeof(FletBytecodeFileTests))]
    public void EveryCorpusProgramIsAccepted(string id)
    {
        (_, string path, _, _) = CorpusTests.Programs().Single(program => program.Id == id);
        FletHost host = FletBytecodeFileTests.Host(TextWriter.Null);
        BytecodeModule module = FletBytecodeFileTests.Compile(File.ReadAllText(path), path, host);
        Assert.Empty(FletBytecodeVerifier.Verify(module, host, ["std"]));
    }

    [Fact]
    public void TheSampleIsAccepted()
    {
        FletHost host = FletBytecodeFileTests.Host(TextWriter.Null);
        Assert.Empty(FletBytecodeVerifier.Verify(
            FletBytecodeFileTests.Compile(FletBytecodeFileTests.Sample, "main.flet", host), host, ["std"]));
    }

    /// <summary>
    /// Corrupted files that still read: the verifier returns errors and never throws, and whatever it accepts runs
    /// to a result (success or a Froglet error) without any exception reaching the host.
    /// </summary>
    [Fact]
    public void ACorruptedModuleIsRefusedOrRunsWithoutCrashingTheHost()
    {
        FletHost host = FletBytecodeFileTests.Host(TextWriter.Null);
        byte[] original = FletBytecodeFile.Write(
            FletBytecodeFileTests.Compile(FletBytecodeFileTests.Sample, "main.flet", host), host,
            new FletBytecodeWriteOptions { Strip = true });
        Random random = new(5122026);
        int read = 0, refused = 0, ran = 0;
        for (int round = 0; round < 6000; round++)
        {
            byte[] bytes = (byte[])original.Clone();
            int changes = 1 + random.Next(3);
            for (int change = 0; change < changes; change++)
            {
                int at = 12 + random.Next(bytes.Length - 12);
                bytes[at] = random.Next(2) == 0 ? (byte)random.Next(256) : (byte)(bytes[at] ^ (1 << random.Next(8)));
            }
            BytecodeModule module;
            try
            {
                module = FletBytecodeFile.Read(bytes, host);
            }
            catch (FletBytecodeFormatException)
            {
                continue;
            }
            read++;
            if (FletBytecodeVerifier.Verify(module, host, ["std"]).Count > 0)
            {
                refused++;
                continue;
            }
            using FletVirtualMachine vm = new(module, host);
            vm.Execute(new FletExecutionOptions { InstructionBudget = 100_000 });
            ran++;
        }
        Assert.True(read > 500, $"only {read} corrupted files read");
        Assert.True(refused > 100, $"only {refused} refused");
        Assert.True(ran > 0);
    }

    /// <summary>Each instruction of a valid module replaced by every opcode with small operands: never a crash.</summary>
    [Fact]
    public void EveryOpcodeWithOddOperandsIsRefusedOrRunsWithoutCrashingTheHost()
    {
        FletHost host = FletBytecodeFileTests.Host(TextWriter.Null);
        BytecodeModule module = FletBytecodeFileTests.Compile(FletBytecodeFileTests.Sample, "main.flet", host);
        int[] operands = [-1, 0, 1, 2, 3, 1000, int.MaxValue, int.MinValue];
        Random random = new(42);
        int accepted = 0;
        for (int round = 0; round < 3000; round++)
        {
            Instruction[] code = module.Instructions.ToArray();
            int at = random.Next(code.Length);
            code[at] = new Instruction(
                FletBytecodeFile.OpCodeByTag[random.Next(FletBytecodeFile.OpCodeByTag.Length)],
                operands[random.Next(operands.Length)], operands[random.Next(operands.Length)], default);
            BytecodeModule changed = With(module, code);
            if (FletBytecodeVerifier.Verify(changed, host, ["std"]).Count > 0)
                continue;
            accepted++;
            using FletVirtualMachine vm = new(changed, host);
            vm.Execute(new FletExecutionOptions { InstructionBudget = 100_000 });
        }
        Assert.True(accepted > 0);
    }

    [Fact]
    public void ACallIntoACapabilityModuleIsRefusedEvenWhenTheGameListsIt()
    {
        FletHost host = FletBytecodeFileTests.Host(TextWriter.Null);
        BytecodeModule module = FletBytecodeFileTests.Compile(
            "include std.env as env;\nprint(env.get(\"HOME\") ?? \"unset\");", "main.flet", host);

        IReadOnlyList<FletVerificationError> errors = FletBytecodeVerifier.Verify(module, host, ["std", "std.env"]);
        FletVerificationError error = Assert.Single(errors);
        Assert.Equal(FletBytecodeVerifier.ImportCode, error.Code);
        Assert.Contains("'std.env.get'", error.Message);
        Assert.Contains("'env' capability", error.Message);
    }

    [Fact]
    public void ACallIntoAModuleTheGameDoesNotAllowIsRefused()
    {
        FletHost host = FletBytecodeFileTests.Host(TextWriter.Null);
        BytecodeModule module = FletBytecodeFileTests.Compile("print(\"hi\");", "main.flet", host);

        FletVerificationError error = Assert.Single(FletBytecodeVerifier.Verify(module, host, ["game"]));
        Assert.Equal(FletBytecodeVerifier.ImportCode, error.Code);
        Assert.Contains("module 'std' (allowed: game)", error.Message);
        Assert.Empty(FletBytecodeVerifier.Verify(module, host, ["std", "game"]));
    }

    public static TheoryData<string, string> BrokenCode() => new()
    {
        // Popping what the function never pushed would reach the caller's frame.
        { "Pop at the start of a function", "takes 1 value(s) and the stack holds 0" },
        { "a jump out of its function", "outside its function" },
        { "a jump into another stack height", "on one path here and" },
        { "code running off the end of a function", "runs off the end of its function" },
        { "a local past the function's locals", "names local" },
        { "a local in the initializer", "outside a function" },
        { "a constant past the table", "names constant" },
        { "a type name that is not a string", "where a name is expected" },
        { "a call with the wrong argument count", "CallFlet passes" },
        { "a native id past the host's", "names native function" },
        { "a Halt in a function", "Halt anywhere but" },
        { "an extern call", "CallExtern" },
        { "a record with a missing field", "MakeRecord with" }
    };

    [Theory]
    [MemberData(nameof(BrokenCode))]
    public void CodeTheCompilerCouldNotHaveProducedIsRefused(string change, string expected)
    {
        FletHost host = FletBytecodeFileTests.Host(TextWriter.Null);
        BytecodeModule module = FletBytecodeFileTests.Compile(
            "record Point { x: Int, y: Int }\nfun twice(n: Int): Int { return n * 2; }\n" +
            "var p = Point(x: 1, y: 2);\nprint(str(twice(p.x)));",
            "main.flet", host);
        Instruction[] code = module.Instructions.ToArray();
        int function = module.Functions.Single(candidate => candidate.Name == "twice").EntryPoint;
        int initializerEnd = module.Functions.Min(candidate => candidate.EntryPoint) - 1;
        int Find(OpCode opCode) => Array.FindIndex(code, instruction => instruction.OpCode == opCode);
        int stringConstant = module.Constants.ToList().FindIndex(value => value.Kind == FletValueKind.String);
        int integerConstant = module.Constants.ToList().FindIndex(value => value.Kind == FletValueKind.Integer);
        switch (change)
        {
            case "Pop at the start of a function":
                code[function] = new Instruction(OpCode.Pop, default);
                break;
            case "a jump out of its function":
                code[function] = new Instruction(OpCode.Jump, 0, default);
                break;
            case "a jump into another stack height":
                // LoadLocal then Jump back to the function's first instruction: one more value each time round.
                code[function] = new Instruction(OpCode.LoadLocal, 0, default);
                code[function + 1] = new Instruction(OpCode.Jump, function, default);
                break;
            case "code running off the end of a function":
                // The last function returns nowhere: each Return becomes a Pop and the code falls off its end.
                for (int index = function; index < code.Length; index++)
                {
                    if (code[index].OpCode == OpCode.Return)
                        code[index] = new Instruction(OpCode.Pop, default);
                }
                break;
            case "a local past the function's locals":
                code[function] = new Instruction(OpCode.LoadLocal, 99, default);
                break;
            case "a local in the initializer":
                code[0] = new Instruction(OpCode.LoadLocal, 0, default);
                break;
            case "a constant past the table":
                code[Find(OpCode.LoadConstant)] = new Instruction(OpCode.LoadConstant, module.Constants.Count, default);
                break;
            case "a type name that is not a string":
                code[Find(OpCode.CheckType)] = new Instruction(OpCode.CheckType, integerConstant, default);
                break;
            case "a call with the wrong argument count":
                int call = Find(OpCode.CallFlet);
                code[call] = code[call] with { Operand2 = 3 };
                break;
            case "a native id past the host's":
                int native = Find(OpCode.CallNative);
                code[native] = code[native] with { Operand = host.GetFunctionCount() };
                break;
            case "a Halt in a function":
                code[function] = new Instruction(OpCode.Halt, default);
                break;
            case "an extern call":
                code[function] = new Instruction(OpCode.CallExtern, 0, 1, default);
                break;
            case "a record with a missing field":
                int make = Find(OpCode.MakeRecord);
                code[make] = code[make] with { Operand2 = 1 };
                break;
        }
        Assert.True(stringConstant >= 0 && integerConstant >= 0 && initializerEnd > 0);

        IReadOnlyList<FletVerificationError> errors = FletBytecodeVerifier.Verify(With(module, code), host, ["std"]);
        Assert.Contains(errors, error => error.Code == FletBytecodeVerifier.CodeCode && error.Message.Contains(expected));
    }

    [Fact]
    public void TablesThatDoNotHoldAreRefusedBeforeTheCode()
    {
        FletHost host = FletBytecodeFileTests.Host(TextWriter.Null);
        BytecodeModule module = FletBytecodeFileTests.Compile(FletBytecodeFileTests.Sample, "main.flet", host);
        FletFunction[] functions = module.Functions.ToArray();
        functions[^1] = functions[^1] with { EntryPoint = module.Instructions.Count + 5 };
        BytecodeModule changed = new(
            module.Sources.ToArray(), module.Constants.ToArray(), module.Instructions.ToArray(),
            module.GlobalNames.ToArray(), module.ExportedGlobals.ToArray(), functions, module.Classes.ToArray(),
            module.Enums.ToArray(), module.Records.ToArray(), module.EventHandlers.ToArray());

        FletVerificationError error = Assert.Single(FletBytecodeVerifier.Verify(changed, host, ["std"]));
        Assert.Equal(FletBytecodeVerifier.TableCode, error.Code);
        Assert.Contains("entry points increase", error.Message);
        FletVerificationException thrown = Assert.Throws<FletVerificationException>(
            () => FletBytecodeVerifier.EnsureValid(changed, host, ["std"]));
        Assert.Equal(error.Message, thrown.Errors.Single().Message);
    }

    internal static BytecodeModule With(BytecodeModule module, Instruction[] code) => new(
        module.Sources.ToArray(), module.Constants.ToArray(), code, module.GlobalNames.ToArray(),
        module.ExportedGlobals.ToArray(), module.Functions.ToArray(), module.Classes.ToArray(), module.Enums.ToArray(),
        module.Records.ToArray(), module.EventHandlers.ToArray());
}
