using System.Linq.Expressions;
using System.Reflection;

namespace Froglet.Gpu.Kernel;

/// <summary>
/// The values of a call, stored by parameter index: the lists as typed arrays (float[], long[], int[],
/// uint[]), the scalars in one array per kind. The CPU fallback and the GPU path read the same frame.
/// </summary>
internal sealed class KernelFrame(int parameterCount)
{
    public readonly Array?[] Lists = new Array?[parameterCount];
    public readonly long[] Ints = new long[parameterCount];
    public readonly float[] Floats = new float[parameterCount];
    public readonly bool[] Bools = new bool[parameterCount];
}

/// <summary>An error raised by a kernel on the CPU, with the code the VM would have raised.</summary>
internal sealed class KernelRuntimeException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// The CPU fallback: the IR compiled into .NET delegates (expression trees, hence JIT machine code), run in
/// parallel in chunks on the CPU cores. `Int` integers stay 64 bits there with checked overflow, as on the
/// VM; floats are 32 bits, as on the GPU.
/// </summary>
internal sealed class CpuKernel
{
    private readonly Func<KernelFrame, long[]> _range;
    private readonly Action<KernelFrame, long, long, long> _body;

    private CpuKernel(Func<KernelFrame, long[]> range, Action<KernelFrame, long, long, long> body)
    {
        _range = range;
        _body = body;
    }

    /// <summary>Computes the parallel range `[start, end)` (prologue included).</summary>
    public (long Start, long End) Range(KernelFrame frame)
    {
        long[] r = _range(frame);
        return (r[0], r[1]);
    }

    /// <summary>Runs the iterations `start + k`, k from 0 to count - 1, in parallel.</summary>
    public void Run(KernelFrame frame, long start, long count, int maxDegree = -1)
    {
        if (count <= 0)
            return;
        int workers = maxDegree > 0 ? maxDegree : Environment.ProcessorCount;
        long chunks = Math.Min(count, (long)workers * 8);
        long per = (count + chunks - 1) / chunks;
        ParallelOptions options = new() { MaxDegreeOfParallelism = workers };
        try
        {
            Parallel.For(0, chunks, options, chunk =>
            {
                long from = chunk * per;
                long to = Math.Min(count, from + per);
                if (from < to)
                    _body(frame, start, from, to);
            });
        }
        catch (AggregateException aggregate) when (aggregate.InnerExceptions.Count > 0)
        {
            throw Translate(aggregate.InnerExceptions[0]);
        }
    }

    public static Exception Translate(Exception e) => e switch
    {
        KernelRuntimeException => e,
        DivideByZeroException => new KernelRuntimeException("FLET2002", "Division by zero."),
        OverflowException => new KernelRuntimeException("FLET2003", "Integer arithmetic overflow."),
        _ => e
    };

    public static CpuKernel Compile(KernelIr ir) => new Builder(ir).Build();

    // ---- Helpers called by the generated code ---------------------------------------------------------------------

    internal static int CheckIndex(long index, int length, string list)
    {
        if ((ulong)index >= (ulong)length)
            throw new KernelRuntimeException("FLET2031",
                $"Index {index} is out of range for the list '{list}' of length {length} in a @gpu function.");
        return (int)index;
    }

    internal static float FloatRem(float a, float b) => a % b;

    /// <summary>`Int(x)` of a float, as on the VM: truncation toward zero, FLET2009 when there is no Int.</summary>
    internal static long FloatToInt(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
            throw new KernelRuntimeException("FLET2009",
                $"Cannot convert {value.ToString(System.Globalization.CultureInfo.InvariantCulture)} to Int.");
        double truncated = Math.Truncate((double)value);
        if (truncated is < -9223372036854775808.0 or >= 9223372036854775808.0)
            throw new KernelRuntimeException("FLET2009",
                $"Cannot convert {value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} to Int: it is " +
                "outside the Int range -9223372036854775808..9223372036854775807.");
        return (long)truncated;
    }

    private sealed class Builder(KernelIr ir)
    {
        private static readonly FieldInfo ListsField = typeof(KernelFrame).GetField(nameof(KernelFrame.Lists))!;
        private static readonly FieldInfo IntsField = typeof(KernelFrame).GetField(nameof(KernelFrame.Ints))!;
        private static readonly FieldInfo FloatsField = typeof(KernelFrame).GetField(nameof(KernelFrame.Floats))!;
        private static readonly FieldInfo BoolsField = typeof(KernelFrame).GetField(nameof(KernelFrame.Bools))!;
        private static readonly MethodInfo CheckIndexMethod =
            typeof(CpuKernel).GetMethod(nameof(CheckIndex), BindingFlags.Static | BindingFlags.NonPublic)!;
        private static readonly MethodInfo FloatToIntMethod =
            typeof(CpuKernel).GetMethod(nameof(FloatToInt), BindingFlags.Static | BindingFlags.NonPublic)!;

        private readonly ParameterExpression _frame = Expression.Parameter(typeof(KernelFrame), "frame");
        private readonly Dictionary<int, ParameterExpression> _locals = [];
        private readonly Dictionary<int, ParameterExpression> _arrays = [];
        private readonly Stack<(LabelTarget Break, LabelTarget Continue)> _loops = new();
        private LabelTarget? _iterationEnd;

        public static Type ClrType(KType type) => type.IsList
            ? ClrType(type.Element).MakeArrayType()
            : type.Scalar switch
            {
                KScalar.Int => typeof(long),
                KScalar.Int32 => typeof(int),
                KScalar.UInt32 => typeof(uint),
                KScalar.Float32 => typeof(float),
                _ => typeof(bool)
            };

        private ParameterExpression Local(KLocal local)
        {
            if (!_locals.TryGetValue(local.Id, out ParameterExpression? p))
                _locals[local.Id] = p = Expression.Variable(ClrType(local.Type), local.Name);
            return p;
        }

        private List<Expression> LoadArrays()
        {
            List<Expression> loads = [];
            foreach (KParam list in ir.Lists)
            {
                ParameterExpression array = Expression.Variable(ClrType(list.Type), list.Name);
                _arrays[list.Index] = array;
                loads.Add(Expression.Assign(array, Expression.Convert(
                    Expression.ArrayIndex(Expression.Field(_frame, ListsField), Expression.Constant(list.Index)),
                    array.Type)));
            }
            return loads;
        }

        public CpuKernel Build()
        {
            // Range: prologue, then [start, end].
            List<Expression> rangeBody = LoadArrays();
            rangeBody.AddRange(ir.Prologue.Select(Statement));
            rangeBody.Add(Expression.NewArrayInit(typeof(long), Expr(ir.Start), Expr(ir.End)));
            Func<KernelFrame, long[]> range = Expression.Lambda<Func<KernelFrame, long[]>>(
                Expression.Block(_locals.Values.Concat(_arrays.Values), rangeBody), _frame).Compile();

            // Body: for k from `from` to `to`, i = start + k, one iteration.
            _locals.Clear();
            _arrays.Clear();
            ParameterExpression start = Expression.Parameter(typeof(long), "start");
            ParameterExpression from = Expression.Parameter(typeof(long), "from");
            ParameterExpression to = Expression.Parameter(typeof(long), "to");
            ParameterExpression k = Expression.Variable(typeof(long), "k");
            List<Expression> body = LoadArrays();
            body.AddRange(ir.Prologue.Select(Statement));
            LabelTarget done = Expression.Label("done");
            _iterationEnd = Expression.Label("iteration_end");
            List<Expression> iteration =
            [
                Expression.Assign(Local(ir.Index), Expression.AddChecked(start, k)),
                .. ir.Body.Select(Statement),
                Expression.Label(_iterationEnd),
                Expression.PreIncrementAssign(k)
            ];
            body.Add(Expression.Assign(k, from));
            body.Add(Expression.Loop(
                Expression.IfThenElse(Expression.LessThan(k, to), Expression.Block(iteration),
                    Expression.Break(done)),
                done));
            Action<KernelFrame, long, long, long> run = Expression.Lambda<Action<KernelFrame, long, long, long>>(
                Expression.Block(_locals.Values.Concat(_arrays.Values).Append(k), body),
                _frame, start, from, to).Compile();
            return new CpuKernel(range, run);
        }

        private Expression Block(IEnumerable<KStmt> statements)
        {
            List<Expression> list = statements.Select(Statement).ToList();
            return list.Count == 0 ? Expression.Empty() : Expression.Block(typeof(void), list);
        }

        private Expression Statement(KStmt statement)
        {
            switch (statement)
            {
                case KDeclare d:
                    return Expression.Assign(Local(d.Local), Expr(d.Value));
                case KAssign a:
                    return Expression.Assign(Local(a.Local), Expr(a.Value));
                case KStore s:
                {
                    ParameterExpression array = _arrays[s.List.Index];
                    Expression index = Expression.Call(CheckIndexMethod, Expr(s.Index),
                        Expression.ArrayLength(array), Expression.Constant(s.List.Name));
                    return Expression.Assign(Expression.ArrayAccess(array, index), Expr(s.Value));
                }
                case KIf i:
                    return Expression.IfThenElse(Expr(i.Condition), Block(i.Then), Block(i.Else));
                case KWhile w:
                {
                    LabelTarget brk = Expression.Label("break");
                    LabelTarget cont = Expression.Label("continue");
                    _loops.Push((brk, cont));
                    Expression body = Block(w.Body);
                    _loops.Pop();
                    return Expression.Loop(
                        Expression.IfThenElse(Expr(w.Condition), body, Expression.Break(brk)), brk, cont);
                }
                case KFor f:
                {
                    LabelTarget brk = Expression.Label("break");
                    LabelTarget cont = Expression.Label("continue");
                    ParameterExpression v = Local(f.Variable);
                    ParameterExpression end = Expression.Variable(typeof(long), "end");
                    long step = f.Step is KConst c ? (long)c.Value : 1;
                    _loops.Push((brk, cont));
                    Expression body = Block(f.Body);
                    _loops.Pop();
                    Expression test = step > 0 ? Expression.LessThan(v, end) : Expression.GreaterThan(v, end);
                    return Expression.Block([end],
                        Expression.Assign(v, Expr(f.Start)),
                        Expression.Assign(end, Expr(f.End)),
                        Expression.Loop(
                            Expression.IfThenElse(test,
                                Expression.Block(body, Expression.Label(cont),
                                    Expression.AddAssignChecked(v, Expression.Constant(step))),
                                Expression.Break(brk)),
                            brk));
                }
                case KBreak:
                    return Expression.Break(_loops.Peek().Break);
                case KContinue:
                    return _loops.Count > 0
                        ? Expression.Continue(_loops.Peek().Continue)
                        : Expression.Goto(_iterationEnd!);
                default:
                    throw new InvalidOperationException(statement.ToString());
            }
        }

        private Expression Expr(KExpr expression)
        {
            switch (expression)
            {
                case KConst c:
                    return c.Type.Scalar switch
                    {
                        KScalar.Int => Expression.Constant((long)c.Value),
                        KScalar.Int32 => Expression.Constant((int)c.Value),
                        KScalar.UInt32 => Expression.Constant((uint)c.Value),
                        KScalar.Float32 => Expression.Constant((float)c.Value),
                        _ => Expression.Constant(c.Value != 0)
                    };
                case KLocalRef l:
                    return Local(l.Local);
                case KParamRef p:
                    return p.Type.Scalar switch
                    {
                        KScalar.Float32 => Expression.ArrayIndex(Expression.Field(_frame, FloatsField),
                            Expression.Constant(p.Param.Index)),
                        KScalar.Bool => Expression.ArrayIndex(Expression.Field(_frame, BoolsField),
                            Expression.Constant(p.Param.Index)),
                        _ => Expression.Convert(Expression.ArrayIndex(Expression.Field(_frame, IntsField),
                            Expression.Constant(p.Param.Index)), ClrType(p.Type))
                    };
                case KIndex x:
                {
                    ParameterExpression array = _arrays[x.List.Index];
                    return Expression.ArrayIndex(array, Expression.Call(CheckIndexMethod, Expr(x.Index),
                        Expression.ArrayLength(array), Expression.Constant(x.List.Name)));
                }
                case KLength len:
                    return Expression.Convert(Expression.ArrayLength(_arrays[len.List.Index]), typeof(long));
                case KUnary u:
                    return u.Op == KUnaryOp.Not
                        ? Expression.Not(Expr(u.Operand))
                        : u.Type.IsFloat ? Expression.Negate(Expr(u.Operand)) : Expression.NegateChecked(Expr(u.Operand));
                case KConvert v:
                    return Convert(Expr(v.Operand), v.Operand.Type, v.Type);
                case KBinary b:
                    return Binary(b);
                case KCall call:
                    return Call(call);
                default:
                    throw new InvalidOperationException(expression.ToString());
            }
        }

        private static Expression Convert(Expression value, KType from, KType to)
        {
            Type target = ClrType(to);
            if (from.IsFloat && to.IsInteger)
            {
                // Int(x): FLET2009 on NaN, the infinities and out of range, then the implicit integer narrowing.
                Expression asLong = Expression.Call(FloatToIntMethod, value);
                return target == typeof(long) ? asLong : Expression.ConvertChecked(asLong, target);
            }
            return to.IsFloat ? Expression.Convert(value, target) : Expression.ConvertChecked(value, target);
        }

        private Expression Binary(KBinary b)
        {
            Expression l = Expr(b.Left), r = Expr(b.Right);
            bool isFloat = b.Left.Type.IsFloat;
            return b.Op switch
            {
                KBinaryOp.Add => isFloat ? Expression.Add(l, r) : Expression.AddChecked(l, r),
                KBinaryOp.Sub => isFloat ? Expression.Subtract(l, r) : Expression.SubtractChecked(l, r),
                KBinaryOp.Mul => isFloat ? Expression.Multiply(l, r) : Expression.MultiplyChecked(l, r),
                KBinaryOp.Div => Expression.Divide(l, r),
                KBinaryOp.Rem => Expression.Modulo(l, r),
                KBinaryOp.Eq => Expression.Equal(l, r),
                KBinaryOp.Ne => Expression.NotEqual(l, r),
                KBinaryOp.Lt => Expression.LessThan(l, r),
                KBinaryOp.Le => Expression.LessThanOrEqual(l, r),
                KBinaryOp.Gt => Expression.GreaterThan(l, r),
                KBinaryOp.Ge => Expression.GreaterThanOrEqual(l, r),
                KBinaryOp.And => Expression.AndAlso(l, r),
                KBinaryOp.Or => Expression.OrElse(l, r),
                _ => throw new InvalidOperationException(b.Op.ToString())
            };
        }

        private Expression Call(KCall call)
        {
            Expression[] args = call.Arguments.Select(Expr).ToArray();
            Type t = ClrType(call.Type);
            switch (call.Function)
            {
                case "min":
                    return Expression.Call(typeof(Math).GetMethod(nameof(Math.Min), [t, t])!, args);
                case "max":
                    return Expression.Call(typeof(Math).GetMethod(nameof(Math.Max), [t, t])!, args);
                case "clamp":
                    return Expression.Call(typeof(Math).GetMethod(nameof(Math.Min), [t, t])!,
                        Expression.Call(typeof(Math).GetMethod(nameof(Math.Max), [t, t])!, args[0], args[1]), args[2]);
                case "abs":
                    return t == typeof(uint)
                        ? args[0]
                        : Expression.Call(typeof(Math).GetMethod(nameof(Math.Abs), [t])!, args[0]);
                default:
                    string name = call.Function switch
                    {
                        "sqrt" => nameof(MathF.Sqrt),
                        "sin" => nameof(MathF.Sin),
                        "cos" => nameof(MathF.Cos),
                        "tan" => nameof(MathF.Tan),
                        "exp" => nameof(MathF.Exp),
                        "log" => nameof(MathF.Log),
                        "pow" => nameof(MathF.Pow),
                        "floor" => nameof(MathF.Floor),
                        "ceil" => nameof(MathF.Ceiling),
                        _ => throw new InvalidOperationException(call.Function)
                    };
                    return Expression.Call(
                        typeof(MathF).GetMethod(name, args.Select(_ => typeof(float)).ToArray())!, args);
            }
        }
    }
}
