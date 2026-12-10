using System.Collections.Frozen;
using Froglet.Bytecode;

namespace Froglet.Compilation.Il;

/// <summary>One authoritative support-matrix row for a typed-IL fallback code.</summary>
public sealed record FletIlSupportEntry(
    FletIlFallbackCode Code,
    string Id,
    FletIlFallbackCategory Category,
    FletIlSupportLevel SupportLevel,
    string Construct,
    string Description);

/// <summary>
/// The authoritative matrix of typed-IL support. Every declared bytecode opcode has an explicit
/// handling case, including intentional VM fallbacks. For compatibility <see cref="SupportedOpcodes"/>
/// lists those handled opcodes; a future opcode without a case surfaces as
/// <see cref="FletIlFallbackCode.UnsupportedOpcode"/> instead of an
/// undocumented failure. Every <see cref="FletIlFallbackCode"/> owns exactly one entry describing
/// its category, cross-backend support level, and affected construct.
/// </summary>
public static class FletIlSupportMatrix
{
    private static readonly FrozenDictionary<FletIlFallbackCode, FletIlSupportEntry> EntriesByCode =
        BuildEntries().ToFrozenDictionary(entry => entry.Code);

    /// <summary>Every fallback code with its authoritative classification, ordered by code value.</summary>
    public static IReadOnlyList<FletIlSupportEntry> Entries { get; } =
        EntriesByCode.Values.OrderBy(entry => (int)entry.Code).ToArray();

    /// <summary>Every declared opcode handled by typed IL, including explicit VM fallback cases.</summary>
    public static IReadOnlyList<OpCode> SupportedOpcodes { get; } = Enum.GetValues<OpCode>();

    public static FletIlSupportEntry GetEntry(FletIlFallbackCode code) =>
        EntriesByCode.TryGetValue(code, out FletIlSupportEntry? entry)
            ? entry
            : throw new ArgumentOutOfRangeException(
                nameof(code),
                code,
                "The IL support matrix has no entry for this fallback code.");

    public static string GetId(FletIlFallbackCode code) => $"FLETIL{(int)code}";

    private static FletIlSupportEntry[] BuildEntries() =>
    [
        Entry(
            FletIlFallbackCode.DynamicCodeUnavailable,
            FletIlFallbackCategory.Platform,
            FletIlSupportLevel.VmByPolicy,
            "dynamic code generation",
            "The platform cannot generate dynamic IL; the VM (or the future AOT backend) executes the module."),
        Entry(
            FletIlFallbackCode.RootFunctionNotFound,
            FletIlFallbackCategory.Request,
            FletIlSupportLevel.Rejected,
            "root function selection",
            "The requested root function does not exist in the compiled module."),
        Entry(
            FletIlFallbackCode.RootFunctionAmbiguous,
            FletIlFallbackCategory.Request,
            FletIlSupportLevel.Rejected,
            "root function selection",
            "The requested root function name matches more than one compiled function."),
        Entry(
            FletIlFallbackCode.InvalidFunctionMetadata,
            FletIlFallbackCategory.Metadata,
            FletIlSupportLevel.Rejected,
            "function metadata",
            "The function's local-slot metadata is internally inconsistent."),
        Entry(
            FletIlFallbackCode.UnsupportedParameterType,
            FletIlFallbackCategory.Signature,
            FletIlSupportLevel.TemporarilyLimited,
            "parameter annotation",
            "A parameter annotation has no typed IL mapping; the VM executes the function."),
        Entry(
            FletIlFallbackCode.VoidParameter,
            FletIlFallbackCategory.Signature,
            FletIlSupportLevel.Rejected,
            "parameter annotation",
            "A parameter cannot use the Void type in any backend."),
        Entry(
            FletIlFallbackCode.UnsupportedReturnType,
            FletIlFallbackCategory.Signature,
            FletIlSupportLevel.TemporarilyLimited,
            "return annotation",
            "A return annotation has no typed IL mapping; the VM executes the function."),
        Entry(
            FletIlFallbackCode.CalleeParameterTypeUnsupported,
            FletIlFallbackCategory.Signature,
            FletIlSupportLevel.TemporarilyLimited,
            "call to a Froglet function",
            "A called function declares a parameter annotation the typed IL tier cannot map. " +
            "Untyped callee parameters are supported and use the dynamic representation."),
        Entry(
            FletIlFallbackCode.CalleeReturnTypeUnsupported,
            FletIlFallbackCategory.Signature,
            FletIlSupportLevel.TemporarilyLimited,
            "call to a Froglet function",
            "A called function declares a return annotation the typed IL tier cannot map."),
        Entry(
            FletIlFallbackCode.GlobalTypeUnknown,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.TemporarilyLimited,
            "global variable access",
            "A global is read before whole-module inference established its IL type. " +
            "Whole-module compilation resolves globals through the module initializer first."),
        Entry(
            FletIlFallbackCode.LocalTypeUnknown,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.TemporarilyLimited,
            "local variable access",
            "A local slot is read before any control-flow path assigned it a typed value."),
        Entry(
            FletIlFallbackCode.LocalTypeConflict,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.TemporarilyLimited,
            "local variable assignment",
            "A local slot receives a value that cannot convert to its previously inferred IL type."),
        Entry(
            FletIlFallbackCode.GlobalTypeConflict,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.TemporarilyLimited,
            "global variable assignment",
            "A global receives a value that cannot convert to its previously inferred IL type."),
        Entry(
            FletIlFallbackCode.ControlFlowStackMismatch,
            FletIlFallbackCategory.ControlFlow,
            FletIlSupportLevel.TemporarilyLimited,
            "control-flow join",
            "Two control-flow paths reach one program point with incompatible IL stacks. A difference confined " +
            "to the top of the stack is widened to the dynamic representation instead, when every edge is an " +
            "unconditional jump and the function opens no exception region."),
        Entry(
            FletIlFallbackCode.ControlFlowLocalTypeMismatch,
            FletIlFallbackCategory.ControlFlow,
            FletIlSupportLevel.TemporarilyLimited,
            "control-flow join",
            "Two control-flow paths disagree about the IL type of one local slot."),
        Entry(
            FletIlFallbackCode.ControlFlowGlobalTypeMismatch,
            FletIlFallbackCategory.ControlFlow,
            FletIlSupportLevel.TemporarilyLimited,
            "control-flow join",
            "Two control-flow paths disagree about the IL type of one global."),
        Entry(
            FletIlFallbackCode.NumericPromotionUnavailable,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.VmByPolicy,
            "mixed numeric arithmetic",
            "The operand combination has no safe typed representation, such as Int64 with UInt64. " +
            "The VM executes it with dynamic numeric semantics by documented policy."),
        Entry(
            FletIlFallbackCode.NonNumericOperand,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.TemporarilyLimited,
            "arithmetic or comparison operand",
            "A numeric operator received a statically non-numeric, non-dynamic operand."),
        Entry(
            FletIlFallbackCode.UnsignedNegation,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.TemporarilyLimited,
            "unary negation",
            "Unary negation requires a signed numeric type in typed IL."),
        Entry(
            FletIlFallbackCode.RuntimeTypeCheckUnprovable,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.TemporarilyLimited,
            "runtime type contract",
            "A runtime type check cannot be discharged statically, such as an Error code argument " +
            "that is not a String. The VM enforces the same contract at runtime."),
        Entry(
            FletIlFallbackCode.FieldStoreTypeMismatch,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.TemporarilyLimited,
            "object field assignment",
            "An object field receives a value that cannot convert to the field's declared IL type."),
        Entry(
            FletIlFallbackCode.IndexStoreTypeMismatch,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.TemporarilyLimited,
            "indexed assignment",
            "An indexed store writes a value that cannot convert to the collection's element type."),
        Entry(
            FletIlFallbackCode.ReturnTypeMismatch,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.TemporarilyLimited,
            "return statement",
            "A return value cannot convert to the function's declared IL return type."),
        Entry(
            FletIlFallbackCode.ReferenceStoreTypeMismatch,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.TemporarilyLimited,
            "reference assignment",
            "A store through a reference received incompatible IL types."),
        Entry(
            FletIlFallbackCode.CallArgumentTypeMismatch,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.TemporarilyLimited,
            "call argument",
            "A call argument cannot convert to the callee's parameter type, including the exact " +
            "invariant contract required by ref parameters."),
        Entry(
            FletIlFallbackCode.DynamicReceiverExpected,
            FletIlFallbackCategory.TypeInference,
            FletIlSupportLevel.TemporarilyLimited,
            "member or index receiver",
            "An opcode required Froglet's dynamic representation but found a concrete IL value."),
        Entry(
            FletIlFallbackCode.UnsupportedOpcode,
            FletIlFallbackCategory.Construct,
            FletIlSupportLevel.TemporarilyLimited,
            "bytecode opcode",
            "The opcode has no typed IL handling case. Declared opcodes are either lowered or explicitly " +
            "routed to the VM; this code guards future opcodes."),
        Entry(
            FletIlFallbackCode.UnsupportedConstantKind,
            FletIlFallbackCategory.Construct,
            FletIlSupportLevel.TemporarilyLimited,
            "constant pool value",
            "The constant-pool value kind has no typed IL representation yet."),
        Entry(
            FletIlFallbackCode.UnsupportedErrorArgument,
            FletIlFallbackCategory.Construct,
            FletIlSupportLevel.TemporarilyLimited,
            "Error construction",
            "Error construction arguments must be String or dynamic values in typed IL."),
        Entry(
            FletIlFallbackCode.DimensionalValueUnsupported,
            FletIlFallbackCategory.Construct,
            FletIlSupportLevel.TemporarilyLimited,
            "dimensional unit value",
            "Reserved. Typed IL now lowers Length and LengthUnit constants as dynamic values and applies the " +
            "same unit rules as the VM, so this code is no longer produced; it is kept so published catalogues " +
            "keep a stable meaning."),
        Entry(
            FletIlFallbackCode.ClosureUnsupported,
            FletIlFallbackCategory.Construct,
            FletIlSupportLevel.TemporarilyLimited,
            "function values and closures",
            "Typed IL lowers function values and the shared cells they capture: a captured global lives in one " +
            "static cell, a captured local in one cell of its frame, and a closure carries those cells as its " +
            "environment. The code is still produced for three cases: a function that captures cannot be an IL " +
            "entry point or the target of a direct call, because only a function value supplies its environment, " +
            "and a function value called with a ref argument cannot be bound by the generated dispatch."),
        Entry(
            FletIlFallbackCode.RecordUnsupported,
            FletIlFallbackCategory.Construct,
            FletIlSupportLevel.TemporarilyLimited,
            "immutable record value",
            "Reserved. Typed IL now lowers every record construct: construction, copy, field access and copy-with " +
            "updates, and a record type reaching a function signature, an object field type, a type test or an " +
            "object method signature. A record is a dynamic value whose nominal identity is checked at runtime " +
            "against the module's own definition table, so this code is no longer produced; it is kept so " +
            "published catalogues keep a stable meaning."),
        Entry(
            FletIlFallbackCode.AsyncUnsupported,
            FletIlFallbackCategory.Construct,
            FletIlSupportLevel.TemporarilyLimited,
            "Workers' async operations",
            "Typed IL runs Futures and async functions under the virtual machine's rules, on the host's scheduler " +
            "or a queue of the module's own. A worker's family still lives in the virtual machine, and so do the " +
            "Futures of joining a worker and of a channel's send, receive and next: a module that spawns a worker, " +
            "or awaits one of those on a receiver typed Worker or WorkerChannel, stays on the VM. The blocking " +
            "forms run on typed IL."),
        Entry(
            FletIlFallbackCode.FunctionTooLarge,
            FletIlFallbackCategory.Construct,
            FletIlSupportLevel.VmByPolicy,
            "Functions too large for a bounded frame",
            "Generated code keeps its calls on the thread's stack, and ends a runaway recursion in an error only while " +
            "each frame fits the margin its depth guard keeps. A function with more locals than a frame is allowed, " +
            "or whose type inference would need too much memory, stays on the virtual machine, whose frames live on " +
            "the heap, and its module with it."),
        Entry(
            FletIlFallbackCode.NativeHostMissing,
            FletIlFallbackCategory.NativeInterop,
            FletIlSupportLevel.Rejected,
            "native function call",
            "The module calls native functions but no host was supplied to the IL compiler."),
        Entry(
            FletIlFallbackCode.NativeReturnTypeUnknown,
            FletIlFallbackCategory.NativeInterop,
            FletIlSupportLevel.TemporarilyLimited,
            "native function call",
            "The native descriptor declares no return type, so typed IL cannot shape the result."),
        Entry(
            FletIlFallbackCode.InvalidSlotMetadata,
            FletIlFallbackCategory.Metadata,
            FletIlSupportLevel.Rejected,
            "slot metadata",
            "An instruction references a local or global slot outside the module's declared range."),
        Entry(
            FletIlFallbackCode.InvalidMetadataReference,
            FletIlFallbackCategory.Metadata,
            FletIlSupportLevel.Rejected,
            "metadata reference",
            "An instruction references an invalid constant, class, or type metadata entry."),
        Entry(
            FletIlFallbackCode.InvalidJumpTarget,
            FletIlFallbackCategory.Metadata,
            FletIlSupportLevel.Rejected,
            "jump target",
            "A branch targets an instruction outside its function's bytecode body."),
        Entry(
            FletIlFallbackCode.StackImbalance,
            FletIlFallbackCategory.Metadata,
            FletIlSupportLevel.Rejected,
            "evaluation stack",
            "The bytecode underflows the evaluation stack, leaves extra values behind, or reaches " +
            "the end of a function without a terminator."),
        Entry(
            FletIlFallbackCode.InvalidOperandMetadata,
            FletIlFallbackCategory.Metadata,
            FletIlSupportLevel.Rejected,
            "operand metadata",
            "An instruction carries invalid call, argument-count, or operand metadata."),
        Entry(
            FletIlFallbackCode.InvalidEventBinding,
            FletIlFallbackCategory.Metadata,
            FletIlSupportLevel.Rejected,
            "event handler binding",
            "A declared event handler references an invalid function id."),
        Entry(
            FletIlFallbackCode.InvalidReferenceMetadata,
            FletIlFallbackCategory.Metadata,
            FletIlSupportLevel.Rejected,
            "reference metadata",
            "A reference opcode received a value that is not a reference."),
        Entry(
            FletIlFallbackCode.VoidValueUse,
            FletIlFallbackCategory.Metadata,
            FletIlSupportLevel.Rejected,
            "Void value use",
            "A Void value was used where a real value is required, such as a condition or comparison.")
    ];

    private static FletIlSupportEntry Entry(
        FletIlFallbackCode code,
        FletIlFallbackCategory category,
        FletIlSupportLevel supportLevel,
        string construct,
        string description) =>
        new(code, GetId(code), category, supportLevel, construct, description);
}
