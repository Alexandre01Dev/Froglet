namespace Froglet.Gpu.Runtime;

/// <summary>
/// Un tableau de Float32 qui reste en mémoire du GPU d'un appel @gpu à l'autre. Deux copies, chacune marquée à jour ou
/// non : le GPU écrit la sienne, le CPU la sienne, et l'autre n'est recopiée qu'au besoin (un appel sur l'autre palier,
/// `toList()`, `get`). Sans GPU, seule la copie du CPU existe.
///
/// En Froglet : `GpuArray(liste)`, `a.length`, `a.get(i)`, `a.set(i, v)`, `a.toList()`, `a.release()`.
/// </summary>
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

    /// <summary>Rend la mémoire du GPU ; la copie du CPU est d'abord mise à jour.</summary>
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
