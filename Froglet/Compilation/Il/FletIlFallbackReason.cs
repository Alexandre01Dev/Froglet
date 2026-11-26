using Froglet.Text;

namespace Froglet.Compilation.Il;

/// <summary>Stable classification family for a typed-IL rejection or VM fallback.</summary>
public enum FletIlFallbackCategory
{
    /// <summary>The execution platform cannot generate dynamic code at all.</summary>
    Platform,

    /// <summary>The compilation request itself is invalid, such as an unknown root function.</summary>
    Request,

    /// <summary>A function signature uses a shape the typed IL tier does not accept.</summary>
    Signature,

    /// <summary>Whole-module type inference could not prove a required IL type.</summary>
    TypeInference,

    /// <summary>Control-flow paths reached one program point with incompatible inferred states.</summary>
    ControlFlow,

    /// <summary>A language construct or bytecode form has no typed IL lowering yet.</summary>
    Construct,

    /// <summary>A native binding is missing the metadata typed IL requires.</summary>
    NativeInterop,

    /// <summary>The bytecode module carries invalid or inconsistent internal metadata.</summary>
    Metadata
}

/// <summary>Describes how the rejected operation is supported across Froglet backends.</summary>
public enum FletIlSupportLevel
{
    /// <summary>The construct stays on the VM by explicit policy; typed IL will never apply.</summary>
    VmByPolicy,

    /// <summary>The VM executes the construct today and typed IL closure is planned work.</summary>
    TemporarilyLimited,

    /// <summary>The request or bytecode is invalid; no backend accepts it.</summary>
    Rejected
}

/// <summary>
/// Stable reason codes for every typed-IL inference rejection and whole-module VM fallback.
/// Numeric values are part of the public contract and must never be renumbered; new causes
/// receive new values. The authoritative category, support level, and description of each
/// code live in <see cref="FletIlSupportMatrix"/>.
/// </summary>
public enum FletIlFallbackCode
{
    DynamicCodeUnavailable = 1001,

    RootFunctionNotFound = 1101,
    RootFunctionAmbiguous = 1102,

    InvalidFunctionMetadata = 1201,
    UnsupportedParameterType = 1202,
    VoidParameter = 1203,
    UnsupportedReturnType = 1204,
    CalleeParameterTypeUnsupported = 1205,
    CalleeReturnTypeUnsupported = 1206,

    GlobalTypeUnknown = 1301,
    LocalTypeUnknown = 1302,
    LocalTypeConflict = 1303,
    GlobalTypeConflict = 1304,
    ControlFlowStackMismatch = 1305,
    ControlFlowLocalTypeMismatch = 1306,
    ControlFlowGlobalTypeMismatch = 1307,
    NumericPromotionUnavailable = 1308,
    NonNumericOperand = 1309,
    UnsignedNegation = 1310,
    RuntimeTypeCheckUnprovable = 1311,
    FieldStoreTypeMismatch = 1312,
    IndexStoreTypeMismatch = 1313,
    ReturnTypeMismatch = 1314,
    ReferenceStoreTypeMismatch = 1315,
    CallArgumentTypeMismatch = 1316,
    DynamicReceiverExpected = 1317,

    UnsupportedOpcode = 1401,
    UnsupportedConstantKind = 1402,
    UnsupportedErrorArgument = 1403,
    DimensionalValueUnsupported = 1404,
    ClosureUnsupported = 1405,
    RecordUnsupported = 1406,
    AsyncUnsupported = 1407,
    FunctionTooLarge = 1408,

    NativeHostMissing = 1501,
    NativeReturnTypeUnknown = 1502,

    InvalidSlotMetadata = 1601,
    InvalidMetadataReference = 1602,
    InvalidJumpTarget = 1603,
    StackImbalance = 1604,
    InvalidOperandMetadata = 1605,
    InvalidEventBinding = 1606,
    InvalidReferenceMetadata = 1607,
    VoidValueUse = 1608
}

/// <summary>
/// A structured, source-mapped reason explaining why typed IL rejected a function or module.
/// The <see cref="Message"/> keeps the human-readable explanation; <see cref="Code"/> is the
/// stable machine-readable contract for tests, runners, and tooling.
/// </summary>
public sealed record FletIlFallbackReason(
    FletIlFallbackCode Code,
    string Message,
    string? FunctionName = null,
    string? Construct = null,
    string? FilePath = null,
    TextSpan? Span = null)
{
    /// <summary>The stable display identifier, such as <c>FLETIL1301</c>.</summary>
    public string Id => FletIlSupportMatrix.GetId(Code);

    /// <summary>The classification family declared by the support matrix.</summary>
    public FletIlFallbackCategory Category => FletIlSupportMatrix.GetEntry(Code).Category;

    /// <summary>The cross-backend support level declared by the support matrix.</summary>
    public FletIlSupportLevel SupportLevel => FletIlSupportMatrix.GetEntry(Code).SupportLevel;

    public override string ToString() => $"[{Id}] {Message}";
}
