namespace Froglet.Gpu.Kernel;

// The typed IR of a @gpu kernel: what the translator draws from the syntax, and what the GLSL (GPU) and the .NET
// delegate (CPU fallback) are generated from. One IR for both: the two paths compute the same thing.

/// <summary>The scalar types of a kernel. The integers are `Int` (64 bits on the CPU, 32 bits on the GPU, inputs
/// checked), `Int32` and `UInt32`; floats are all computed in 32 bits.</summary>
internal enum KScalar
{
    Int,
    Int32,
    UInt32,
    Float32,
    Bool
}

/// <summary>The type of a value: a scalar, or a list (a `List&lt;T&gt;` or `GpuArray` parameter).</summary>
internal readonly record struct KType(KScalar Scalar, bool IsList = false, bool IsGpuArray = false)
{
    public static readonly KType Int = new(KScalar.Int);
    public static readonly KType Int32 = new(KScalar.Int32);
    public static readonly KType UInt32 = new(KScalar.UInt32);
    public static readonly KType Float32 = new(KScalar.Float32);
    public static readonly KType Bool = new(KScalar.Bool);

    public bool IsInteger => !IsList && Scalar is KScalar.Int or KScalar.Int32 or KScalar.UInt32;
    public bool IsFloat => !IsList && Scalar == KScalar.Float32;
    public bool IsNumeric => IsInteger || IsFloat;
    public KType Element => this with { IsList = false, IsGpuArray = false };

    public override string ToString() => IsGpuArray ? "GpuArray" : IsList ? $"List<{Scalar}>" : Scalar.ToString();
}

/// <summary>A kernel parameter, in the function's order.</summary>
internal sealed record KParam(string Name, KType Type, int Index)
{
    /// <summary>The kernel writes into this list: it must be read back after the computation.</summary>
    public bool Written { get; set; }
}

internal abstract record KExpr(KType Type);

internal sealed record KConst(KType Type, double Value) : KExpr(Type);

/// <summary>A local variable (declared in the prologue or in the loop) or the variable of the parallel loop.</summary>
internal sealed record KLocalRef(KType Type, KLocal Local) : KExpr(Type);

internal sealed record KParamRef(KType Type, KParam Param) : KExpr(Type);

internal sealed record KIndex(KType Type, KParam List, KExpr Index) : KExpr(Type);

internal sealed record KLength(KParam List) : KExpr(KType.Int);

internal enum KUnaryOp { Negate, Not }

internal sealed record KUnary(KType Type, KUnaryOp Op, KExpr Operand) : KExpr(Type);

internal enum KBinaryOp { Add, Sub, Mul, Div, Rem, Eq, Ne, Lt, Le, Gt, Ge, And, Or }

internal sealed record KBinary(KType Type, KBinaryOp Op, KExpr Left, KExpr Right) : KExpr(Type);

/// <summary>A call to a built-in math function (`sqrt`, `min`…), or a conversion (`Int`, `Float32`…).</summary>
internal sealed record KCall(KType Type, string Function, IReadOnlyList<KExpr> Arguments) : KExpr(Type);

internal sealed record KConvert(KType Type, KExpr Operand) : KExpr(Type);

internal sealed class KLocal(string name, KType type, int id)
{
    public string Name { get; } = name;
    public KType Type { get; } = type;
    public int Id { get; } = id;
}

internal abstract record KStmt;

internal sealed record KDeclare(KLocal Local, KExpr Value) : KStmt;

internal sealed record KAssign(KLocal Local, KExpr Value) : KStmt;

internal sealed record KStore(KParam List, KExpr Index, KExpr Value) : KStmt;

internal sealed record KIf(KExpr Condition, IReadOnlyList<KStmt> Then, IReadOnlyList<KStmt> Else) : KStmt;

internal sealed record KWhile(KExpr Condition, IReadOnlyList<KStmt> Body) : KStmt;

/// <summary>A sequential `for` loop, inside an iteration: `for (v in start..end step s)`.</summary>
internal sealed record KFor(KLocal Variable, KExpr Start, KExpr End, KExpr? Step, IReadOnlyList<KStmt> Body) : KStmt;

internal sealed record KBreak : KStmt;

internal sealed record KContinue : KStmt;

/// <summary>A kernel: the prologue (locals computed before the parallel loop), the parallel range
/// `[Start, End)` and the body of one iteration, where `Index` is the current index.</summary>
internal sealed class KernelIr(
    string name,
    IReadOnlyList<KParam> parameters,
    IReadOnlyList<KStmt> prologue,
    KLocal index,
    KExpr start,
    KExpr end,
    IReadOnlyList<KStmt> body,
    IReadOnlyList<KLocal> locals)
{
    public string Name { get; } = name;
    public IReadOnlyList<KParam> Parameters { get; } = parameters;
    public IReadOnlyList<KStmt> Prologue { get; } = prologue;
    public KLocal Index { get; } = index;
    public KExpr Start { get; } = start;
    public KExpr End { get; } = end;
    public IReadOnlyList<KStmt> Body { get; } = body;
    public IReadOnlyList<KLocal> Locals { get; } = locals;

    public IEnumerable<KParam> Lists => Parameters.Where(p => p.Type.IsList);
    public IEnumerable<KParam> Scalars => Parameters.Where(p => !p.Type.IsList);
}

/// <summary>The built-in functions a kernel can call. All of them also exist in the `gpu` module for the VM.</summary>
internal static class KBuiltins
{
    public static readonly IReadOnlySet<string> Unary = new HashSet<string>(StringComparer.Ordinal)
    {
        "sqrt", "sin", "cos", "tan", "exp", "log", "abs", "floor", "ceil"
    };

    public static readonly IReadOnlySet<string> Binary = new HashSet<string>(StringComparer.Ordinal)
    {
        "pow", "min", "max"
    };

    /// <summary>The conversions Froglet has: `Int(x)` (truncation toward zero) and `Float(x)`. A narrower integer
    /// comes from an implicit integer conversion (`Int32 n = Int(x);`).</summary>
    public static bool IsConversion(string name) => name is "Int" or "Float";
}
