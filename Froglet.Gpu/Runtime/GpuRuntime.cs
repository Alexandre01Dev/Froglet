using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Froglet.Gpu.Kernel;

namespace Froglet.Gpu.Runtime;

/// <summary>Où un appel @gpu a tourné : pour les tests, l'exemple et la boîte noire de l'hôte.</summary>
public enum GpuTier
{
    Vm,
    Cpu,
    Gpu
}

/// <summary>Le mode d'un noyau : l'argument `mode` de @gpu, ou `FROG_GPU_MODE` qui passe avant.</summary>
public enum GpuMode
{
    Auto,
    Gpu,
    Cpu,
    Required,
    Vm
}

/// <summary>Les réglages de l'hôte.</summary>
public sealed class FrogGpuOptions
{
    /// <summary>Accepter un GPU logiciel (lavapipe, WARP) : pour les tests ; plus lent que le repli CPU.</summary>
    public bool AllowSoftwareGpu { get; set; }

    /// <summary>Remplace le `mode` de chaque @gpu (sinon `FROG_GPU_MODE`, sinon l'annotation).</summary>
    public GpuMode? ForcedMode { get; set; }

    /// <summary>La mémoire GPU allouée (+) et rendue (-) : un hôte y branche un compte frog-memory.</summary>
    public Action<long>? OnGpuMemory { get; set; }

    /// <summary>Chaque appel @gpu : nom, palier, éléments, durée. Un hôte y branche sa boîte noire.</summary>
    public Action<string, GpuTier, long, TimeSpan>? OnRun { get; set; }

    /// <summary>Cœurs du repli CPU (0 : tous).</summary>
    public int CpuWorkers { get; set; }
}

/// <summary>Un noyau prêt : l'IR, le délégué CPU, le GLSL, et le pipeline GPU créé au premier besoin.</summary>
internal sealed class CompiledKernel
{
    public required KernelIr Ir { get; init; }
    public required CpuKernel Cpu { get; init; }
    public required string Glsl { get; init; }
    public required GlslEmitter.MetaLayout Layout { get; init; }
    public required bool GpuCompatible { get; init; }
    public required bool PrologueReadsElements { get; init; }
    public ulong Pipeline;
    public bool PipelineFailed;
    // Temps mesurés par élément (transferts compris), pour choisir le palier en mode auto. NaN : pas encore mesuré.
    public double CpuNsPerItem = double.NaN;
    public double GpuNsPerItem = double.NaN;
}

/// <summary>
/// L'environnement d'exécution de @gpu, un par processus : un contexte frog-gpu ouvert au premier besoin, les
/// noyaux compilés en cache (par source), et le choix du palier à chaque appel.
/// </summary>
public sealed unsafe class GpuRuntime : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, CompiledKernel> _kernels = new(StringComparer.Ordinal);
    private readonly FrogGpuOptions _options;
    private ulong _context;
    private bool _contextTried;
    private string? _noGpuReason;
    private string _deviceName = "";
    private bool _software;
    private GCHandle _self;

    public GpuRuntime(FrogGpuOptions? options = null)
    {
        _options = options ?? new FrogGpuOptions();
        _self = GCHandle.Alloc(this, GCHandleType.Weak);
    }

    /// <summary>Le dernier palier utilisé, pour les tests.</summary>
    public GpuTier LastTier { get; private set; }

    /// <summary>Le dernier appel a laissé la VM exécuter le corps d'origine (FROG_GPU_MODE=vm).</summary>
    internal void MarkVm()
    {
        LastTier = GpuTier.Vm;
        LastCpuReason = "mode vm";
    }

    /// <summary>Pourquoi le dernier appel n'a pas pris le GPU, s'il ne l'a pas pris.</summary>
    public string? LastCpuReason { get; private set; }

    /// <summary>Le nom de l'appareil, ou la raison de son absence.</summary>
    public string Describe()
    {
        lock (_gate)
        {
            EnsureContext();
            return _context != 0 ? _deviceName + (_software ? " (logiciel)" : "") : "pas de GPU : " + _noGpuReason;
        }
    }

    /// <summary>Vrai si un GPU est utilisable (le contexte est ouvert au premier appel).</summary>
    public bool GpuAvailable
    {
        get
        {
            lock (_gate)
            {
                EnsureContext();
                return _context != 0;
            }
        }
    }

    private void EnsureContext()
    {
        if (_contextTried)
            return;
        _contextTried = true;
        if (!FgpuNative.IsLoaded)
        {
            _noGpuReason = "bibliothèque frog_gpu introuvable (FROG_GPU_LIBRARY)";
            return;
        }
        FgpuNative.ContextDesc desc = default;
        desc.Size = (uint)sizeof(FgpuNative.ContextDesc);
        desc.Flags = _options.AllowSoftwareGpu ? FgpuNative.FlagAllowSoftware : 0;
        desc.OnMemory = &OnMemory;
        desc.MemoryUser = (void*)GCHandle.ToIntPtr(_self);
        ulong context = 0;
        int status = FgpuNative.fgpu_context_create(&desc, &context);
        if (status != FgpuNative.Ok)
        {
            _noGpuReason = FgpuNative.LastError();
            return;
        }
        FgpuNative.ContextInfo info = default;
        info.Size = (uint)sizeof(FgpuNative.ContextInfo);
        FgpuNative.fgpu_context_info_get(context, &info);
        _deviceName = Marshal.PtrToStringUTF8((IntPtr)info.DeviceName) ?? "";
        _software = info.DeviceType == FgpuNative.DeviceSoftware;
        _context = context;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnMemory(void* user, long delta, uint kind)
    {
        if (GCHandle.FromIntPtr((IntPtr)user).Target is GpuRuntime runtime)
            runtime._options.OnGpuMemory?.Invoke(delta);
    }

    internal CompiledKernel Kernel(string source, int workgroup)
    {
        string key = workgroup + "\n" + source;
        lock (_gate)
        {
            if (_kernels.TryGetValue(key, out CompiledKernel? cached))
                return cached;
        }
        KernelIr ir = KernelTranslator.Parse(source);
        CompiledKernel kernel = new()
        {
            Ir = ir,
            Cpu = CpuKernel.Compile(ir),
            Glsl = GlslEmitter.Emit(ir, workgroup),
            Layout = GlslEmitter.Layout(ir),
            GpuCompatible = ConstantsFit32(ir) && ir.Lists.Count() + 1 <= 16,
            PrologueReadsElements = ReadsElements(ir)
        };
        lock (_gate)
        {
            return _kernels.TryAdd(key, kernel) ? kernel : _kernels[key];
        }
    }

    /// <summary>Le prologue ou les bornes de l'intervalle lisent-ils des éléments de liste ?</summary>
    private static bool ReadsElements(KernelIr ir)
    {
        bool reads = false;
        void Visit(KExpr e)
        {
            switch (e)
            {
                case KIndex: reads = true; break;
                case KUnary u: Visit(u.Operand); break;
                case KConvert v: Visit(v.Operand); break;
                case KBinary b: Visit(b.Left); Visit(b.Right); break;
                case KCall c: foreach (KExpr a in c.Arguments) Visit(a); break;
            }
        }
        foreach (KStmt s in ir.Prologue)
            if (s is KDeclare d)
                Visit(d.Value);
        Visit(ir.Start);
        Visit(ir.End);
        return reads;
    }

    private static bool ConstantsFit32(KernelIr ir)
    {
        bool ok = true;
        void Visit(KExpr e)
        {
            switch (e)
            {
                case KConst { Type.IsInteger: true } c when c.Value is < int.MinValue or > uint.MaxValue:
                    ok = false;
                    break;
                case KIndex x: Visit(x.Index); break;
                case KUnary u: Visit(u.Operand); break;
                case KConvert v: Visit(v.Operand); break;
                case KBinary b: Visit(b.Left); Visit(b.Right); break;
                case KCall c: foreach (KExpr a in c.Arguments) Visit(a); break;
            }
        }
        void Stmts(IEnumerable<KStmt> statements)
        {
            foreach (KStmt s in statements)
                switch (s)
                {
                    case KDeclare d: Visit(d.Value); break;
                    case KAssign a: Visit(a.Value); break;
                    case KStore st: Visit(st.Index); Visit(st.Value); break;
                    case KIf i: Visit(i.Condition); Stmts(i.Then); Stmts(i.Else); break;
                    case KWhile w: Visit(w.Condition); Stmts(w.Body); break;
                    case KFor f:
                        Visit(f.Start); Visit(f.End);
                        if (f.Step is not null) Visit(f.Step);
                        Stmts(f.Body);
                        break;
                }
        }
        Stmts(ir.Prologue);
        Stmts(ir.Body);
        return ok;
    }

    /// <summary>
    /// Lance un noyau sur des arguments déjà convertis. Choisit le palier, exécute, et laisse les résultats dans le
    /// cadre (le module recopie ensuite les listes écrites vers Froglet).
    /// </summary>
    internal GpuTier Run(CompiledKernel kernel, KernelFrame frame, IReadOnlyList<GpuArray?> resident, GpuMode mode,
        long minItems)
    {
        Stopwatch watch = Stopwatch.StartNew();
        // L'intervalle se calcule sur le CPU (prologue compris) ; un GpuArray lu dans le prologue doit y être à jour.
        if (kernel.PrologueReadsElements)
            foreach (GpuArray? array in resident)
                array?.EnsureCpu(this);
        (long start, long end) = kernel.Cpu.Range(frame);
        long count = Math.Max(0, end - start);

        GpuTier tier = Choose(kernel, frame, resident, mode, minItems, start, count, out string? reason);
        LastCpuReason = reason;
        if (tier == GpuTier.Gpu)
        {
            try
            {
                RunGpu(kernel, frame, resident, start, count);
            }
            catch (GpuUnavailableException e) when (mode != GpuMode.Required)
            {
                LastCpuReason = e.Message;
                tier = GpuTier.Cpu;
            }
        }
        if (tier == GpuTier.Cpu)
        {
            foreach (GpuArray? array in resident)
                array?.EnsureCpu(this);
            kernel.Cpu.Run(frame, start, count, _options.CpuWorkers);
            int position = 0;
            foreach (KParam list in kernel.Ir.Lists)
                if (resident[position++] is { } array && list.Written)
                    array.MarkCpuWritten();
        }
        watch.Stop();
        if (count > 0)
        {
            double perItem = watch.Elapsed.TotalNanoseconds / count;
            lock (_gate)
            {
                if (tier == GpuTier.Gpu)
                    kernel.GpuNsPerItem = double.IsNaN(kernel.GpuNsPerItem) ? perItem : (kernel.GpuNsPerItem + perItem) / 2;
                else
                    kernel.CpuNsPerItem = double.IsNaN(kernel.CpuNsPerItem) ? perItem : (kernel.CpuNsPerItem + perItem) / 2;
            }
        }
        LastTier = tier;
        _options.OnRun?.Invoke(kernel.Ir.Name, tier, count, watch.Elapsed);
        return tier;
    }

    private GpuTier Choose(CompiledKernel kernel, KernelFrame frame, IReadOnlyList<GpuArray?> resident, GpuMode mode,
        long minItems, long start, long count, out string? reason)
    {
        reason = null;
        if (mode == GpuMode.Cpu)
        {
            reason = "mode cpu";
            return GpuTier.Cpu;
        }
        bool residentOnGpu = resident.Any(a => a is { GpuValid: true });
        if (mode == GpuMode.Auto && count < minItems && !residentOnGpu)
        {
            reason = $"{count} éléments < minItems ({minItems}) : la copie vers le GPU coûterait plus";
            return GpuTier.Cpu;
        }
        string? why = GpuBlocker(kernel, frame, start, count);
        if (why is null)
        {
            lock (_gate)
            {
                EnsureContext();
                if (_context == 0)
                    why = "pas de GPU : " + _noGpuReason;
            }
        }
        if (why is not null)
        {
            if (mode == GpuMode.Required)
                throw new KernelRuntimeException("FLET2030", $"@gpu(mode: \"required\") : {why}.");
            reason = why;
            return GpuTier.Cpu;
        }
        if (mode == GpuMode.Auto && !residentOnGpu && !double.IsNaN(kernel.CpuNsPerItem) &&
            !double.IsNaN(kernel.GpuNsPerItem) && kernel.CpuNsPerItem < kernel.GpuNsPerItem)
        {
            reason = $"le CPU a été plus rapide ({kernel.CpuNsPerItem:F1} ns contre {kernel.GpuNsPerItem:F1} ns par élément)";
            return GpuTier.Cpu;
        }
        if (mode == GpuMode.Auto && !residentOnGpu && double.IsNaN(kernel.CpuNsPerItem) &&
            !double.IsNaN(kernel.GpuNsPerItem))
        {
            reason = "mesure du CPU, pour comparer";
            return GpuTier.Cpu;
        }
        return GpuTier.Gpu;
    }

    /// <summary>Ce qui empêche le GPU pour ces données : entiers au-delà de 32 bits, trop d'éléments.</summary>
    private static string? GpuBlocker(CompiledKernel kernel, KernelFrame frame, long start, long count)
    {
        if (!kernel.GpuCompatible)
            return "une constante entière dépasse 32 bits, ou plus de 15 listes";
        if (count > uint.MaxValue || start is < int.MinValue or > int.MaxValue || start + count > (long)int.MaxValue + 1)
            return "l'intervalle dépasse les indices 32 bits du GPU";
        foreach (KParam p in kernel.Ir.Parameters)
        {
            if (p.Type.IsList)
            {
                if (frame.Lists[p.Index] is long[] longs && longs.Any(v => v is < int.MinValue or > int.MaxValue))
                    return $"la liste '{p.Name}' contient un Int au-delà de 32 bits";
                if (frame.Lists[p.Index]!.Length > int.MaxValue / 4)
                    return $"la liste '{p.Name}' est trop grande";
            }
            else if (p.Type.Scalar == KScalar.Int && frame.Ints[p.Index] is < int.MinValue or > int.MaxValue)
                return $"le paramètre '{p.Name}' dépasse 32 bits";
        }
        return null;
    }

    private void Check(int status, string what)
    {
        if (status == FgpuNative.Ok)
            return;
        string message = $"{what} : {FgpuNative.LastError()}";
        if (status == FgpuNative.EDeviceLost)
        {
            // L'appareil est perdu : on rend le contexte, et la suite passe au CPU.
            FgpuNative.fgpu_context_destroy(_context);
            _context = 0;
            _noGpuReason = "appareil perdu";
            foreach (CompiledKernel k in _kernels.Values)
                k.Pipeline = 0;
        }
        throw new GpuUnavailableException(message);
    }

    internal ulong CreateBuffer(ulong bytes)
    {
        ulong buffer = 0;
        Check(FgpuNative.fgpu_buffer_create(_context, Math.Max(bytes, 4), &buffer), "tampon");
        return buffer;
    }

    internal void DestroyBuffer(ulong buffer)
    {
        if (buffer != 0 && _context != 0)
            FgpuNative.fgpu_buffer_destroy(_context, buffer);
    }

    internal void Upload(ulong buffer, Array data)
    {
        GCHandle pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            ulong bytes = (ulong)Buffer.ByteLength(data);
            if (bytes > 0)
                Check(FgpuNative.fgpu_buffer_write(_context, buffer, 0, (void*)pin.AddrOfPinnedObject(), bytes), "envoi");
        }
        finally
        {
            pin.Free();
        }
    }

    internal void Download(ulong buffer, Array data)
    {
        GCHandle pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            ulong bytes = (ulong)Buffer.ByteLength(data);
            if (bytes > 0)
                Check(FgpuNative.fgpu_buffer_read(_context, buffer, 0, (void*)pin.AddrOfPinnedObject(), bytes), "relecture");
        }
        finally
        {
            pin.Free();
        }
    }

    private void RunGpu(CompiledKernel kernel, KernelFrame frame, IReadOnlyList<GpuArray?> resident, long start,
        long count)
    {
        lock (_gate)
        {
            if (_context == 0)
                throw new GpuUnavailableException("pas de GPU");
            if (kernel.PipelineFailed)
                throw new GpuUnavailableException("le noyau n'a pas compilé pour le GPU");
            if (kernel.Pipeline == 0)
            {
                byte[] glsl = Encoding.UTF8.GetBytes(kernel.Glsl);
                byte[] label = Encoding.UTF8.GetBytes(kernel.Ir.Name + "\0");
                fixed (byte* code = glsl)
                fixed (byte* name = label)
                {
                    FgpuNative.PipelineDesc desc = default;
                    desc.Size = (uint)sizeof(FgpuNative.PipelineDesc);
                    desc.CodeKind = FgpuNative.CodeGlsl;
                    desc.Code = code;
                    desc.CodeSize = (nuint)glsl.Length;
                    desc.BindingCount = (uint)(kernel.Ir.Lists.Count() + 1);
                    desc.PushBytes = 8;
                    desc.Label = name;
                    ulong pipeline = 0;
                    int status = FgpuNative.fgpu_pipeline_create(_context, &desc, &pipeline);
                    if (status != FgpuNative.Ok)
                    {
                        kernel.PipelineFailed = true;
                        throw new GpuUnavailableException("le noyau n'a pas compilé pour le GPU : " + FgpuNative.LastError());
                    }
                    kernel.Pipeline = pipeline;
                }
            }

            // FgMeta : erreur, début, longueurs, scalaires.
            uint[] meta = new uint[kernel.Layout.Words];
            meta[GlslEmitter.MetaLayout.StartWord] = unchecked((uint)(int)start);
            List<ulong> owned = [];
            List<ulong> bindings = [];
            try
            {
                ulong metaBuffer = CreateBuffer((ulong)meta.Length * 4);
                owned.Add(metaBuffer);
                bindings.Add(metaBuffer);
                int listPosition = 0;
                foreach (KParam p in kernel.Ir.Parameters)
                {
                    if (!p.Type.IsList)
                    {
                        int word = kernel.Layout.ScalarWord[p.Index];
                        meta[word] = p.Type.Scalar switch
                        {
                            KScalar.Float32 => BitConverter.SingleToUInt32Bits(frame.Floats[p.Index]),
                            KScalar.Bool => frame.Bools[p.Index] ? 1u : 0u,
                            _ => unchecked((uint)frame.Ints[p.Index])
                        };
                        continue;
                    }
                    Array data = frame.Lists[p.Index]!;
                    meta[kernel.Layout.LengthWord[p.Index]] = (uint)data.Length;
                    GpuArray? array = resident[listPosition++];
                    if (array is not null)
                    {
                        bindings.Add(array.EnsureGpu(this));
                        continue;
                    }
                    Array upload = data is long[] longs ? Array.ConvertAll(longs, v => (int)v) : data;
                    ulong buffer = CreateBuffer((ulong)Buffer.ByteLength(upload));
                    owned.Add(buffer);
                    Upload(buffer, upload);
                    bindings.Add(buffer);
                }
                Upload(metaBuffer, meta);
                ulong[] binds = bindings.ToArray();
                fixed (ulong* b = binds)
                    Check(FgpuNative.fgpu_run_1d(_context, kernel.Pipeline, b, (uint)binds.Length, null, 0, 0,
                        (ulong)count), "calcul");
                uint[] err = new uint[1];
                GCHandle pin = GCHandle.Alloc(err, GCHandleType.Pinned);
                try
                {
                    Check(FgpuNative.fgpu_buffer_read(_context, metaBuffer, 0, (void*)pin.AddrOfPinnedObject(), 4),
                        "relecture");
                }
                finally
                {
                    pin.Free();
                }
                if ((err[0] & GlslEmitter.ErrorIndex) != 0)
                    throw new KernelRuntimeException("FLET2031",
                        $"An index is out of range for a list in the @gpu function '{kernel.Ir.Name}'.");
                if ((err[0] & GlslEmitter.ErrorDivideByZero) != 0)
                    throw new KernelRuntimeException("FLET2002", "Division by zero.");

                // Relecture des listes écrites ; un GpuArray reste sur le GPU.
                int bindingIndex = 1;
                listPosition = 0;
                foreach (KParam p in kernel.Ir.Lists)
                {
                    ulong buffer = binds[bindingIndex++];
                    if (resident[listPosition++] is { } array)
                    {
                        if (p.Written)
                            array.MarkGpuWritten();
                        continue;
                    }
                    if (!p.Written)
                        continue;
                    Array data = frame.Lists[p.Index]!;
                    if (data is long[] longs)
                    {
                        int[] back = new int[longs.Length];
                        Download(buffer, back);
                        for (int i = 0; i < back.Length; i++)
                            longs[i] = back[i];
                    }
                    else
                    {
                        Download(buffer, data);
                    }
                }
            }
            finally
            {
                foreach (ulong buffer in owned)
                    DestroyBuffer(buffer);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_context != 0)
                FgpuNative.fgpu_context_destroy(_context);
            _context = 0;
            _contextTried = true;
            _noGpuReason = "environnement fermé";
        }
        if (_self.IsAllocated)
            _self.Free();
    }
}

/// <summary>Le GPU a refusé ou manque : en mode auto, le calcul passe au CPU.</summary>
internal sealed class GpuUnavailableException(string message) : Exception(message);
