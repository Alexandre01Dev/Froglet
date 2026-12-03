using Froglet.Gpu.Kernel;
using Froglet.Gpu.Runtime;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Gpu;

/// <summary>
/// Le module natif `gpu` : la porte d'entrée des fonctions @gpu réécrites (`frogGpuRun`), les fonctions
/// mathématiques qu'un noyau peut appeler (aussi pour la VM), `gpuAvailable()`, `gpuDevice()`, et le type `GpuArray`.
/// </summary>
internal sealed class GpuFletModule(GpuRuntime runtime, FrogGpuOptions options) : IFletModule
{
    public const string RunFunction = "frogGpuRun";

    public FletModuleInfo Info { get; } = new("gpu", new Version(0, 1), FletApiVersion.V1);

    public void Register(FletModuleBuilder module)
    {
        module.NativeFunction(RunFunction, 2, int.MaxValue, Run, false, true,
            new FletNativeFunctionInterface(
                "Point d'entrée d'une fonction @gpu réécrite : lance le noyau sur le GPU ou les cœurs. Faux : la VM " +
                "exécute le corps d'origine (FROG_GPU_MODE=vm).",
                FletTypeFacts.Bool,
                [new FletNativeParameterInfo("options", FletTypeFacts.String),
                 new FletNativeParameterInfo("source", FletTypeFacts.String),
                 new FletNativeParameterInfo("arguments", FletTypeFacts.Any, IsOptional: true)],
                isVariadic: true));

        foreach (string name in KBuiltins.Unary.Where(n => n != "abs"))
        {
            Func<double, double> f = name switch
            {
                "sqrt" => Math.Sqrt,
                "sin" => Math.Sin,
                "cos" => Math.Cos,
                "tan" => Math.Tan,
                "exp" => Math.Exp,
                "log" => Math.Log,
                "floor" => Math.Floor,
                _ => Math.Ceiling
            };
            module.NativeFunction(name, 1, 1,
                (ref FletCallContext _, ReadOnlySpan<FletValue> a) => Number(a[0], f), true, false,
                new FletNativeFunctionInterface($"{name}(x), en Float ; dans un noyau @gpu, sur 32 bits.",
                    FletTypeFacts.Float, [new FletNativeParameterInfo("x", FletTypeFacts.Number)]));
        }
        module.NativeFunction("abs", 1, 1, Abs, true, false,
            new FletNativeFunctionInterface("Valeur absolue.", FletTypeFacts.Number,
                [new FletNativeParameterInfo("x", FletTypeFacts.Number)]));
        module.NativeFunction("pow", 2, 2,
            (ref FletCallContext _, ReadOnlySpan<FletValue> a) =>
                IsNumber(a[0]) && IsNumber(a[1])
                    ? FletCallResult.Success(FletValue.FromFloat(Math.Pow(a[0].AsFloat(), a[1].AsFloat())))
                    : FletCallResult.Failure("FLET2001", "pow attend deux nombres."),
            true, false,
            new FletNativeFunctionInterface("x à la puissance y, en Float.", FletTypeFacts.Float,
                [new FletNativeParameterInfo("x", FletTypeFacts.Number),
                 new FletNativeParameterInfo("y", FletTypeFacts.Number)]));
        module.NativeFunction("gpuAvailable", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) =>
                FletCallResult.Success(FletValue.FromBoolean(runtime.GpuAvailable)),
            false, false,
            new FletNativeFunctionInterface("Vrai si un GPU est utilisable par @gpu.", FletTypeFacts.Bool, []));
        module.NativeFunction("gpuDevice", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) =>
                FletCallResult.Success(FletValue.FromString(runtime.Describe())),
            false, true,
            new FletNativeFunctionInterface("Le GPU utilisé par @gpu, ou pourquoi il n'y en a pas.",
                FletTypeFacts.String, []));
        module.NativeFunction("gpuLastTier", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) =>
                FletCallResult.Success(FletValue.FromString(runtime.LastTier.ToString().ToLowerInvariant())),
            false, true,
            new FletNativeFunctionInterface("Où le dernier appel @gpu a tourné : vm, cpu ou gpu.",
                FletTypeFacts.String, []));

        module.NativeObjectType<GpuArray>("GpuArray",
            "Des Float32 qui restent en mémoire du GPU d'un appel @gpu à l'autre.");
        module.NativeConstructor("GpuArray", 1, 1, CreateArray,
            constructorInterface: new FletNativeFunctionInterface("Copie une liste de nombres en Float32.",
                "GpuArray", [new FletNativeParameterInfo("values", "List<Float32>")]));
        module.NativeProperty("GpuArray", "length",
            (ref FletCallContext c, ReadOnlySpan<FletValue> a) =>
                FletCallResult.Success(FletValue.FromInteger(c.ResolveNativeObject<GpuArray>("GpuArray", a[0]).Length)),
            memberInterface: new FletNativeMemberInterface("Le nombre d'éléments.", FletTypeFacts.Int));
        module.NativeMethod("GpuArray", "get", 1, 1, Get,
            memberInterface: new FletNativeMemberInterface("L'élément i (relu du GPU au besoin).", FletTypeFacts.Float,
                [new FletNativeParameterInfo("index", FletTypeFacts.Int)]));
        module.NativeMethod("GpuArray", "set", 2, 2, Set,
            memberInterface: new FletNativeMemberInterface("Écrit l'élément i.", "Void",
                [new FletNativeParameterInfo("index", FletTypeFacts.Int),
                 new FletNativeParameterInfo("value", FletTypeFacts.Number)]));
        module.NativeMethod("GpuArray", "toList", 0, 0, ToList,
            memberInterface: new FletNativeMemberInterface("Une copie en List<Float32>.", "List<Float32>"));
        module.NativeMethod("GpuArray", "release", 0, 0,
            (ref FletCallContext c, ReadOnlySpan<FletValue> a) =>
            {
                c.ResolveNativeObject<GpuArray>("GpuArray", a[0]).Release();
                return FletCallResult.Success(FletValue.Null);
            },
            memberInterface: new FletNativeMemberInterface("Rend la mémoire du GPU (les données restent).", "Void"));
    }

    private static bool IsNumber(FletValue v) => v.Kind is FletValueKind.Integer or FletValueKind.Float;

    private static FletCallResult Number(FletValue v, Func<double, double> f) => IsNumber(v)
        ? FletCallResult.Success(FletValue.FromFloat(f(v.AsFloat())))
        : FletCallResult.Failure("FLET2001", "Un nombre est attendu.");

    private static FletCallResult Abs(ref FletCallContext context, ReadOnlySpan<FletValue> a) => a[0].Kind switch
    {
        FletValueKind.Integer when a[0].AsInteger() == long.MinValue =>
            FletCallResult.Failure("FLET2003", "Integer arithmetic overflow."),
        FletValueKind.Integer => FletCallResult.Success(FletValue.FromInteger(Math.Abs(a[0].AsInteger()))),
        FletValueKind.Float => FletCallResult.Success(FletValue.FromFloat(Math.Abs(a[0].AsFloat()))),
        _ => FletCallResult.Failure("FLET2001", "abs attend un nombre.")
    };

    private static FletCallResult CreateArray(ref FletCallContext context, ReadOnlySpan<FletValue> a)
    {
        if (a[0].Kind != FletValueKind.List)
            return FletCallResult.Failure("FLET2001", "GpuArray(liste) attend une liste de nombres.");
        FletList list = a[0].AsList();
        float[] values = new float[list.Count];
        for (int i = 0; i < values.Length; i++)
        {
            FletValue v = list.GetUnchecked(i);
            if (!IsNumber(v))
                return FletCallResult.Failure("FLET2001", $"GpuArray : l'élément {i} n'est pas un nombre.");
            values[i] = (float)v.AsFloat();
        }
        return FletCallResult.Success(context.RegisterNativeObject("GpuArray", new GpuArray(values)));
    }

    private FletCallResult Get(ref FletCallContext context, ReadOnlySpan<FletValue> a)
    {
        GpuArray array = context.ResolveNativeObject<GpuArray>("GpuArray", a[0]);
        long index = a[1].AsInteger();
        if ((ulong)index >= (ulong)array.Length)
            return FletCallResult.Failure("FLET2031", $"Index {index} is out of range for a GpuArray of length {array.Length}.");
        array.EnsureCpu(runtime);
        return FletCallResult.Success(FletValue.FromFloat(array.Cpu[index]));
    }

    private FletCallResult Set(ref FletCallContext context, ReadOnlySpan<FletValue> a)
    {
        GpuArray array = context.ResolveNativeObject<GpuArray>("GpuArray", a[0]);
        long index = a[1].AsInteger();
        if ((ulong)index >= (ulong)array.Length)
            return FletCallResult.Failure("FLET2031", $"Index {index} is out of range for a GpuArray of length {array.Length}.");
        if (!IsNumber(a[2]))
            return FletCallResult.Failure("FLET2001", "GpuArray.set attend un nombre.");
        array.EnsureCpu(runtime);
        array.Cpu[index] = (float)a[2].AsFloat();
        array.MarkCpuWritten();
        return FletCallResult.Success(FletValue.Null);
    }

    private FletCallResult ToList(ref FletCallContext context, ReadOnlySpan<FletValue> a)
    {
        GpuArray array = context.ResolveNativeObject<GpuArray>("GpuArray", a[0]);
        array.EnsureCpu(runtime);
        FletValue[] items = new FletValue[array.Length];
        for (int i = 0; i < items.Length; i++)
            items[i] = FletValue.FromFloat(array.Cpu[i]);
        if (context.Runtime is not { } objects)
            return FletCallResult.Failure("FLET2001", "GpuArray.toList : ce backend ne prête pas son runtime.");
        return FletCallResult.Success(objects.AdoptList(items));
    }

    // ---- frogGpuRun ----------------------------------------------------------------------------------------------

    private FletCallResult Run(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        string optionText = arguments[0].AsString();
        string source = arguments[1].AsString();
        KernelOptions o = KernelOptions.Parse(optionText);
        GpuMode mode = options.ForcedMode ?? EnvironmentMode() ?? o.Mode;
        CompiledKernel kernel;
        try
        {
            kernel = runtime.Kernel(source, o.Workgroup);
        }
        catch (InvalidOperationException e)
        {
            return FletCallResult.Failure("FLET1930", e.Message);
        }
        KernelIr ir = kernel.Ir;
        bool hasGpuArray = ir.Parameters.Any(p => p.Type.IsGpuArray);
        if (mode == GpuMode.Vm && !hasGpuArray)
        {
            runtime.MarkVm();
            return FletCallResult.Success(FletValue.False); // la VM exécute le corps d'origine
        }
        if (mode == GpuMode.Vm)
            mode = GpuMode.Cpu;
        if (arguments.Length - 2 != ir.Parameters.Count)
            return FletCallResult.Failure("FLET2001", $"@gpu '{ir.Name}' : {ir.Parameters.Count} arguments attendus.");

        KernelFrame frame = new(ir.Parameters.Count);
        List<GpuArray?> resident = [];
        List<(KParam Param, FletList List)> lists = [];
        foreach (KParam p in ir.Parameters)
        {
            FletValue value = arguments[2 + p.Index];
            if (p.Type.IsGpuArray)
            {
                if (value.Kind != FletValueKind.NativeObject)
                    return FletCallResult.Failure("FLET2001", $"'{p.Name}' attend un GpuArray.");
                GpuArray array = context.ResolveNativeObject<GpuArray>("GpuArray", value);
                frame.Lists[p.Index] = array.Cpu;
                resident.Add(array);
                continue;
            }
            if (p.Type.IsList)
            {
                if (value.Kind != FletValueKind.List)
                    return FletCallResult.Failure("FLET2001", $"'{p.Name}' attend une liste.");
                FletList list = value.AsList();
                if (ToArray(list, p.Type.Element) is not { } data)
                    return FletCallResult.Failure("FLET2001",
                        $"'{p.Name}' : un élément n'est pas un {p.Type.Element} (@gpu '{ir.Name}').");
                frame.Lists[p.Index] = data;
                resident.Add(null);
                lists.Add((p, list));
                continue;
            }
            switch (p.Type.Scalar)
            {
                case KScalar.Float32:
                    frame.Floats[p.Index] = (float)value.AsFloat();
                    break;
                case KScalar.Bool:
                    frame.Bools[p.Index] = value.AsBoolean();
                    break;
                default:
                    frame.Ints[p.Index] = value.AsInteger();
                    break;
            }
        }

        try
        {
            runtime.Run(kernel, frame, resident, mode, o.MinItems);
        }
        catch (KernelRuntimeException e)
        {
            return FletCallResult.Failure(e.Code, e.Message);
        }
        catch (Exception e) when (CpuKernel.Translate(e) is KernelRuntimeException k)
        {
            return FletCallResult.Failure(k.Code, k.Message);
        }

        foreach ((KParam p, FletList list) in lists)
            if (p.Written)
                CopyBack(frame.Lists[p.Index]!, list);
        return FletCallResult.Success(FletValue.True);
    }

    private static GpuMode? EnvironmentMode() =>
        Environment.GetEnvironmentVariable("FROG_GPU_MODE")?.Trim().ToLowerInvariant() switch
        {
            "auto" => GpuMode.Auto,
            "gpu" => GpuMode.Gpu,
            "cpu" => GpuMode.Cpu,
            "required" => GpuMode.Required,
            "vm" => GpuMode.Vm,
            _ => null
        };

    private static Array? ToArray(FletList list, KType element)
    {
        int n = list.Count;
        switch (element.Scalar)
        {
            case KScalar.Float32:
            {
                float[] data = new float[n];
                for (int i = 0; i < n; i++)
                {
                    FletValue v = list.GetUnchecked(i);
                    if (!IsNumber(v))
                        return null;
                    data[i] = (float)v.AsFloat();
                }
                return data;
            }
            case KScalar.Int:
            {
                if (list.HoldsIntegers)
                    return list.IntegerSpan.ToArray();
                long[] data = new long[n];
                for (int i = 0; i < n; i++)
                {
                    FletValue v = list.GetUnchecked(i);
                    if (v.Kind != FletValueKind.Integer)
                        return null;
                    data[i] = v.AsInteger();
                }
                return data;
            }
            case KScalar.Int32:
            {
                int[] data = new int[n];
                for (int i = 0; i < n; i++)
                {
                    FletValue v = list.GetUnchecked(i);
                    if (v.Kind != FletValueKind.Integer || v.AsInteger() is < int.MinValue or > int.MaxValue)
                        return null;
                    data[i] = (int)v.AsInteger();
                }
                return data;
            }
            default:
            {
                uint[] data = new uint[n];
                for (int i = 0; i < n; i++)
                {
                    FletValue v = list.GetUnchecked(i);
                    if (v.Kind != FletValueKind.Integer || v.AsInteger() is < 0 or > uint.MaxValue)
                        return null;
                    data[i] = (uint)v.AsInteger();
                }
                return data;
            }
        }
    }

    private static void CopyBack(Array data, FletList list)
    {
        int n = Math.Min(data.Length, list.Count);
        switch (data)
        {
            case float[] f:
                for (int i = 0; i < n; i++)
                    list.SetFromNative(i, FletValue.FromFloat(f[i]));
                break;
            case long[] l:
                for (int i = 0; i < n; i++)
                    list.SetFromNative(i, FletValue.FromInteger(l[i]));
                break;
            case int[] s:
                for (int i = 0; i < n; i++)
                    list.SetFromNative(i, FletValue.FromInteger(s[i]));
                break;
            case uint[] u:
                for (int i = 0; i < n; i++)
                    list.SetFromNative(i, FletValue.FromInteger(u[i]));
                break;
        }
    }
}

/// <summary>Les arguments de @gpu, passés par le gestionnaire sous la forme `mode=auto;minItems=65536;workgroup=64`.</summary>
internal readonly record struct KernelOptions(GpuMode Mode, long MinItems, int Workgroup)
{
    public static string Format(string mode, long minItems, long workgroup) =>
        $"mode={mode};minItems={minItems};workgroup={workgroup}";

    public static KernelOptions Parse(string text)
    {
        GpuMode mode = GpuMode.Auto;
        long minItems = 65536;
        int workgroup = 64;
        foreach (string part in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] kv = part.Split('=', 2);
            if (kv.Length != 2)
                continue;
            switch (kv[0])
            {
                case "mode":
                    mode = kv[1] switch
                    {
                        "gpu" => GpuMode.Gpu,
                        "cpu" => GpuMode.Cpu,
                        "required" => GpuMode.Required,
                        _ => GpuMode.Auto
                    };
                    break;
                case "minItems" when long.TryParse(kv[1], out long m):
                    minItems = Math.Max(0, m);
                    break;
                case "workgroup" when int.TryParse(kv[1], out int w):
                    workgroup = Math.Clamp(w, 1, 1024);
                    break;
            }
        }
        return new KernelOptions(mode, minItems, workgroup);
    }
}
