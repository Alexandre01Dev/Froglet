using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Froglet.Gpu.Runtime;

/// <summary>
/// The C ABI of frog-gpu (`include/frog_gpu.h`, ABI 1). The library is looked up at run time: the
/// `FROG_GPU_LIBRARY` variable (a path), then the name `frog_gpu` through the ordinary .NET search. When it is absent,
/// there is simply no GPU: the CPU fallback is used.
/// </summary>
internal static unsafe partial class FgpuNative
{
    public const uint AbiVersion = 1;
    private const string Library = "frog_gpu";

    public const int Ok = 0, EInval = -1, EHandle = -2, ERange = -3, ENoDevice = -4, EUnsupported = -5, EShader = -6,
        ENoMem = -7, EFull = -8, EDeviceLost = -9, ETimeout = -10, EState = -11, EBackend = -12;

    public const uint CodeSpirv = 1, CodeGlsl = 2;
    public const uint FlagAllowSoftware = 0x1, FlagValidation = 0x2, FlagForceStaging = 0x4, FlagLowPower = 0x8;
    public const uint DeviceSoftware = 4;

    private static readonly Lazy<bool> Loaded = new(Load);

    private static bool Load()
    {
        NativeLibrary.SetDllImportResolver(typeof(FgpuNative).Assembly, (name, assembly, path) =>
        {
            if (name != Library)
                return IntPtr.Zero;
            string? explicitPath = Environment.GetEnvironmentVariable("FROG_GPU_LIBRARY");
            if (!string.IsNullOrEmpty(explicitPath) && NativeLibrary.TryLoad(explicitPath, out IntPtr handle))
                return handle;
            return NativeLibrary.TryLoad(name, assembly, path, out handle) ? handle : IntPtr.Zero;
        });
        try
        {
            return fgpu_abi_version() == AbiVersion;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>True if the library is loaded and speaks the right ABI.</summary>
    public static bool IsLoaded => Loaded.Value;

    public static string LastError()
    {
        byte* buffer = stackalloc byte[512];
        nuint length = fgpu_last_error(buffer, 512);
        int n = (int)Math.Min(length, 511u);
        return System.Text.Encoding.UTF8.GetString(buffer, n);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ContextDesc
    {
        public uint Size;
        public uint Backend;
        public uint Flags;
        public uint ChunkBudgetMs;
        public ulong MaxBufferBytes;
        public delegate* unmanaged[Cdecl]<void*, long, uint, void> OnMemory;
        public void* MemoryUser;
        public delegate* unmanaged[Cdecl]<void*, Timing*, void> OnTiming;
        public void* TimingUser;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Timing
    {
        public uint Size;
        public uint Dispatches;
        public byte* Label;
        public ulong Items;
        public ulong GpuNs;
        public ulong CpuNs;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ContextInfo
    {
        public uint Size;
        public uint Backend;
        public uint DeviceType;
        public uint VendorId;
        public fixed byte DeviceName[128];
        public fixed uint MaxWorkgroupSize[3];
        public uint MaxWorkgroupInvocations;
        public fixed uint MaxWorkgroupCount[3];
        public uint CodeKinds;
        public ulong MaxBufferBytes;
        public uint Timestamps;
        public uint UnifiedMemory;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PipelineDesc
    {
        public uint Size;
        public uint CodeKind;
        public void* Code;
        public nuint CodeSize;
        public byte* Entry;
        public uint BindingCount;
        public uint PushBytes;
        public fixed uint Workgroup[3];
        public byte* Label;
    }

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial uint fgpu_abi_version();

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint fgpu_last_error(byte* buf, nuint cap);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int fgpu_context_create(ContextDesc* desc, ulong* context);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int fgpu_context_destroy(ulong context);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int fgpu_context_info_get(ulong context, ContextInfo* info);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int fgpu_buffer_create(ulong context, ulong bytes, ulong* buffer);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int fgpu_buffer_destroy(ulong context, ulong buffer);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int fgpu_buffer_write(ulong context, ulong buffer, ulong offset, void* src, ulong bytes);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int fgpu_buffer_read(ulong context, ulong buffer, ulong offset, void* dst, ulong bytes);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int fgpu_pipeline_create(ulong context, PipelineDesc* desc, ulong* pipeline);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int fgpu_pipeline_destroy(ulong context, ulong pipeline);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int fgpu_run_1d(ulong context, ulong pipeline, ulong* bindings, uint bindingCount, void* push,
        uint pushBytes, ulong begin, ulong end);
}
