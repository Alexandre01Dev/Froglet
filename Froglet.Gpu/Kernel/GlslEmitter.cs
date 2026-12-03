using System.Globalization;
using System.Text;

namespace Froglet.Gpu.Kernel;

/// <summary>
/// L'IR en GLSL 450 de calcul, pour frog-gpu (`fgpu_run_1d`).
///
/// Liaisons : 0 = le tampon `FgMeta` (drapeau d'erreur, début de l'intervalle, longueurs des listes, scalaires),
/// 1..n = les listes dans l'ordre des paramètres. Constantes poussées : (base, count) de `fgpu_run_1d`.
/// Chaque accès à une liste est borné par le shader lui-même : un indice hors de la liste lève le bit 1 du drapeau et
/// n'écrit rien (Metal n'a pas d'accès robuste). Une division entière par zéro lève le bit 2. Les entiers sont sur
/// 32 bits.
/// </summary>
internal static class GlslEmitter
{
    public const uint ErrorIndex = 1, ErrorDivideByZero = 2;

    /// <summary>La disposition du tampon FgMeta : un mot de 4 octets par entrée.</summary>
    internal sealed record MetaLayout(int Words, IReadOnlyDictionary<int, int> LengthWord,
        IReadOnlyDictionary<int, int> ScalarWord)
    {
        public const int ErrorWord = 0, StartWord = 1;
    }

    public static MetaLayout Layout(KernelIr ir)
    {
        Dictionary<int, int> lengths = [], scalars = [];
        int word = 2;
        foreach (KParam list in ir.Lists)
            lengths[list.Index] = word++;
        foreach (KParam scalar in ir.Scalars)
            scalars[scalar.Index] = word++;
        return new MetaLayout(word, lengths, scalars);
    }

    public static string Emit(KernelIr ir, int workgroup)
    {
        MetaLayout layout = Layout(ir);
        StringBuilder sb = new();
        sb.Append("#version 450\n");
        sb.Append(CultureInfo.InvariantCulture, $"// frog.gpu : noyau '{ir.Name}' (généré, ne pas modifier)\n");
        sb.Append(CultureInfo.InvariantCulture, $"layout(local_size_x = {workgroup}) in;\n");
        sb.Append("layout(push_constant) uniform FgPush { uint base; uint count; } fg_p;\n");
        sb.Append("layout(std430, set = 0, binding = 0) buffer FgMeta {\n  uint fg_err;\n  int fg_start;\n");
        foreach (KParam list in ir.Lists)
            sb.Append(CultureInfo.InvariantCulture, $"  uint fg_len{list.Index};\n");
        foreach (KParam scalar in ir.Scalars)
            sb.Append(CultureInfo.InvariantCulture,
                $"  {(scalar.Type.Scalar == KScalar.Bool ? "uint" : Scalar(scalar.Type))} fg_s{scalar.Index};\n");
        sb.Append("};\n");
        int binding = 1;
        foreach (KParam list in ir.Lists)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"layout(std430, set = 0, binding = {binding++}) buffer FgL{list.Index} {{ {Scalar(list.Type.Element)} d[]; }} fg_l{list.Index};\n");
            sb.Append(CultureInfo.InvariantCulture,
                $"uint fg_i{list.Index}(int i) {{ if (uint(i) >= fg_len{list.Index}) {{ atomicOr(fg_err, {ErrorIndex}u); return 0u; }} return uint(i); }}\n");
        }
        sb.Append(CultureInfo.InvariantCulture,
            $"int fg_idiv(int a, int b) {{ if (b == 0) {{ atomicOr(fg_err, {ErrorDivideByZero}u); return 0; }} return a / b; }}\n");
        sb.Append(CultureInfo.InvariantCulture,
            $"int fg_irem(int a, int b) {{ if (b == 0) {{ atomicOr(fg_err, {ErrorDivideByZero}u); return 0; }} return a - (a / b) * b; }}\n");
        sb.Append(CultureInfo.InvariantCulture,
            $"uint fg_udiv(uint a, uint b) {{ if (b == 0u) {{ atomicOr(fg_err, {ErrorDivideByZero}u); return 0u; }} return a / b; }}\n");
        sb.Append(CultureInfo.InvariantCulture,
            $"uint fg_urem(uint a, uint b) {{ if (b == 0u) {{ atomicOr(fg_err, {ErrorDivideByZero}u); return 0u; }} return a % b; }}\n");
        sb.Append("float fg_frem(float a, float b) { return a - b * trunc(a / b); }\n");
        sb.Append("void main() {\n");
        sb.Append("  if (gl_GlobalInvocationID.x >= fg_p.count) return;\n");
        Writer w = new(sb);
        foreach (KStmt statement in ir.Prologue)
            w.Statement(statement, 1);
        sb.Append(CultureInfo.InvariantCulture,
            $"  int {Writer.Name(ir.Index)} = fg_start + int(fg_p.base + gl_GlobalInvocationID.x);\n");
        foreach (KStmt statement in ir.Body)
            w.Statement(statement, 1);
        sb.Append("}\n");
        return sb.ToString();
    }

    internal static string Scalar(KType type) => type.Scalar switch
    {
        KScalar.Int or KScalar.Int32 => "int",
        KScalar.UInt32 => "uint",
        KScalar.Float32 => "float",
        _ => "bool"
    };

    private sealed class Writer(StringBuilder sb)
    {
        private int _loopDepth;

        public static string Name(KLocal local) => $"v{local.Id}_{local.Name}";

        private void Indent(int depth) => sb.Append(' ', depth * 2);

        private void Block(IReadOnlyList<KStmt> statements, int depth)
        {
            foreach (KStmt s in statements)
                Statement(s, depth);
        }

        public void Statement(KStmt statement, int depth)
        {
            switch (statement)
            {
                case KDeclare d:
                    Indent(depth);
                    sb.Append(CultureInfo.InvariantCulture, $"{Scalar(d.Local.Type)} {Name(d.Local)} = {Expr(d.Value)};\n");
                    break;
                case KAssign a:
                    Indent(depth);
                    sb.Append(CultureInfo.InvariantCulture, $"{Name(a.Local)} = {Expr(a.Value)};\n");
                    break;
                case KStore s:
                    Indent(depth);
                    sb.Append(CultureInfo.InvariantCulture,
                        $"{{ int fg_t = {Expr(s.Index)}; {Scalar(s.List.Type.Element)} fg_v = {Expr(s.Value)}; " +
                        $"if (uint(fg_t) < fg_len{s.List.Index}) fg_l{s.List.Index}.d[fg_t] = fg_v; " +
                        $"else atomicOr(fg_err, {ErrorIndex}u); }}\n");
                    break;
                case KIf i:
                    Indent(depth);
                    sb.Append(CultureInfo.InvariantCulture, $"if ({Expr(i.Condition)}) {{\n");
                    Block(i.Then, depth + 1);
                    Indent(depth);
                    if (i.Else.Count > 0)
                    {
                        sb.Append("} else {\n");
                        Block(i.Else, depth + 1);
                        Indent(depth);
                    }
                    sb.Append("}\n");
                    break;
                case KWhile w:
                    Indent(depth);
                    sb.Append(CultureInfo.InvariantCulture, $"while ({Expr(w.Condition)}) {{\n");
                    _loopDepth++;
                    Block(w.Body, depth + 1);
                    _loopDepth--;
                    Indent(depth);
                    sb.Append("}\n");
                    break;
                case KFor f:
                {
                    long step = f.Step is KConst c ? (long)c.Value : 1;
                    string v = Name(f.Variable);
                    Indent(depth);
                    sb.Append(CultureInfo.InvariantCulture,
                        $"{{ int fg_end{f.Variable.Id} = {Expr(f.End)};\n");
                    Indent(depth);
                    sb.Append(CultureInfo.InvariantCulture,
                        $"for (int {v} = {Expr(f.Start)}; {v} {(step > 0 ? "<" : ">")} fg_end{f.Variable.Id}; {v} += {step}) {{\n");
                    _loopDepth++;
                    Block(f.Body, depth + 1);
                    _loopDepth--;
                    Indent(depth);
                    sb.Append("} }\n");
                    break;
                }
                case KBreak:
                    Indent(depth);
                    sb.Append("break;\n");
                    break;
                case KContinue:
                    Indent(depth);
                    sb.Append(_loopDepth > 0 ? "continue;\n" : "return;\n"); // finir cette itération
                    break;
                default:
                    throw new InvalidOperationException(statement.ToString());
            }
        }

        private string Expr(KExpr expression)
        {
            switch (expression)
            {
                case KConst c:
                    return c.Type.Scalar switch
                    {
                        KScalar.Float32 => Float(c.Value),
                        KScalar.UInt32 => ((uint)c.Value).ToString(CultureInfo.InvariantCulture) + "u",
                        KScalar.Bool => c.Value != 0 ? "true" : "false",
                        _ => Int(c.Value)
                    };
                case KLocalRef l:
                    return Name(l.Local);
                case KParamRef p:
                    return p.Type.Scalar == KScalar.Bool ? $"(fg_s{p.Param.Index} != 0u)" : $"fg_s{p.Param.Index}";
                case KIndex x:
                    return $"fg_l{x.List.Index}.d[fg_i{x.List.Index}({Expr(x.Index)})]";
                case KLength len:
                    return $"int(fg_len{len.List.Index})";
                case KUnary u:
                    return u.Op == KUnaryOp.Not ? $"(!{Expr(u.Operand)})" : $"(-{Expr(u.Operand)})";
                case KConvert v:
                    return $"{Scalar(v.Type)}({Expr(v.Operand)})";
                case KBinary b:
                    return Binary(b);
                case KCall call:
                {
                    string args = string.Join(", ", call.Arguments.Select(Expr));
                    return call.Function switch
                    {
                        "ceil" => $"ceil({args})",
                        "abs" when call.Type.Scalar == KScalar.UInt32 => args,
                        _ => $"{call.Function}({args})"
                    };
                }
                default:
                    throw new InvalidOperationException(expression.ToString());
            }
        }

        private string Binary(KBinary b)
        {
            string l = Expr(b.Left), r = Expr(b.Right);
            KType t = b.Left.Type;
            switch (b.Op)
            {
                case KBinaryOp.Div when t.IsInteger:
                    return t.Scalar == KScalar.UInt32 ? $"fg_udiv({l}, {r})" : $"fg_idiv({l}, {r})";
                case KBinaryOp.Rem when t.IsInteger:
                    return t.Scalar == KScalar.UInt32 ? $"fg_urem({l}, {r})" : $"fg_irem({l}, {r})";
                case KBinaryOp.Rem:
                    return $"fg_frem({l}, {r})";
            }
            string op = b.Op switch
            {
                KBinaryOp.Add => "+",
                KBinaryOp.Sub => "-",
                KBinaryOp.Mul => "*",
                KBinaryOp.Div => "/",
                KBinaryOp.Eq => "==",
                KBinaryOp.Ne => "!=",
                KBinaryOp.Lt => "<",
                KBinaryOp.Le => "<=",
                KBinaryOp.Gt => ">",
                KBinaryOp.Ge => ">=",
                KBinaryOp.And => "&&",
                KBinaryOp.Or => "||",
                _ => throw new InvalidOperationException(b.Op.ToString())
            };
            return $"({l} {op} {r})";
        }

        private static string Float(double value)
        {
            float f = (float)value;
            if (float.IsNaN(f))
                return "(0.0 / 0.0)";
            if (float.IsInfinity(f))
                return f > 0 ? "(1.0 / 0.0)" : "(-1.0 / 0.0)";
            string text = f.ToString("R", CultureInfo.InvariantCulture);
            if (!text.Contains('.') && !text.Contains('E') && !text.Contains('e'))
                text += ".0";
            return text;
        }

        private static string Int(double value)
        {
            long v = (long)value;
            if (v is < int.MinValue or > int.MaxValue)
                return v < 0 ? "int(0x80000000)" : "int(0x7FFFFFFF)"; // saturé : le runtime refuse ces entrées sur le GPU
            return v == int.MinValue ? "int(0x80000000)" : v.ToString(CultureInfo.InvariantCulture);
        }
    }
}
