using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Mods;
using Froglet.Runtime;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Every refusal of the load-time verifier (FletBytecodeVerifier), on a module built by hand so that each check is
/// reached alone: the exact error, where it is reported, and that what is just inside each bound is accepted. Each
/// opcode's stack effect is pinned by a path that joins another one.
/// </summary>
public sealed class FletBytecodeVerifierRefusalTests
{
    private const int Null = 0, Name = 1, Seven = 2;
    private const int Two = 0, ClosureGlobal = 1, ClosureLocal = 2, ClosureUpvalue = 3, ClosureLocal1 = 4,
        ClosureUpvalue1 = 5, Probe = 6;

    private static readonly FletHost Host = FletBytecodeFileTests.Host(TextWriter.Null);

    // ───────────────────────────── the module ─────────────────────────────

    /// <summary>
    /// A module that holds: constants null, "name", 7; globals g0, g1; functions two(a, b), five closures and the
    /// probe (one parameter, three locals, local 2 captured, one upvalue), the probe last so its code is the test's;
    /// classes Box (concrete), Shape (abstract), Face (an interface); enum Shape { Dot, Circle(Int) }; record Pair.
    /// </summary>
    private sealed class Module
    {
        public List<FletValue> Constants = [FletValue.Null, FletValue.FromString("name"), FletValue.FromInteger(7)];
        public List<string> Globals = ["g0", "g1"];
        public List<FletExportedGlobal> Exported = [];
        public Instruction[] Initializer = [I(OpCode.Halt)];
        public Instruction[] ProbeCode = [I(OpCode.LoadConstant, Null), I(OpCode.Return)];
        public Func<List<FletFunction>, List<FletFunction>> Functions = functions => functions;
        public List<FletClass> Classes =
        [
            Class(0, "Box"),
            Class(1, "Shape") with { IsAbstract = true },
            Class(2, "Face") with { IsInterface = true }
        ];
        public List<FletEnumDefinition> Enums =
            [new(0, "Shape", [new FletEnumVariantDefinition("Dot", []), new FletEnumVariantDefinition("Circle", ["Int"])])];
        public List<FletRecordDefinition> Records =
            [new(0, "Pair", [new FletRecordFieldDefinition("a", "Int"), new FletRecordFieldDefinition("b", "Int")])];
        public List<FletEventHandler> Handlers = [];
        public List<FletExternFunction> Externs = [];

        /// <summary>Where the probe's code starts.</summary>
        public int ProbeStart => Initializer.Length + 2 * Probe;

        public BytecodeModule Build()
        {
            // Each function but the probe is two instructions long: LoadConstant null (or its upvalue), Return.
            List<Instruction> code = [.. Initializer];
            List<FletFunction> functions = [];
            void Add(string name, int parameters, int locals, FletCapture[]? captures = null, int[]? capturedLocals = null)
            {
                functions.Add(new FletFunction(name, code.Count,
                    Enumerable.Range(0, parameters).Select(index => new FletParameterInfo($"p{index}", null)).ToArray(),
                    locals, null) { Captures = captures ?? [], CapturedLocals = capturedLocals ?? [] });
            }
            Add("two", 2, 2);
            code.AddRange([I(OpCode.LoadLocal, 0), I(OpCode.Return)]);
            foreach ((string name, FletCapture capture) in new[]
                     {
                         ("closureGlobal", new FletCapture(FletCaptureSource.Global, 0)),
                         ("closureLocal", new FletCapture(FletCaptureSource.Local, 2)),
                         ("closureUpvalue", new FletCapture(FletCaptureSource.Upvalue, 0)),
                         ("closureLocal1", new FletCapture(FletCaptureSource.Local, 1)),
                         ("closureUpvalue1", new FletCapture(FletCaptureSource.Upvalue, 1))
                     })
            {
                Add(name, 0, 0, [capture]);
                code.AddRange([I(OpCode.LoadConstant, Null), I(OpCode.Return)]);
            }
            Add("probe", 1, 3, [new FletCapture(FletCaptureSource.Global, 1)], [2]);
            code.AddRange(ProbeCode);
            return new BytecodeModule([SourceText.From("", "main.flet")], [.. Constants], [.. code], [.. Globals],
                [.. Exported], [.. Functions(functions)], [.. Classes], [.. Enums], [.. Records], [.. Handlers],
                Externs.Count == 0 ? null : [.. Externs]);
        }
    }

    private static FletClass Class(int id, string name) => new(id, name, false, false, false, null, [], [], [], [], [],
        null, [], [], false);

    private static Instruction I(OpCode opCode, int operand = 0, int operand2 = 0) => new(opCode, operand, operand2, default);

    private static IReadOnlyList<FletVerificationError> Verify(Module module, IReadOnlyCollection<string>? allowed = null) =>
        FletBytecodeVerifier.Verify(module.Build(), Host, allowed);

    private static IReadOnlyList<FletVerificationError> VerifyProbe(params Instruction[] code) =>
        Verify(new Module { ProbeCode = code });

    private static Instruction[] Push(int count) => Enumerable.Repeat(I(OpCode.LoadConstant, Null), count).ToArray();

    private static Instruction[] Pop(int count) => Enumerable.Repeat(I(OpCode.Pop), count).ToArray();

    private static readonly Instruction[] End = [I(OpCode.LoadConstant, Null), I(OpCode.Return)];

    private static FletVerificationError Code(int instruction, string message) =>
        new(FletBytecodeVerifier.CodeCode, message, instruction);

    private static FletVerificationError Table(string message) => new(FletBytecodeVerifier.TableCode, message);

    private static int ProbeStart => new Module().ProbeStart;

    [Fact]
    public void TheModuleAsBuiltIsAccepted()
    {
        Assert.Empty(Verify(new Module()));
        FletBytecodeVerifier.EnsureValid(new Module().Build(), Host, ["std"]);
    }

    // ───────────────────────────── each opcode's stack effect ─────────────────────────────

    public static TheoryData<OpCode, int, int, int, int> StackEffects()
    {
        TheoryData<OpCode, int, int, int, int> data = new()
        {
            { OpCode.LoadConstant, Name, 0, 0, 1 },
            { OpCode.LoadGlobal, 1, 0, 0, 1 },
            { OpCode.CreateGlobalReference, 1, 0, 0, 1 },
            { OpCode.StoreGlobal, 1, 0, 1, 0 },
            { OpCode.LoadLocal, 2, 0, 0, 1 },
            { OpCode.CreateLocalReference, 2, 0, 0, 1 },
            { OpCode.StoreLocal, 2, 0, 1, 0 },
            { OpCode.CreateObjectFieldReference, 0, 2, 1, 1 },
            { OpCode.GetObjectField, 0, 2, 1, 1 },
            { OpCode.SetObjectField, 0, 2, 2, 1 },
            { OpCode.InitializeObjectField, 0, 2, 2, 1 },
            { OpCode.CreateNativePropertyReference, Name, 0, 1, 1 },
            { OpCode.GetNativeProperty, Name, 0, 1, 1 },
            { OpCode.CheckType, Name, 0, 1, 1 },
            { OpCode.TypeIs, Name, 0, 1, 1 },
            { OpCode.CastType, Name, 0, 1, 1 },
            { OpCode.Duplicate, 0, 0, 1, 2 },
            { OpCode.Pop, 0, 0, 1, 0 },
            { OpCode.SetIndex, 0, 0, 3, 1 },
            { OpCode.GetIterationItem, 0, 0, 3, 1 },
            { OpCode.SliceList, 0, 0, 4, 1 },
            { OpCode.CreateFuture, 0, 0, 0, 1 },
            { OpCode.CompletedFuture, 0, 0, 1, 1 },
            { OpCode.CompletedFuture, 1, 0, 1, 1 },
            { OpCode.LeaveTry, 0, 0, 0, 0 },
            { OpCode.LeaveCatch, 0, 0, 0, 0 },
            { OpCode.CallFlet, Two, 2, 2, 1 },
            { OpCode.CallObjectMethod, Name, 2, 3, 1 },
            { OpCode.CallNativeMethod, Name, 0, 1, 1 },
            { OpCode.CallValue, 0, 3, 4, 1 },
            { OpCode.CreateObject, 0, 0, 0, 1 },
            { OpCode.CreateError, 1, 0, 1, 1 },
            { OpCode.CreateError, 2, 0, 2, 1 },
            { OpCode.CreateList, 3, 0, 3, 1 },
            { OpCode.CreateList, 0, 0, 0, 1 },
            { OpCode.CreateMap, 2, 0, 4, 1 },
            { OpCode.MakeClosure, ClosureGlobal, 0, 0, 1 },
            { OpCode.MakeClosure, ClosureLocal, 0, 0, 1 },
            { OpCode.MakeClosure, ClosureUpvalue, 0, 0, 1 },
            { OpCode.LoadUpvalue, 0, 0, 0, 1 },
            { OpCode.CreateUpvalueReference, 0, 0, 0, 1 },
            { OpCode.StoreUpvalue, 0, 0, 1, 0 },
            { OpCode.FreshLocalCell, 2, 0, 0, 0 },
            { OpCode.FreshGlobalCell, 1, 0, 0, 0 },
            { OpCode.MakeEnum, 0, 1, 1, 1 },
            { OpCode.MakeEnum, 0, 0, 0, 1 },
            { OpCode.IsEnumVariant, 0, 1, 1, 1 },
            { OpCode.GetEnumPayload, 0, 0, 1, 1 },
            { OpCode.MakeRecord, 0, 2, 2, 1 },
            { OpCode.CopyRecord, 0, 0, 1, 1 },
            { OpCode.GetRecordField, 1, 0, 1, 1 },
            { OpCode.UpdateRecordField, 1, 0, 2, 1 },
            { OpCode.CreateCollection, (int)FletValueKind.PersistentList, 1, 1, 1 },
            { OpCode.CreateCollection, (int)FletValueKind.PersistentMap, 1, 1, 1 }
        };
        foreach (OpCode opCode in new[]
                 {
                     OpCode.CreateIndexReference, OpCode.StoreReference, OpCode.Add, OpCode.Subtract, OpCode.Multiply,
                     OpCode.Divide, OpCode.Remainder, OpCode.Equal, OpCode.NotEqual, OpCode.Less, OpCode.LessOrEqual,
                     OpCode.Greater, OpCode.GreaterOrEqual, OpCode.GetIndex, OpCode.GetIterationCount
                 })
            data.Add(opCode, 0, 0, 2, 1);
        foreach (OpCode opCode in new[] { OpCode.StoreReferenceDiscard, OpCode.AppendChildren, OpCode.CompleteFuture, OpCode.FutureThen })
            data.Add(opCode, 0, 0, 2, 0);
        foreach (OpCode opCode in new[]
                 {
                     OpCode.LoadReference, OpCode.CopyValue, OpCode.Negate, OpCode.Not, OpCode.ToBoolean,
                     OpCode.GetIterationVersion, OpCode.CheckRangeStep
                 })
            data.Add(opCode, 0, 0, 1, 1);
        foreach (FletValueKind kind in new[]
                 {
                     FletValueKind.Set, FletValueKind.Deque, FletValueKind.PriorityQueue, FletValueKind.PersistentList,
                     FletValueKind.PersistentMap, FletValueKind.SortedSet, FletValueKind.SortedMap, FletValueKind.SlotMap
                 })
            data.Add(OpCode.CreateCollection, (int)kind, 0, 0, 1);
        return data;
    }

    /// <summary>
    /// The instruction on one path of a branch, the values it should leave pushed on the other: the two meet, so the
    /// verifier's count of what the instruction takes and leaves must be this one; and one value fewer than it takes
    /// is refused where it stands.
    /// </summary>
    [Theory]
    [MemberData(nameof(StackEffects))]
    public void EachOpcodeTakesAndLeavesItsValues(OpCode opCode, int operand, int operand2, int pops, int pushes)
    {
        int start = ProbeStart;
        List<Instruction> joined = [I(OpCode.LoadConstant, Null), default, .. Push(pops), I(opCode, operand, operand2), default];
        int other = start + joined.Count;
        joined.AddRange(Push(pushes));
        int join = start + joined.Count;
        joined.AddRange(End);
        joined[1] = I(OpCode.JumpIfFalse, other);
        joined[2 + pops + 1] = I(OpCode.Jump, join);
        Assert.Empty(VerifyProbe([.. joined]));

        if (pops == 0)
            return;
        IReadOnlyList<FletVerificationError> errors = VerifyProbe([.. Push(pops - 1), I(opCode, operand, operand2), .. End]);
        Assert.Equal([Code(start + pops - 1, $"{opCode} takes {pops} value(s) and the stack holds {pops - 1}.")], errors);
    }

    [Fact]
    public void ANativeCallTakesItsArgumentsAndLeavesItsResult()
    {
        (int id, NativeFunctionDescriptor native) = Natives().First(pair => pair.Native.MinimumArguments >= 1);
        int count = native.MinimumArguments;
        EachOpcodeTakesAndLeavesItsValues(OpCode.CallNative, id, count, count, 1);
    }

    // ───────────────────────────── operands ─────────────────────────────

    public static TheoryData<OpCode, int, int, int, string> BadOperands()
    {
        string kind(FletValueKind value) => ((int)value).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new TheoryData<OpCode, int, int, int, string>
        {
            { OpCode.LoadConstant, 3, 0, 0, "LoadConstant names constant 3 of 3." },
            { OpCode.LoadConstant, -1, 0, 0, "LoadConstant names constant -1 of 3." },
            { OpCode.CheckType, Seven, 0, 1, "CheckType names constant 2, a Integer, where a name is expected." },
            { OpCode.TypeIs, Null, 0, 1, "TypeIs names constant 0, a Null, where a name is expected." },
            { OpCode.CastType, 3, 0, 1, "CastType names constant 3 of 3." },
            { OpCode.GetNativeProperty, Seven, 0, 1, "GetNativeProperty names constant 2, a Integer, where a name is expected." },
            { OpCode.CreateNativePropertyReference, -1, 0, 1, "CreateNativePropertyReference names constant -1 of 3." },
            { OpCode.LoadGlobal, 2, 0, 0, "LoadGlobal names global 2 of 2." },
            { OpCode.CreateGlobalReference, -1, 0, 0, "CreateGlobalReference names global -1 of 2." },
            { OpCode.StoreGlobal, 2, 0, 1, "StoreGlobal names global 2 of 2." },
            { OpCode.FreshGlobalCell, 2, 0, 0, "FreshGlobalCell names global 2 of 2." },
            { OpCode.LoadLocal, 3, 0, 0, "LoadLocal names local 3 of 3." },
            { OpCode.CreateLocalReference, -1, 0, 0, "CreateLocalReference names local -1 of 3." },
            { OpCode.StoreLocal, 3, 0, 1, "StoreLocal names local 3 of 3." },
            { OpCode.FreshLocalCell, 1, 0, 0, "FreshLocalCell of local 1, which no closure captures." },
            { OpCode.LoadUpvalue, 1, 0, 0, "LoadUpvalue names upvalue 1 of 1." },
            { OpCode.CreateUpvalueReference, -1, 0, 0, "CreateUpvalueReference names upvalue -1 of 1." },
            { OpCode.StoreUpvalue, 1, 0, 1, "StoreUpvalue names upvalue 1 of 1." },
            { OpCode.GetObjectField, -1, 0, 1, "GetObjectField takes a count of -1." },
            { OpCode.CreateObjectFieldReference, 0, 3, 1, "CreateObjectFieldReference names class 3 of 3." },
            { OpCode.SetObjectField, -1, 0, 2, "SetObjectField takes a count of -1." },
            { OpCode.InitializeObjectField, 0, -1, 2, "InitializeObjectField names class -1 of 3." },
            { OpCode.CompletedFuture, 2, 0, 1, "CompletedFuture with 2: 0 (Ok) or 1 (Err)." },
            { OpCode.CompletedFuture, -1, 0, 1, "CompletedFuture with -1: 0 (Ok) or 1 (Err)." },
            { OpCode.Throw, 2, 0, 1, "Throw with 2: 0 (the value) or 1 (rethrow)." },
            { OpCode.CallFlet, 7, 0, 0, "CallFlet names function 7 of 7." },
            { OpCode.CallFlet, Two, 1, 1, "CallFlet passes 1 argument(s) to 'two', which takes 2." },
            { OpCode.CallFlet, Two, 3, 3, "CallFlet passes 3 argument(s) to 'two', which takes 2." },
            { OpCode.CallFlet, ClosureGlobal, 0, 0, "CallFlet passes 0 argument(s) to 'closureGlobal', which takes 0 and is a closure." },
            { OpCode.CallObjectMethod, Seven, 0, 1, "CallObjectMethod names constant 2, a Integer, where a name is expected." },
            { OpCode.CallObjectMethod, Name, -1, 0, "CallObjectMethod takes a count of -1." },
            { OpCode.CallNativeMethod, Name, 65537, 0, "CallNativeMethod takes a count of 65537." },
            { OpCode.CallValue, 0, -1, 0, "CallValue takes a count of -1." },
            { OpCode.CallNative, -1, 0, 0, $"CallNative names native function -1 of {Host.GetFunctionCount()}." },
            { OpCode.CallNative, Host.GetFunctionCount(), 0, 0, $"CallNative names native function {Host.GetFunctionCount()} of {Host.GetFunctionCount()}." },
            { OpCode.CallNative, 0, -1, 0, "CallNative takes a count of -1." },
            { OpCode.CreateObject, 3, 0, 0, "CreateObject names class 3 of 3." },
            { OpCode.CreateObject, 1, 0, 0, "CreateObject of 'Shape', which is abstract or an interface." },
            { OpCode.CreateObject, 2, 0, 0, "CreateObject of 'Face', which is abstract or an interface." },
            { OpCode.CreateError, 0, 0, 0, "CreateError from 0 value(s): 1 or 2." },
            { OpCode.CreateError, 3, 0, 3, "CreateError from 3 value(s): 1 or 2." },
            { OpCode.CreateList, -1, 0, 0, "CreateList takes a count of -1." },
            { OpCode.CreateList, 65537, 0, 0, "CreateList takes a count of 65537." },
            { OpCode.CreateMap, 32769, 0, 0, "CreateMap takes a count of 32769." },
            { OpCode.CreateMap, -1, 0, 0, "CreateMap takes a count of -1." },
            { OpCode.MakeClosure, 7, 0, 0, "MakeClosure names function 7 of 7." },
            { OpCode.MakeClosure, ClosureLocal1, 0, 0, "MakeClosure of 'closureLocal1' captures Local 1, which the creating frame does not hold." },
            { OpCode.MakeClosure, ClosureUpvalue1, 0, 0, "MakeClosure of 'closureUpvalue1' captures Upvalue 1, which the creating frame does not hold." },
            { OpCode.MakeEnum, 1, 0, 0, "MakeEnum names enum 1 of 1." },
            { OpCode.MakeEnum, 0, 2, 0, "MakeEnum names variant 2 of 2." },
            { OpCode.IsEnumVariant, -1, 0, 1, "IsEnumVariant names enum -1 of 1." },
            { OpCode.IsEnumVariant, 0, 2, 1, "IsEnumVariant names variant 2 of 2." },
            { OpCode.GetEnumPayload, -1, 0, 1, "GetEnumPayload takes a count of -1." },
            { OpCode.MakeRecord, 1, 2, 2, "MakeRecord names record 1 of 1." },
            { OpCode.MakeRecord, 0, 1, 1, "MakeRecord with 1 field(s) for 'Pair', which has 2." },
            { OpCode.MakeRecord, 0, 3, 3, "MakeRecord with 3 field(s) for 'Pair', which has 2." },
            { OpCode.CopyRecord, 1, 0, 1, "CopyRecord names record 1 of 1." },
            { OpCode.GetRecordField, 2, 0, 1, "GetRecordField names field 2 of 2." },
            { OpCode.GetRecordField, 0, 1, 1, "GetRecordField names record 1 of 1." },
            { OpCode.UpdateRecordField, -1, 0, 2, "UpdateRecordField names field -1 of 2." },
            { OpCode.CreateCollection, (int)FletValueKind.List, 0, 0, $"CreateCollection of kind {kind(FletValueKind.List)} from 0 value(s)." },
            { OpCode.CreateCollection, (int)FletValueKind.Set, 1, 1, $"CreateCollection of kind {kind(FletValueKind.Set)} from 1 value(s)." },
            { OpCode.CreateCollection, (int)FletValueKind.SlotMap, 1, 1, $"CreateCollection of kind {kind(FletValueKind.SlotMap)} from 1 value(s)." },
            { OpCode.CreateCollection, (int)FletValueKind.PersistentMap, 2, 2, $"CreateCollection of kind {kind(FletValueKind.PersistentMap)} from 2 value(s)." },
            { OpCode.CreateCollection, (int)FletValueKind.PersistentList, -1, 0, $"CreateCollection of kind {kind(FletValueKind.PersistentList)} from -1 value(s)." },
            { OpCode.CallExtern, 0, 0, 0, "CallExtern: a mod may not call native libraries." },
            { (OpCode)255, 0, 0, 0, "opcode 255 is not known to this verifier." }
        };
    }

    /// <summary>
    /// A bad operand is refused at its instruction and its path stops there: the Pops after it would take more than
    /// the instruction could have left, so a verifier that went on would report a second error.
    /// </summary>
    [Theory]
    [MemberData(nameof(BadOperands))]
    public void ABadOperandIsRefusedWhereItStandsAndItsPathStops(OpCode opCode, int operand, int operand2, int before, string message)
    {
        IReadOnlyList<FletVerificationError> errors =
            VerifyProbe([.. Push(before), I(opCode, operand, operand2), .. Pop(3), .. End]);
        Assert.Equal([Code(ProbeStart + before, message)], errors);
    }

    public static TheoryData<OpCode, int, string> FrameOnly() => new()
    {
        { OpCode.LoadLocal, 0, "LoadLocal outside a function: the initializer has no frame." },
        { OpCode.CreateLocalReference, 0, "CreateLocalReference outside a function: the initializer has no frame." },
        { OpCode.StoreLocal, 1, "StoreLocal outside a function: the initializer has no frame." },
        { OpCode.LoadUpvalue, 0, "LoadUpvalue outside a function: the initializer has no frame." },
        { OpCode.CreateUpvalueReference, 0, "CreateUpvalueReference outside a function: the initializer has no frame." },
        { OpCode.StoreUpvalue, 1, "StoreUpvalue outside a function: the initializer has no frame." },
        { OpCode.FreshLocalCell, 0, "FreshLocalCell outside a function: the initializer has no frame." },
        { OpCode.Return, 1, "Return outside a function: the initializer has no frame." },
        { OpCode.MakeClosure, 0, "MakeClosure of 'closureLocal' captures Local 2, which the creating frame does not hold." },
        { OpCode.MakeClosure, 1, "MakeClosure of 'closureUpvalue' captures Upvalue 0, which the creating frame does not hold." }
    };

    [Theory]
    [MemberData(nameof(FrameOnly))]
    public void TheInitializerHasNoFrame(OpCode opCode, int before, string message)
    {
        int operand = opCode == OpCode.MakeClosure ? (before == 0 ? ClosureLocal : ClosureUpvalue) : 0;
        Module module = new() { Initializer = [.. Push(before), I(opCode, operand), .. Pop(3), I(OpCode.Halt)] };
        Assert.Equal([Code(before, message)], Verify(module));
        Assert.Empty(Verify(new Module { Initializer = [I(OpCode.MakeClosure, ClosureGlobal), I(OpCode.Pop), I(OpCode.Halt)] }));
    }

    [Fact]
    public void CountsAreBoundedJustAtTheirLimits()
    {
        int start = ProbeStart;
        // A count at the limit is no count error: the values it takes are then missing.
        Assert.Equal([Code(start, "CreateMap takes 65536 value(s) and the stack holds 0.")],
            VerifyProbe([I(OpCode.CreateMap, FletBytecodeVerifier.MaximumStackDepth / 2), .. End]));
        Assert.Equal([Code(start, "CreateList takes 65536 value(s) and the stack holds 0.")],
            VerifyProbe([I(OpCode.CreateList, FletBytecodeVerifier.MaximumStackDepth), .. End]));
        Assert.Equal([Code(start, "GetEnumPayload takes 1 value(s) and the stack holds 0.")],
            VerifyProbe([I(OpCode.GetEnumPayload, int.MaxValue), .. End]));
        Assert.Equal([Code(start, "GetObjectField takes 1 value(s) and the stack holds 0.")],
            VerifyProbe([I(OpCode.GetObjectField, int.MaxValue, 0), .. End]));
    }

    // ───────────────────────────── native calls ─────────────────────────────

    private static IEnumerable<(int Id, NativeFunctionDescriptor Native)> Natives() =>
        Enumerable.Range(0, Host.GetFunctionCount()).Select(id => (id, Host.GetFunction(id)))
            .Where(pair => pair.Item2.ModuleName == "std");

    [Fact]
    public void ANativeCallPassesBetweenItsMinimumAndItsMaximum()
    {
        int start = ProbeStart;
        (int bounded, NativeFunctionDescriptor native) = Natives()
            .First(pair => pair.Native.MinimumArguments >= 1 && pair.Native.MaximumArguments >= pair.Native.MinimumArguments);
        int minimum = native.MinimumArguments, maximum = native.MaximumArguments;
        Assert.Empty(VerifyProbe([.. Push(minimum), I(OpCode.CallNative, bounded, minimum), .. End]));
        Assert.Empty(VerifyProbe([.. Push(maximum), I(OpCode.CallNative, bounded, maximum), .. End]));
        Assert.Equal([Code(start + minimum - 1, $"CallNative passes {minimum - 1} argument(s) to '{native.QualifiedName}'.")],
            VerifyProbe([.. Push(minimum - 1), I(OpCode.CallNative, bounded, minimum - 1), .. Pop(3), .. End]));
        Assert.Equal([Code(start + maximum + 1, $"CallNative passes {maximum + 1} argument(s) to '{native.QualifiedName}'.")],
            VerifyProbe([.. Push(maximum + 1), I(OpCode.CallNative, bounded, maximum + 1), .. Pop(3), .. End]));

        // A native that takes nothing takes nothing; a variadic one (its maximum int.MaxValue) takes any number.
        // (The count is checked before the module: one of std.fs or std.env serves as well.)
        (int none, NativeFunctionDescriptor empty) = Enumerable.Range(0, Host.GetFunctionCount())
            .Select(id => (id, Host.GetFunction(id))).First(pair => pair.Item2.MaximumArguments == 0);
        Assert.Equal([Code(start + 1, $"CallNative passes 1 argument(s) to '{empty.QualifiedName}'.")],
            VerifyProbe([.. Push(1), I(OpCode.CallNative, none, 1), .. Pop(3), .. End]));
        (int variadic, NativeFunctionDescriptor any) = Natives().First(pair => pair.Native.MaximumArguments == int.MaxValue);
        int many = any.MinimumArguments + 40;
        Assert.Empty(VerifyProbe([.. Push(many), I(OpCode.CallNative, variadic, many), .. End]));
    }

    [Fact]
    public void ARefusedImportIsReportedOnceAndItsListIsSorted()
    {
        (int id, NativeFunctionDescriptor native) = Natives().First(pair => pair.Native.MinimumArguments == 0);
        Module module = new()
        {
            ProbeCode = [I(OpCode.CallNative, id, 0), I(OpCode.Pop), I(OpCode.CallNative, id, 0), I(OpCode.Return)]
        };
        FletVerificationError error = Assert.Single(Verify(module, ["zeta", "alpha"]));
        Assert.Equal(new FletVerificationError(FletBytecodeVerifier.ImportCode,
            $"the code calls '{native.QualifiedName}', and the game does not let mods use module 'std' (allowed: alpha, zeta).",
            module.ProbeStart), error);
        Assert.Empty(Verify(module));
        Assert.Empty(Verify(module, ["std"]));
    }

    [Fact]
    public void ACapabilityModuleIsRefusedWhateverTheGameAllows()
    {
        int id = Enumerable.Range(0, Host.GetFunctionCount())
            .First(candidate => Host.GetFunction(candidate).QualifiedName == "std.env.get");
        Module module = new() { ProbeCode = [.. Push(1), I(OpCode.CallNative, id, 1), I(OpCode.Return)] };
        FletVerificationError error = Assert.Single(Verify(module));
        Assert.Equal(new FletVerificationError(FletBytecodeVerifier.ImportCode,
            "the code calls 'std.env.get', of module 'std.env', which needs the 'env' capability: a mod reaches the " +
            "world only through the game's API.", module.ProbeStart + 1), error);
    }

    // ───────────────────────────── control flow ─────────────────────────────

    /// <summary>A valid instruction lets its path go on: what comes after it is still checked.</summary>
    [Theory]
    [InlineData(OpCode.CreateFuture, 0)]
    [InlineData(OpCode.LeaveTry, 0)]
    [InlineData(OpCode.LeaveCatch, 0)]
    [InlineData(OpCode.CreateObject, 0)]
    [InlineData(OpCode.FreshLocalCell, 2)]
    public void AValidInstructionLetsItsPathBeCheckedOn(OpCode opCode, int operand)
    {
        int start = ProbeStart;
        int end = start + 3;
        Assert.Equal([Code(start + 1, $"a jump to {end}, outside its function ({start}..{end - 1}).")],
            VerifyProbe(I(opCode, operand), I(OpCode.Jump, end), I(OpCode.Return)));
    }

    [Fact]
    public void TheBodyOfATryIsCheckedAsWellAsItsHandler()
    {
        // EnterTry goes on into the body and to the handler, which starts with the error caught on the stack.
        int start = ProbeStart;
        int end = start + 3;
        Assert.Equal([Code(start + 1, $"a jump to {end}, outside its function ({start}..{end - 1}).")],
            VerifyProbe(I(OpCode.EnterTry, start + 2, Name), I(OpCode.Jump, end), I(OpCode.Return)));
    }

    [Fact]
    public void JumpsStayInsideTheirFunction()
    {
        int start = ProbeStart;
        int end = start + 3;
        Assert.Equal([Code(start + 1, $"a jump to {end}, outside its function ({start}..{end - 1}).")],
            VerifyProbe(I(OpCode.LoadConstant, Null), I(OpCode.Jump, end), I(OpCode.Return)));
        Assert.Equal([Code(start + 2, $"a jump to {start - 1}, outside its function ({start}..{end}).")],
            VerifyProbe(I(OpCode.LoadConstant, Null), I(OpCode.LoadConstant, Null), I(OpCode.JumpIfFalse, start - 1),
                I(OpCode.Return)));
        // The last instruction may be the target; the one after it may not.
        Assert.Empty(VerifyProbe(I(OpCode.LoadConstant, Null), I(OpCode.Jump, end - 1), I(OpCode.Return)));
        Assert.Empty(VerifyProbe(I(OpCode.Jump, start + 2), I(OpCode.Pop), I(OpCode.LoadConstant, Null), I(OpCode.Return)));
    }

    [Fact]
    public void CodeThatRunsOffTheEndOfItsFunctionIsRefused()
    {
        int start = ProbeStart;
        Assert.Equal([Code(start + 1, "the code runs off the end of its function.")],
            VerifyProbe(I(OpCode.LoadConstant, Null), I(OpCode.Pop)));
        Assert.Equal([Code(start + 1, "the code runs off the end of its function.")],
            VerifyProbe(I(OpCode.LoadConstant, Null), I(OpCode.JumpIfFalse, start)));
        Assert.Equal([Code(0, "the code runs off the end of its function.")],
            Verify(new Module { Initializer = [I(OpCode.LoadConstant, Null)] }));
    }

    [Fact]
    public void PathsMeetWithTheSameStack()
    {
        int start = ProbeStart;
        // The branch leaves one value more on its taken path than on the path that falls through.
        Instruction[] code =
        [
            I(OpCode.LoadConstant, Null), I(OpCode.LoadConstant, Null), I(OpCode.JumpIfFalse, start + 4),
            I(OpCode.Pop), I(OpCode.LoadConstant, Null), I(OpCode.Return)
        ];
        FletVerificationError error = Assert.Single(VerifyProbe(code));
        Assert.Equal(start + 4, error.Instruction);
        Assert.Contains(error.Message, new[]
        {
            "the stack holds 0 value(s) on one path here and 1 on another.",
            "the stack holds 1 value(s) on one path here and 0 on another."
        });
    }

    [Fact]
    public void ALoopThatKeepsItsStackIsAccepted()
    {
        int start = ProbeStart;
        // Its head is reached twice with an empty stack: once is enough to check it.
        Assert.Empty(VerifyProbe([I(OpCode.LoadConstant, Null), I(OpCode.JumpIfFalse, start), .. End]));
        Assert.Empty(VerifyProbe(I(OpCode.LoadConstant, Null), I(OpCode.Pop), I(OpCode.Jump, start)));
    }

    [Fact]
    public void AHandlerStartsWithTheErrorOnTheStack()
    {
        int start = ProbeStart;
        Instruction[] code =
        [
            I(OpCode.EnterTry, start + 4, Name), I(OpCode.LeaveTry), I(OpCode.LoadConstant, Null), I(OpCode.Return),
            I(OpCode.Return)
        ];
        Assert.Empty(VerifyProbe(code));
        // The handler takes the error and one more value: there is no such value.
        code[4] = I(OpCode.Add);
        Assert.Equal([Code(start + 4, "Add takes 2 value(s) and the stack holds 1.")], VerifyProbe(code));
        Assert.Equal([Code(start, "EnterTry names constant 2, a Integer, where a name is expected.")],
            VerifyProbe(I(OpCode.EnterTry, start + 2, Seven), I(OpCode.LeaveTry), I(OpCode.LoadConstant, Null), I(OpCode.Return)));
        Assert.Equal([Code(start, $"a jump to {start + 9}, outside its function ({start}..{start + 3}).")],
            VerifyProbe(I(OpCode.EnterTry, start + 9, Name), I(OpCode.LeaveTry), I(OpCode.LoadConstant, Null), I(OpCode.Return)));
    }

    [Fact]
    public void ThrowReturnAndHaltEndAPath()
    {
        int start = ProbeStart;
        Assert.Empty(VerifyProbe(I(OpCode.Throw, 1)));
        Assert.Empty(VerifyProbe(I(OpCode.LoadConstant, Null), I(OpCode.Throw, 0)));
        Assert.Equal([Code(start, "Throw takes 1 value(s) and the stack holds 0.")], VerifyProbe(I(OpCode.Throw, 0)));
        Assert.Equal([Code(start, "Return takes 1 value(s) and the stack holds 0.")], VerifyProbe(I(OpCode.Return)));
        Assert.Equal([Code(start + 1, "Halt anywhere but at the end of the initializer.")],
            VerifyProbe(I(OpCode.LoadConstant, Null), I(OpCode.Halt), I(OpCode.Return)));
        Assert.Equal([Code(0, "Halt anywhere but at the end of the initializer.")],
            Verify(new Module { Initializer = [I(OpCode.Halt), I(OpCode.Halt)] }));
    }

    [Fact]
    public void CodeNoPathReachesHasItsOperandsCheckedToo()
    {
        int start = ProbeStart;
        Assert.Equal([Code(start + 2, $"a jump to 99999, outside its function ({start}..{start + 2}).")],
            VerifyProbe(I(OpCode.LoadConstant, Null), I(OpCode.Return), I(OpCode.Jump, 99999)));
        Assert.Equal([Code(start + 2, $"a jump to {start - 1}, outside its function ({start}..{start + 2}).")],
            VerifyProbe(I(OpCode.LoadConstant, Null), I(OpCode.Return), I(OpCode.JumpIfFalse, start - 1)));
        Assert.Equal([Code(start + 2, $"a jump to {start + 3}, outside its function ({start}..{start + 2}).")],
            VerifyProbe(I(OpCode.LoadConstant, Null), I(OpCode.Return), I(OpCode.EnterTry, start + 3, Name)));
        Assert.Equal([Code(start + 2, "LoadConstant names constant 99 of 3.")],
            VerifyProbe(I(OpCode.LoadConstant, Null), I(OpCode.Return), I(OpCode.LoadConstant, 99)));
        // In range, unreached code is no error, nor an instruction that is not a jump.
        Assert.Empty(VerifyProbe(I(OpCode.LoadConstant, Null), I(OpCode.Return), I(OpCode.Jump, start), I(OpCode.Pop)));
    }

    [Fact]
    public void TheStackIsBounded()
    {
        int start = ProbeStart;
        int limit = FletBytecodeVerifier.MaximumStackDepth;
        Assert.Empty(VerifyProbe([.. Push(limit), I(OpCode.Return)]));
        Assert.Equal([Code(start + limit, $"the stack grows past {limit} values.")],
            VerifyProbe([.. Push(limit + 1), I(OpCode.Return)]));
    }

    [Fact]
    public void TheVerifierStopsAtItsMaximumOfErrors()
    {
        IReadOnlyList<FletVerificationError> errors =
            VerifyProbe([.. Enumerable.Repeat(I(OpCode.LoadConstant, 99), FletBytecodeVerifier.MaximumErrors + 8), .. End]);
        Assert.Equal(FletBytecodeVerifier.MaximumErrors, errors.Count);
        Assert.Equal(FletBytecodeVerifier.MaximumErrors, Verify(new Module
        {
            Constants = [.. Enumerable.Repeat(FletValue.FromNativeObject("T", 1), FletBytecodeVerifier.MaximumErrors + 8)]
        }).Count);
    }

    // ───────────────────────────── tables ─────────────────────────────

    public static TheoryData<string, string> BadTables() => new()
    {
        { "an extern", "the module declares extern functions: a mod may not call native libraries." },
        { "two functions at one entry", "function 2 ('closureLocal') starts at 3: entry points increase with the function id, after the initializer, inside the code." },
        { "a function at the start", "function 0 ('two') starts at 0: entry points increase with the function id, after the initializer, inside the code." },
        { "a function past the code", "function 6 ('probe') starts at 15: entry points increase with the function id, after the initializer, inside the code." },
        { "fewer locals than parameters", "function 0 has 1 locals for 2 parameters." },
        { "too many locals", $"function 0 has {FletBytecodeVerifier.MaximumLocals + 1} locals for 2 parameters." },
        { "a captured local past the locals", "function 6 captures local 3 of 3." },
        { "a negative captured local", "function 6 captures local -1 of 3." },
        { "a negative capture", "function 1 captures Upvalue -1." },
        { "a global capture past the globals", "function 1 captures Global 2." },
        { "capture types of another length", "function 1 types 2 captures of 1." },
        { "an exported global past the globals", "exported global 'g' is slot 2 of 2." },
        { "a negative exported global", "exported global 'g' is slot -1 of 2." },
        { "a class with another id", "class 0 says it is class 5." },
        { "a class extending itself", "class 0 ('Box') extends class 0." },
        { "a class extending past the table", "class 0 ('Box') extends class 3." },
        { "a compatible class past the table", "class 0 is compatible with class 3 of 3." },
        { "a field defaulting to an object", "field 'Box.v' defaults to a NativeObject." },
        { "a static field past the globals", "static field 'Box.s' is global 2 of 2." },
        { "a constructor past the functions", "a constructor of 'Box' is function 7." },
        { "a constructor that is a closure", "a constructor of 'Box' is function 1." },
        { "a method past the functions", "method 'Box.m' names function 7 with 1 parameters." },
        { "a method without its receiver", "method 'Box.m' names function 0 with 2 parameters." },
        { "a static method with a receiver", "method 'Box.s' names function 0 with 1 parameters." },
        { "a method that is a closure", "method 'Box.m' names function 1 with -1 parameters." },
        { "an abstract method naming a function", "method 'Box.m' names function 7 with 1 parameters." },
        { "an enum with another id", "enum 0 says it is enum 3." },
        { "a variant with two payload lengths", "enum 0 variant 'Circle' has payload types of two lengths." },
        { "a record with another id", "record 0 says it is record 2." },
        { "a handler past the functions", "the handler of 'tick' names function 7 with 0 parameters." },
        { "a handler with another count", "the handler of 'tick' names function 0 with 1 parameters." },
        { "a handler that is a closure", "the handler of 'tick' names function 1 with 0 parameters." },
        { "a constant the compiler never emits", "constant 3 is a NativeObject, which the compiler never emits." },
        { "no code", "the module has no code." }
    };

    [Theory]
    [MemberData(nameof(BadTables))]
    public void ATableThatDoesNotHoldIsRefusedBeforeAnyCode(string change, string message)
    {
        // The probe's code is wrong too: tables that do not hold stop the verifier before the code.
        Module module = new() { ProbeCode = [I(OpCode.Pop), I(OpCode.Return)] };
        FletField field = new("v", "Int", false, false, false, FletValue.FromInteger(0), FletFieldDefaultKind.Value);
        FletMethod method = new("m", Two, 1, null, false);
        Func<List<FletFunction>, List<FletFunction>> function(int id, Func<FletFunction, FletFunction> change) =>
            functions =>
            {
                functions[id] = change(functions[id]);
                return functions;
            };
        void SetBox(Func<FletClass, FletClass> change) => module.Classes[0] = change(module.Classes[0]);
        switch (change)
        {
            case "an extern":
                module.Externs.Add(new FletExternFunction("f", "lib", "f", [], default, 0, default));
                break;
            case "two functions at one entry":
                module.Functions = function(2, each => each with { EntryPoint = 3 });
                break;
            case "a function at the start":
                module.Functions = function(0, each => each with { EntryPoint = 0 });
                break;
            case "a function past the code":
                module.Functions = function(Probe, each => each with { EntryPoint = 15 });
                break;
            case "fewer locals than parameters":
                module.Functions = function(Two, each => each with { LocalCount = 1 });
                break;
            case "too many locals":
                module.Functions = function(Two, each => each with { LocalCount = FletBytecodeVerifier.MaximumLocals + 1 });
                break;
            case "a captured local past the locals":
                module.Functions = function(Probe, each => each with { CapturedLocals = [2, 3] });
                break;
            case "a negative captured local":
                module.Functions = function(Probe, each => each with { CapturedLocals = [-1] });
                break;
            case "a negative capture":
                module.Functions = function(ClosureGlobal, each => each with { Captures = [new FletCapture(FletCaptureSource.Upvalue, -1)] });
                break;
            case "a global capture past the globals":
                module.Functions = function(ClosureGlobal, each => each with { Captures = [new FletCapture(FletCaptureSource.Global, 2)] });
                break;
            case "capture types of another length":
                module.Functions = function(ClosureGlobal, each => each with { CaptureTypeNames = ["Int", "Int"] });
                break;
            case "an exported global past the globals":
                module.Exported.Add(new FletExportedGlobal("g", 2, null));
                break;
            case "a negative exported global":
                module.Exported.Add(new FletExportedGlobal("g", -1, null));
                break;
            case "a class with another id":
                SetBox(box => box with { Id = 5 });
                break;
            case "a class extending itself":
                SetBox(box => box with { BaseClassId = 0 });
                break;
            case "a class extending past the table":
                SetBox(box => box with { BaseClassId = 3 });
                break;
            case "a compatible class past the table":
                SetBox(box => box with { CompatibleClassIds = [2, 3] });
                break;
            case "a field defaulting to an object":
                SetBox(box => box with { Fields = [field with { DefaultValue = FletValue.FromNativeObject("T", 1) }] });
                break;
            case "a static field past the globals":
                SetBox(box => box with { StaticFields = [new FletStaticField("s", "Int", false, false, false, 2)] });
                break;
            case "a constructor past the functions":
                SetBox(box => box with { Constructor = null, Constructors = [new FletConstructor(Two, []), new FletConstructor(7, [])] });
                break;
            case "a constructor that is a closure":
                SetBox(box => box with { Constructor = new FletConstructor(ClosureGlobal, []), Constructors = [] });
                break;
            case "a method past the functions":
                SetBox(box => box with { Methods = [method with { FunctionId = 7 }] });
                break;
            case "a method without its receiver":
                SetBox(box => box with { Methods = [method with { ParameterCount = 2 }] });
                break;
            case "a static method with a receiver":
                SetBox(box => box with { StaticMethods = [method with { Name = "s", ParameterCount = 1 }] });
                break;
            case "a method that is a closure":
                SetBox(box => box with { Methods = [method with { FunctionId = ClosureGlobal, ParameterCount = -1 }] });
                break;
            case "an abstract method naming a function":
                SetBox(box => box with { Methods = [method with { FunctionId = 7, IsAbstract = true }] });
                break;
            case "an enum with another id":
                module.Enums[0] = module.Enums[0] with { Id = 3 };
                break;
            case "a variant with two payload lengths":
                module.Enums[0] = module.Enums[0] with
                {
                    Variants = [module.Enums[0].Variants[0], module.Enums[0].Variants[1] with { RuntimePayloadTypes = [] }]
                };
                break;
            case "a record with another id":
                module.Records[0] = module.Records[0] with { Id = 2 };
                break;
            case "a handler past the functions":
                module.Handlers.Add(new FletEventHandler("tick", 7, 0, default));
                break;
            case "a handler with another count":
                module.Handlers.Add(new FletEventHandler("tick", Two, 1, default));
                break;
            case "a handler that is a closure":
                module.Handlers.Add(new FletEventHandler("tick", ClosureGlobal, 0, default));
                break;
            case "a constant the compiler never emits":
                module.Constants.Add(FletValue.FromNativeObject("T", 1));
                break;
            case "no code":
                BytecodeModule empty = new([SourceText.From("", "main.flet")], [], [], [], [], [], [], [], [], []);
                Assert.Equal([Table(message)], FletBytecodeVerifier.Verify(empty, Host));
                return;
        }
        Assert.Equal([Table(message)], Verify(module));
    }

    [Fact]
    public void WhatTheTablesMayHoldIsAccepted()
    {
        FletField field = new("v", "Int", false, false, false, FletValue.Null, FletFieldDefaultKind.Value);
        Module module = new();
        module.Classes[0] = module.Classes[0] with
        {
            BaseClassId = 1,
            CompatibleClassIds = [0, 1, 2],
            Fields =
            [
                field, field with { DefaultValue = FletValue.True }, field with { DefaultValue = FletValue.FromInteger(1) },
                field with { DefaultValue = FletValue.FromFloat(1.5) }, field with { DefaultValue = FletValue.FromString("s") }
            ],
            StaticFields = [new FletStaticField("s", "Int", false, false, false, 1)],
            Constructor = new FletConstructor(Two, []),
            Methods = [new FletMethod("m", Two, 1, null, false), new FletMethod("a", -1, 3, null, true)],
            StaticMethods = [new FletMethod("s", Two, 2, null, false)]
        };
        module.Functions = functions =>
        {
            functions[Two] = functions[Two] with { LocalCount = FletBytecodeVerifier.MaximumLocals };
            functions[ClosureGlobal] = functions[ClosureGlobal] with
            {
                Captures = [new FletCapture(FletCaptureSource.Global, 1), new FletCapture(FletCaptureSource.Upvalue, 9)],
                CaptureTypeNames = ["Int", null]
            };
            return functions;
        };
        module.Exported.Add(new FletExportedGlobal("g1", 1, null));
        module.Handlers.Add(new FletEventHandler("tick", Two, 2, default));
        module.Enums[0] = module.Enums[0] with
        {
            Variants = [module.Enums[0].Variants[0], module.Enums[0].Variants[1] with { RuntimePayloadTypes = ["Int"] }]
        };
        module.Constants.AddRange([FletValue.True, FletValue.FromFloat(2.5),
            FletValue.FromLength(default), FletValue.FromLengthUnit(default)]);
        Assert.Empty(Verify(module));
    }

    // ───────────────────────────── reports ─────────────────────────────

    [Fact]
    public void AnErrorSaysWhereItIs()
    {
        Assert.Equal("FLET6011 at instruction 0: m", new FletVerificationError("FLET6011", "m", 0).ToString());
        Assert.Equal("FLET6011 at instruction 12: m", new FletVerificationError("FLET6011", "m", 12).ToString());
        Assert.Equal("FLET6010: m", new FletVerificationError("FLET6010", "m").ToString());
        FletVerificationException exception = new([new FletVerificationError("FLET6010", "a"), new FletVerificationError("FLET6011", "b", 3)]);
        Assert.Equal("The bytecode was refused: FLET6010: a; FLET6011 at instruction 3: b", exception.Message);
        Assert.Equal(2, exception.Errors.Count);
        Assert.Throws<ArgumentNullException>(() => FletBytecodeVerifier.Verify(null!, Host));
        Assert.Throws<ArgumentNullException>(() => FletBytecodeVerifier.Verify(new Module().Build(), null!));
    }
}
