using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Froglet.Gpu.Kernel;

namespace Froglet.Gpu.Runtime;

/// <summary>Where a @gpu call ran: for the tests, the example and the host's black box.</summary>
public enum GpuTier
{
    Vm,
    Cpu,
    Gpu
}

/// <summary>A kernel's mode: the `mode` argument of @gpu, or `FROG_GPU_MODE`, which takes precedence.</summary>
public enum GpuMode
{
    Auto,
    Gpu,
    Cpu,
    Required,
    Vm
}

/// <summary>The host's settings.</summary>
/// <example>
/// A host that accounts GPU memory and logs every call:
/// <code>
/// GpuRuntime gpu = FrogGpu.Register(builder, new FrogGpuOptions
/// {
///     OnGpuMemory = delta => account.Add(delta),     // +16 when a 4-element GpuArray goes to the GPU, -16 at release
///     OnRun = (name, tier, items, time) =>
///         Console.WriteLine($"{name}: {items} on {tier}"), // "saxpy: 8 on Gpu", or "saxpy: 8 on Cpu" without a GPU
/// });
/// </code>
/// </example>
public sealed class FrogGpuOptions
{
    /// <summary>Accept a software GPU (lavapipe, WARP): for the tests; slower than the CPU fallback.</summary>
    public bool AllowSoftwareGpu { get; set; }

    /// <summary>Overrides the `mode` of every @gpu (otherwise `FROG_GPU_MODE`, otherwise the annotation).</summary>
    public GpuMode? ForcedMode { get; set; }

    /// <summary>GPU memory allocated (+) and released (-): a host plugs a frog-memory account into it.</summary>
    public Action<long>? OnGpuMemory { get; set; }

    /// <summary>Every @gpu call: name, tier, elements, duration. A host plugs its black box into it.</summary>
    public Action<string, GpuTier, long, TimeSpan>? OnRun { get; set; }

    /// <summary>Cores used by the CPU fallback (0: all).</summary>
    public int CpuWorkers { get; set; }
}

/// <summary>A ready kernel: the IR, the CPU delegate, the GLSL, and the GPU pipeline created when first needed.</summary>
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
    // Measured time per element (transfers included), to choose the tier in auto mode. NaN: not measured yet.
    public double CpuNsPerItem = double.NaN;
    public double GpuNsPerItem = double.NaN;
}

/// <summary>
/// The @gpu runtime, one per process: a frog-gpu context opened when first needed, the compiled kernels cached (by
/// source), and the choice of tier on every call.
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

    /// <summary>The last tier used, for the tests.</summary>
    public GpuTier LastTier { get; private set; }

    /// <summary>The last call let the VM run the original body (FROG_GPU_MODE=vm).</summary>
    internal void MarkVm()
    {
        LastTier = GpuTier.Vm;
        LastCpuReason = "vm mode";
    }

    /// <summary>Why the last call did not use the GPU, if it did not.</summary>
    public string? LastCpuReason { get; private set; }

    /// <summary>The device name, or the reason there is none.</summary>
    public string Describe()
    {
        lock (_gate)
        {
            EnsureContext();
            return _context != 0 ? _deviceName + (_software ? " (software)" : "") : "no GPU: " + _noGpuReason;
        }
    }

    /// <summary>True if a GPU is usable (the context is opened on the first call).</summary>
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
            _noGpuReason = "frog_gpu library not found (FROG_GPU_LIBRARY)";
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
        if (FgpuNative.fgpu_context_info_get(context, &info) != FgpuNative.Ok)
        {
            // A context that cannot describe its device (an ABI mismatch on the struct) is not used: no GPU.
            _noGpuReason = FgpuNative.LastError();
            _ = FgpuNative.fgpu_context_destroy(context); // a failed destroy leaves nothing more to release
            return;
        }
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

    /// <summary>Do the prologue or the range bounds read list elements?</summary>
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
                // A UInt32 constant is emitted as a uint, every other integer as an int (GlslEmitter saturates beyond).
                case KConst { Type.IsInteger: true } c when c.Type.Scalar == KScalar.UInt32
                    ? c.Value is < 0 or > uint.MaxValue
                    : c.Value is < int.MinValue or > int.MaxValue:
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
    /// Runs a kernel on already converted arguments. Chooses the tier, runs, and leaves the results in the frame (the
    /// module then copies the written lists back to Froglet).
    /// </summary>
    internal GpuTier Run(CompiledKernel kernel, KernelFrame frame, IReadOnlyList<GpuArray?> resident, GpuMode mode,
        long minItems)
    {
        Stopwatch watch = Stopwatch.StartNew();
        // The range is computed on the CPU (prologue included); a GpuArray read in the prologue must be up to date there.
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
            catch (GpuUnavailableException e)
            {
                if (mode == GpuMode.Required)
                    throw new KernelRuntimeException("FLET2030", $"@gpu(mode: \"required\"): {e.Message}.");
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
            reason = "cpu mode";
            return GpuTier.Cpu;
        }
        bool residentOnGpu = resident.Any(a => a is { GpuValid: true });
        if (mode == GpuMode.Auto && count < minItems && !residentOnGpu)
        {
            reason = $"{count} elements < minItems ({minItems}): copying to the GPU would cost more";
            return GpuTier.Cpu;
        }
        string? why = GpuBlocker(kernel, frame, start, count);
        if (why is null)
        {
            lock (_gate)
            {
                EnsureContext();
                if (_context == 0)
                    why = "no GPU: " + _noGpuReason;
            }
        }
        if (why is not null)
        {
            if (mode == GpuMode.Required)
                throw new KernelRuntimeException("FLET2030", $"@gpu(mode: \"required\"): {why}.");
            reason = why;
            return GpuTier.Cpu;
        }
        if (mode == GpuMode.Auto && !residentOnGpu && !double.IsNaN(kernel.CpuNsPerItem) &&
            !double.IsNaN(kernel.GpuNsPerItem) && kernel.CpuNsPerItem < kernel.GpuNsPerItem)
        {
            reason = $"the CPU was faster ({kernel.CpuNsPerItem:F1} ns versus {kernel.GpuNsPerItem:F1} ns per element)";
            return GpuTier.Cpu;
        }
        if (mode == GpuMode.Auto && !residentOnGpu && double.IsNaN(kernel.CpuNsPerItem) &&
            !double.IsNaN(kernel.GpuNsPerItem))
        {
            reason = "measuring the CPU, for comparison";
            return GpuTier.Cpu;
        }
        return GpuTier.Gpu;
    }

    /// <summary>What prevents the GPU for this data: integers beyond 32 bits, too many elements.</summary>
    private static string? GpuBlocker(CompiledKernel kernel, KernelFrame frame, long start, long count)
    {
        if (!kernel.GpuCompatible)
            return "an integer constant exceeds 32 bits, or more than 15 lists";
        if (count > uint.MaxValue || start is < int.MinValue or > int.MaxValue || start + count > (long)int.MaxValue + 1)
            return "the range exceeds the GPU's 32-bit indices";
        foreach (KParam p in kernel.Ir.Parameters)
        {
            if (p.Type.IsList)
            {
                if (frame.Lists[p.Index] is long[] longs && longs.Any(v => v is < int.MinValue or > int.MaxValue))
                    return $"the list '{p.Name}' contains an Int beyond 32 bits";
                if (frame.Lists[p.Index]!.Length > int.MaxValue / 4)
                    return $"the list '{p.Name}' is too large";
            }
            else if (p.Type.Scalar == KScalar.Int && frame.Ints[p.Index] is < int.MinValue or > int.MaxValue)
                return $"the parameter '{p.Name}' exceeds 32 bits";
        }
        return null;
    }

    private void Check(int status, string what)
    {
        if (status == FgpuNative.Ok)
            return;
        string message = $"{what}: {FgpuNative.LastError()}";
        if (status == FgpuNative.EDeviceLost)
        {
            // The device is lost: release the context, and what follows moves to the CPU.
            _ = FgpuNative.fgpu_context_destroy(_context); // the device is gone: its status adds nothing
            _context = 0;
            _noGpuReason = "device lost";
            foreach (CompiledKernel k in _kernels.Values)
                k.Pipeline = 0;
        }
        throw new GpuUnavailableException(message);
    }

    internal ulong CreateBuffer(ulong bytes)
    {
        ulong buffer = 0;
        Check(FgpuNative.fgpu_buffer_create(_context, Math.Max(bytes, 4), &buffer), "buffer");
        return buffer;
    }

    internal void DestroyBuffer(ulong buffer)
    {
        if (buffer != 0 && _context != 0)
            _ = FgpuNative.fgpu_buffer_destroy(_context, buffer); // a release that fails has nothing left to undo
    }

    internal void Upload(ulong buffer, Array data)
    {
        GCHandle pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            ulong bytes = (ulong)Buffer.ByteLength(data);
            if (bytes > 0)
                Check(FgpuNative.fgpu_buffer_write(_context, buffer, 0, (void*)pin.AddrOfPinnedObject(), bytes), "upload");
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
                Check(FgpuNative.fgpu_buffer_read(_context, buffer, 0, (void*)pin.AddrOfPinnedObject(), bytes), "readback");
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
                throw new GpuUnavailableException("no GPU");
            if (kernel.PipelineFailed)
                throw new GpuUnavailableException("the kernel did not compile for the GPU");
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
                        throw new GpuUnavailableException("the kernel did not compile for the GPU: " + FgpuNative.LastError());
                    }
                    kernel.Pipeline = pipeline;
                }
            }

            // FgMeta: error, start, lengths, scalars.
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
                        (ulong)count), "dispatch");
                uint[] err = new uint[1];
                GCHandle pin = GCHandle.Alloc(err, GCHandleType.Pinned);
                try
                {
                    Check(FgpuNative.fgpu_buffer_read(_context, metaBuffer, 0, (void*)pin.AddrOfPinnedObject(), 4),
                        "readback");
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

                // Read back the written lists; a GpuArray stays on the GPU.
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
                _ = FgpuNative.fgpu_context_destroy(_context); // disposing: a failed release cannot be retried
            _context = 0;
            _contextTried = true;
            _noGpuReason = "runtime disposed";
        }
        if (_self.IsAllocated)
            _self.Free();
    }
}

/// <summary>The GPU refused or is missing: in auto mode, the computation moves to the CPU.</summary>
internal sealed class GpuUnavailableException(string message) : Exception(message);
