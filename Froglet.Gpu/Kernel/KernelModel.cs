namespace Froglet.Gpu.Kernel;

// L'IR typé d'un noyau @gpu : ce que le traducteur tire de la syntaxe, et d'où viennent le GLSL (GPU) et le délégué
// .NET (repli CPU). Un seul IR pour les deux : les deux chemins calculent la même chose.

/// <summary>Les types scalaires d'un noyau. Les entiers sont `Int` (64 bits sur le CPU, 32 bits sur le GPU, entrées
/// vérifiées), `Int32` et `UInt32` ; les flottants sont tous calculés sur 32 bits.</summary>
internal enum KScalar
{
    Int,
    Int32,
    UInt32,
    Float32,
    Bool
}

/// <summary>Le type d'une valeur : un scalaire, ou une liste (paramètre `List&lt;T&gt;` ou `GpuArray`).</summary>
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

/// <summary>Un paramètre du noyau, dans l'ordre de la fonction.</summary>
internal sealed record KParam(string Name, KType Type, int Index)
{
    /// <summary>Le noyau écrit dans cette liste : il faut la relire après le calcul.</summary>
    public bool Written { get; set; }
}

internal abstract record KExpr(KType Type);

internal sealed record KConst(KType Type, double Value) : KExpr(Type);

/// <summary>Une variable locale (déclarée dans le prologue ou dans la boucle) ou la variable de la boucle parallèle.</summary>
internal sealed record KLocalRef(KType Type, KLocal Local) : KExpr(Type);

internal sealed record KParamRef(KType Type, KParam Param) : KExpr(Type);

internal sealed record KIndex(KType Type, KParam List, KExpr Index) : KExpr(Type);

internal sealed record KLength(KParam List) : KExpr(KType.Int);

internal enum KUnaryOp { Negate, Not }

internal sealed record KUnary(KType Type, KUnaryOp Op, KExpr Operand) : KExpr(Type);

internal enum KBinaryOp { Add, Sub, Mul, Div, Rem, Eq, Ne, Lt, Le, Gt, Ge, And, Or }

internal sealed record KBinary(KType Type, KBinaryOp Op, KExpr Left, KExpr Right) : KExpr(Type);

/// <summary>Un appel à une fonction mathématique intégrée (`sqrt`, `min`…), ou une conversion (`Int`, `Float32`…).</summary>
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

/// <summary>Une boucle `for` séquentielle, à l'intérieur d'une itération : `for (v in start..end step s)`.</summary>
internal sealed record KFor(KLocal Variable, KExpr Start, KExpr End, KExpr? Step, IReadOnlyList<KStmt> Body) : KStmt;

internal sealed record KBreak : KStmt;

internal sealed record KContinue : KStmt;

/// <summary>Un noyau : le prologue (locales calculées avant la boucle parallèle), l'intervalle parallèle
/// `[Start, End)` et le corps d'une itération, où `Index` vaut l'indice courant.</summary>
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

/// <summary>Les fonctions intégrées qu'un noyau peut appeler. Toutes existent aussi dans le module `gpu` pour la VM.</summary>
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

    public static bool IsConversion(string name) => name is "Int" or "Int32" or "UInt32" or "Float" or "Float32";
}
