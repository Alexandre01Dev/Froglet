namespace Froglet.Gpu.Runtime;

/// <summary>
/// An array of Float32 that stays in GPU memory from one @gpu call to the next. Two copies, each marked up to date or
/// not: the GPU writes its own, the CPU its own, and the other is copied over only when needed (a call on the other
/// tier, `toList()`, `get`). Without a GPU, only the CPU copy exists.
///
/// In Froglet: `GpuArray(list)`, `a.length`, `a.get(i)`, `a.set(i, v)`, `a.toList()`, `a.release()`.
/// </summary>
/// <example>
/// Examples/Froglet/gpu/gpu_array.flet:
/// <code>
/// List&lt;Float32&gt; p0 = [0.0, 2.0];
/// var pos = GpuArray(p0);       // copied: p0 does not change
/// move(pos, 0.5);               // a @gpu function that adds 0.5: the array is uploaded once, written on the GPU
/// move(pos, 0.5);               // no copy in between
/// print(pos.get(1));            // 3, read back from the GPU now
/// pos.set(0, 9.5);              // written on the CPU side: uploaded before the next call
/// pos.release();                // GPU memory freed; pos.toList() is still [9.5, 3]
/// </code>
/// </example>
public sealed class GpuArray
{
    private readonly object _gate = new();
    private ulong _buffer;
    private GpuRuntime? _owner;

    internal GpuArray(float[] values) => Cpu = values;

    internal float[] Cpu { get; }

    public int Length => Cpu.Length;

    internal bool CpuValid { get; private set; } = true;

    internal bool GpuValid { get; private set; }

    internal void EnsureCpu(GpuRuntime runtime)
    {
        lock (_gate)
        {
            if (CpuValid)
                return;
            runtime.Download(_buffer, Cpu);
            CpuValid = true;
        }
    }

    internal ulong EnsureGpu(GpuRuntime runtime)
    {
        lock (_gate)
        {
            if (_buffer == 0)
            {
                _buffer = runtime.CreateBuffer((ulong)Cpu.Length * 4);
                _owner = runtime;
                GpuValid = false;
            }
            if (!GpuValid)
            {
                runtime.Upload(_buffer, Cpu);
                GpuValid = true;
            }
            return _buffer;
        }
    }

    internal void MarkGpuWritten()
    {
        lock (_gate)
        {
            CpuValid = false;
            GpuValid = true;
        }
    }

    internal void MarkCpuWritten()
    {
        lock (_gate)
        {
            CpuValid = true;
            GpuValid = false;
        }
    }

    /// <summary>Releases the GPU memory; the CPU copy is brought up to date first.</summary>
    internal void Release()
    {
        lock (_gate)
        {
            if (_buffer == 0)
                return;
            if (!CpuValid && _owner is not null)
            {
                _owner.Download(_buffer, Cpu);
                CpuValid = true;
            }
            _owner?.DestroyBuffer(_buffer);
            _buffer = 0;
            _owner = null;
            GpuValid = false;
        }
    }
}
