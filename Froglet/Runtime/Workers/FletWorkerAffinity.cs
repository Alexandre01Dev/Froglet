using System.Runtime.InteropServices;

namespace Froglet.Runtime.Workers;

/// <summary>Which kind of placement a worker asks for (std.workers' <c>Affinity</c> enum).</summary>
internal enum FletWorkerAffinityKind
{
    /// <summary>Wherever the operating system puts it.</summary>
    Any,

    /// <summary>The fastest cores: a tier, never a promise of one core.</summary>
    Performance,

    /// <summary>The cores that save energy, for background work.</summary>
    Efficiency,

    /// <summary>One core by index, on the systems that let a thread be pinned (Linux, Windows; not macOS).</summary>
    Core
}

/// <summary>
/// A worker's placement, and how each platform honours it (FROGLET_SPEC.md §10.6). The names are honest: a tier is
/// a tier, and pinning to one core exists only where the kernel offers it.
/// </summary>
/// <remarks>
/// <list type="table">
/// <listheader><term>Request</term><description>macOS / Linux / Windows</description></listheader>
/// <item><term><c>Performance</c></term><description>a thread created with QoS user-interactive, which Apple silicon
/// schedules on its performance cores first / the performance cores a hybrid CPU lists in sysfs (<c>cpu_core</c>, or the cores of
/// highest <c>cpu_capacity</c>), else nothing changes / power throttling switched off (no EcoQoS).</description></item>
/// <item><term><c>Efficiency</c></term><description>a thread created with QoS background, which runs on the
/// efficiency cores only / the
/// efficiency cores sysfs lists (<c>cpu_atom</c>, or the cores of lowest capacity), else a nice of 10 / EcoQoS
/// (power throttling on).</description></item>
/// <item><term><c>Core(n)</c></term><description>refused, with an error that names the tiers: macOS has no API to pin
/// a thread / <c>sched_setaffinity</c> / <c>SetThreadAffinityMask</c>.</description></item>
/// </list>
/// Linux and Windows are written to their documented APIs and have not been run yet; macOS is verified.
/// </remarks>
internal readonly partial record struct FletWorkerAffinity(FletWorkerAffinityKind Kind, int CoreIndex = -1)
{
    public static FletWorkerAffinity Any => new(FletWorkerAffinityKind.Any);

    /// <summary>
    /// Refuses, before a thread starts, what this platform cannot do: a core on macOS, a core index that does not
    /// exist. Null when the request can be honoured, as a tier always can (as a hint).
    /// </summary>
    public string? Validate()
    {
        if (Kind != FletWorkerAffinityKind.Core)
            return null;
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
        {
            return "macOS cannot pin a thread to a core: the kernel offers no API for it. Ask for a tier instead, " +
                "Affinity.Performance or Affinity.Efficiency, which it does honour.";
        }
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())
            return "This platform offers no way to pin a thread to a core; ask for Affinity.Performance or Efficiency.";
        if (CoreIndex < 0 || CoreIndex >= Environment.ProcessorCount)
        {
            return $"Affinity.Core({CoreIndex}) names no core: this machine has cores 0 to " +
                $"{Environment.ProcessorCount - 1}.";
        }
        if (OperatingSystem.IsWindows() && CoreIndex >= 64)
            return "Windows pins a thread to one of the first 64 cores of its processor group only.";
        return null;
    }

    /// <summary>
    /// Starts the worker's thread with this placement, running <paramref name="body"/> on it with what the placement
    /// became on this platform, for <c>worker.placement()</c>.
    /// </summary>
    /// <remarks>
    /// On macOS a tier is a QoS class, which a thread can only be given when it is created: a .NET thread is created
    /// outside the QoS system, and <c>pthread_set_qos_class_self_np</c> then fails with EPERM. So a worker that asks for
    /// a tier there gets a thread created by <c>pthread_create</c> with the class in its attributes, which runs the
    /// managed body once the runtime attaches it. Elsewhere, a .NET thread applies its placement when it starts.
    /// </remarks>
    public void StartThread(string name, int stackBytes, Action<string> body)
    {
        if (OperatingSystem.IsMacOS() && Kind is FletWorkerAffinityKind.Performance or FletWorkerAffinityKind.Efficiency)
        {
            // <pthread/qos.h>: QOS_CLASS_USER_INTERACTIVE 0x21, QOS_CLASS_BACKGROUND 0x09.
            (int qos, string placement) = Kind == FletWorkerAffinityKind.Performance
                ? (0x21, "performance cores first (QoS user-interactive)")
                : (0x09, "efficiency cores (QoS background)");
            MacOS.StartThread(qos, stackBytes, () => body(placement));
            return;
        }

        FletWorkerAffinity request = this;
        Thread thread = new(() =>
        {
            string placement;
            try
            {
                placement = request.ApplyToCurrentThread();
            }
            catch (Exception exception) when (exception is InvalidOperationException or DllNotFoundException or
                                              EntryPointNotFoundException)
            {
                placement = $"any core (the system refused the placement: {exception.Message})";
            }
            body(placement);
        }, stackBytes) { IsBackground = true, Name = name };
        thread.Start();
    }

    // Applies the placement to the calling thread, on the platforms where a running thread can still change its own.
    // Throws when the kernel refuses a request Validate let through.
    private string ApplyToCurrentThread()
    {
        if (Kind == FletWorkerAffinityKind.Any)
            return "any core";
        if (OperatingSystem.IsLinux())
            return ApplyOnLinux();
        if (OperatingSystem.IsWindows())
            return ApplyOnWindows();
        return "any core (this platform offers no placement)";
    }

    private string ApplyOnLinux()
    {
        if (Kind == FletWorkerAffinityKind.Core)
        {
            PinLinux([CoreIndex]);
            return $"core {CoreIndex}";
        }

        int[]? cores = LinuxTierCores(Kind == FletWorkerAffinityKind.Performance);
        if (cores is { Length: > 0 })
        {
            PinLinux(cores);
            return $"{(Kind == FletWorkerAffinityKind.Performance ? "performance" : "efficiency")} cores " +
                string.Join(",", cores);
        }
        if (Kind == FletWorkerAffinityKind.Efficiency)
        {
            // No tier to pin to: lower the thread's priority instead (Linux keeps a nice value per thread).
            if (Linux.setpriority(0, Linux.gettid(), 10) != 0)
                throw new InvalidOperationException($"setpriority failed with errno {Marshal.GetLastPInvokeError()}.");
            return "any core, nice 10 (this CPU has one kind of core)";
        }
        return "any core (this CPU has one kind of core)";
    }

    private static void PinLinux(int[] cores)
    {
        ulong[] mask = new ulong[Math.Max(1, (Environment.ProcessorCount + 63) / 64)];
        foreach (int core in cores)
            mask[core / 64] |= 1UL << (core % 64);
        if (Linux.sched_setaffinity(0, (nint)(mask.Length * sizeof(ulong)), mask) != 0)
            throw new InvalidOperationException($"sched_setaffinity failed with errno {Marshal.GetLastPInvokeError()}.");
    }

    // A hybrid Intel CPU lists its kinds of core in sysfs; an ARM big.LITTLE one gives each core a capacity.
    private static int[]? LinuxTierCores(bool performance)
    {
        string kind = performance ? "/sys/devices/cpu_core/cpus" : "/sys/devices/cpu_atom/cpus";
        if (File.Exists(kind))
            return ParseCpuList(File.ReadAllText(kind));

        List<(int Core, int Capacity)> capacities = [];
        for (int core = 0; core < Environment.ProcessorCount; core++)
        {
            string path = $"/sys/devices/system/cpu/cpu{core}/cpu_capacity";
            if (!File.Exists(path) || !int.TryParse(File.ReadAllText(path).Trim(), out int capacity))
                return null;
            capacities.Add((core, capacity));
        }
        if (capacities.Count == 0 || capacities.Select(entry => entry.Capacity).Distinct().Count() < 2)
            return null;
        int wanted = performance ? capacities.Max(entry => entry.Capacity) : capacities.Min(entry => entry.Capacity);
        return capacities.Where(entry => entry.Capacity == wanted).Select(entry => entry.Core).ToArray();
    }

    private static int[] ParseCpuList(string text)
    {
        List<int> cores = [];
        foreach (string part in text.Trim().Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] bounds = part.Split('-');
            int first = int.Parse(bounds[0]);
            int last = bounds.Length > 1 ? int.Parse(bounds[1]) : first;
            for (int core = first; core <= last; core++)
                cores.Add(core);
        }
        return [.. cores];
    }

    private string ApplyOnWindows()
    {
        nint thread = Windows.GetCurrentThread();
        if (Kind == FletWorkerAffinityKind.Core)
        {
            if (Windows.SetThreadAffinityMask(thread, (nuint)(1UL << CoreIndex)) == 0)
                throw new InvalidOperationException($"SetThreadAffinityMask failed with {Marshal.GetLastPInvokeError()}.");
            return $"core {CoreIndex}";
        }

        // THREAD_POWER_THROTTLING_STATE { Version 1, ControlMask EXECUTION_SPEED, StateMask on or off }.
        bool efficient = Kind == FletWorkerAffinityKind.Efficiency;
        Windows.PowerThrottlingState state = new() { Version = 1, ControlMask = 1, StateMask = efficient ? 1u : 0u };
        // ThreadPowerThrottling is THREAD_INFORMATION_CLASS 3.
        if (!Windows.SetThreadInformation(thread, 3, ref state, (uint)Marshal.SizeOf<Windows.PowerThrottlingState>()))
            throw new InvalidOperationException($"SetThreadInformation failed with {Marshal.GetLastPInvokeError()}.");
        return efficient ? "efficiency (EcoQoS)" : "performance (power throttling off)";
    }

    private static unsafe partial class MacOS
    {
        // pthread_attr_t is 64 bytes on Darwin (a long and 56 opaque bytes); twice that is room to spare.
        private const int AttributeBytes = 128;
        private const int Detached = 2;

        public static void StartThread(int qosClass, int stackBytes, Action body)
        {
            byte* attributes = stackalloc byte[AttributeBytes];
            Check(pthread_attr_init(attributes), "pthread_attr_init");
            try
            {
                Check(pthread_attr_set_qos_class_np(attributes, qosClass, 0), "pthread_attr_set_qos_class_np");
                Check(pthread_attr_setstacksize(attributes, (nuint)stackBytes), "pthread_attr_setstacksize");
                Check(pthread_attr_setdetachstate(attributes, Detached), "pthread_attr_setdetachstate");
                GCHandle handle = GCHandle.Alloc(body);
                int status = pthread_create(out _, attributes, &Run, GCHandle.ToIntPtr(handle));
                if (status != 0)
                {
                    handle.Free();
                    Check(status, "pthread_create");
                }
            }
            finally
            {
                // Destroying an initialised attribute object cannot fail on Darwin; there is nothing to do if it did.
                _ = pthread_attr_destroy(attributes);
            }
        }

        [UnmanagedCallersOnly]
        private static nint Run(nint argument)
        {
            GCHandle handle = GCHandle.FromIntPtr(argument);
            Action body = (Action)handle.Target!;
            handle.Free();
            // Nothing may escape into native code: the body reports its own failures to the worker's handle.
            try
            {
                body();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Environment.FailFast("A Froglet worker thread let an exception escape.", exception);
            }
            return 0;
        }

        private static void Check(int status, string call)
        {
            if (status != 0)
                throw new InvalidOperationException($"{call} failed with {status}.");
        }

        [LibraryImport("libSystem.dylib")]
        private static partial int pthread_attr_init(byte* attributes);

        [LibraryImport("libSystem.dylib")]
        private static partial int pthread_attr_destroy(byte* attributes);

        [LibraryImport("libSystem.dylib")]
        private static partial int pthread_attr_set_qos_class_np(byte* attributes, int qosClass, int relativePriority);

        [LibraryImport("libSystem.dylib")]
        private static partial int pthread_attr_setstacksize(byte* attributes, nuint stackSize);

        [LibraryImport("libSystem.dylib")]
        private static partial int pthread_attr_setdetachstate(byte* attributes, int state);

        [LibraryImport("libSystem.dylib")]
        private static partial int pthread_create(
            out nint thread, byte* attributes, delegate* unmanaged<nint, nint> start, nint argument);
    }

    private static partial class Linux
    {
        [LibraryImport("libc", SetLastError = true)]
        public static partial int sched_setaffinity(int pid, nint size, [In] ulong[] mask);

        [LibraryImport("libc", SetLastError = true)]
        public static partial int setpriority(int which, int who, int priority);

        [LibraryImport("libc")]
        public static partial int gettid();
    }

    private static partial class Windows
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct PowerThrottlingState
        {
            public uint Version;
            public uint ControlMask;
            public uint StateMask;
        }

        [LibraryImport("kernel32.dll")]
        public static partial nint GetCurrentThread();

        [LibraryImport("kernel32.dll", SetLastError = true)]
        public static partial nuint SetThreadAffinityMask(nint thread, nuint mask);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool SetThreadInformation(
            nint thread, int informationClass, ref PowerThrottlingState information, uint size);
    }
}
