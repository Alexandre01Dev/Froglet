using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Froglet.Packages.Native.Mods;

/// <summary>
/// A native mod's process on Windows, started confined by the runner, since a Windows process cannot take its own
/// rights away as a Linux one does:
/// <list type="bullet">
/// <item>an AppContainer (<see cref="ContainerName"/>) with no capability: no network (loopback included), no file
/// but what every container may read (the system's own DLLs) and the mod's binary, granted to the container alone; no
/// registry key of the user, no named object of the session;</item>
/// <item>a job object: one process (no child, CreateProcess fails), the policy's memory limit for the process,
/// ended with the job (the runner's handle) and on an unhandled exception instead of a dialog, no clipboard, no
/// desktop switch, no global atom, no handle of another process's window, no change to system settings;</item>
/// <item>child processes refused by the process creation policy too, a second fence besides the job;</item>
/// <item>standard input, output and error to the runner's pipes, the only handles inherited;
/// no console (a container cannot attach to one: Windows ends it with STATUS_DLL_INIT_FAILED); an environment
/// holding only <c>SystemRoot</c> and the container's own <c>LOCALAPPDATA</c>, <c>TEMP</c> and <c>TMP</c>; an
/// empty working folder, which the container may list but not write to.</item>
/// </list>
/// The process is created suspended and put in the job before its first instruction.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class FrogModWindowsSandbox : IDisposable
{
    /// <summary>
    /// The AppContainer every native mod runs in. Windows starts a process in a container only once the container's
    /// profile exists: the first start creates it for the user (a mapping under HKCU and an empty
    /// %LOCALAPPDATA%\Packages\froglet.mods folder, which a mod could write to but no other program reads; a mod's
    /// binary has no file API for it anyway).
    /// </summary>
    public const string ContainerName = "Froglet.Mods";

    private readonly SafeProcessHandle _process;
    private readonly SafeWaitHandle _job;

    private FrogModWindowsSandbox(SafeProcessHandle process, SafeWaitHandle job, Stream input, StreamReader output,
        StreamReader error)
    {
        _process = process;
        _job = job;
        StandardOutput = output;
        StandardError = error;
        StandardInput = input;
    }

    public StreamReader StandardOutput { get; }

    public StreamReader StandardError { get; }

    /// <summary>What the process reads: the game's replies to its calls. Closing it is its end of input.</summary>
    public Stream StandardInput { get; }

    /// <summary>The container's SID as a string (S-1-15-2-…).</summary>
    public static string ContainerSid()
    {
        IntPtr sid = DeriveSid();
        try
        {
            return new SecurityIdentifier(sid).Value;
        }
        finally
        {
            FreeSid(sid);
        }
    }

    /// <summary>
    /// Starts <paramref name="binary"/> confined, in <paramref name="folder"/>, with at most
    /// <paramref name="memoryLimit"/> bytes committed. <paramref name="arguments"/> is the rest of the command line,
    /// already quoted (tests only: a mod takes none). Throws <see cref="Win32Exception"/> when Windows refuses any
    /// step; nothing has run then.
    /// </summary>
    public static FrogModWindowsSandbox Start(string binary, string folder, long memoryLimit, string? arguments = null)
    {
        IntPtr sid = DeriveSid();
        SafeWaitHandle? job = null;
        IntPtr attributes = IntPtr.Zero, capabilities = IntPtr.Zero, handleList = IntPtr.Zero, childPolicy = IntPtr.Zero;
        IntPtr environment = IntPtr.Zero;
        SafeFileHandle? inputRead = null, inputWrite = null, outputRead = null, outputWrite = null;
        SafeFileHandle? errorRead = null, errorWrite = null;
        try
        {
            SecurityIdentifier container = new(sid);
            Grant(new FileInfo(binary), container, FileSystemRights.ReadAndExecute);
            Grant(new DirectoryInfo(folder), container, FileSystemRights.ReadAndExecute);

            job = CreateJob(memoryLimit);

            (inputRead, inputWrite) = Pipe(childReads: true);
            (outputRead, outputWrite) = Pipe(childReads: false);
            (errorRead, errorWrite) = Pipe(childReads: false);

            nuint size = 0;
            InitializeProcThreadAttributeList(IntPtr.Zero, 3, 0, ref size);
            attributes = Marshal.AllocHGlobal((nint)size);
            if (!InitializeProcThreadAttributeList(attributes, 3, 0, ref size))
                throw new Win32Exception();

            SECURITY_CAPABILITIES securityCapabilities = new() { AppContainerSid = sid };
            capabilities = Marshal.AllocHGlobal(Marshal.SizeOf<SECURITY_CAPABILITIES>());
            Marshal.StructureToPtr(securityCapabilities, capabilities, false);
            Update(attributes, ProcThreadAttributeSecurityCapabilities, capabilities, Marshal.SizeOf<SECURITY_CAPABILITIES>());

            handleList = Marshal.AllocHGlobal(IntPtr.Size * 3);
            Marshal.WriteIntPtr(handleList, 0, inputRead.DangerousGetHandle());
            Marshal.WriteIntPtr(handleList, IntPtr.Size, outputWrite.DangerousGetHandle());
            Marshal.WriteIntPtr(handleList, IntPtr.Size * 2, errorWrite.DangerousGetHandle());
            Update(attributes, ProcThreadAttributeHandleList, handleList, IntPtr.Size * 3);

            childPolicy = Marshal.AllocHGlobal(sizeof(uint));
            Marshal.WriteInt32(childPolicy, ProcessCreationChildProcessRestricted);
            Update(attributes, ProcThreadAttributeChildProcessPolicy, childPolicy, sizeof(uint));

            // Windows rewrites LOCALAPPDATA (and TEMP, TMP) to the container's own folder, and refuses to start a
            // container whose block lacks it (ERROR_ENVVAR_NOT_FOUND). The mod sees ...\Packages\froglet.mods\AC.
            string systemRoot = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            environment = Marshal.StringToHGlobalUni("LOCALAPPDATA=" + localAppData + "\0SystemRoot=" + systemRoot + "\0");

            STARTUPINFOEX startup = new();
            startup.StartupInfo.cb = Marshal.SizeOf<STARTUPINFOEX>();
            startup.StartupInfo.dwFlags = StartfUseStdHandles;
            startup.StartupInfo.hStdInput = inputRead.DangerousGetHandle();
            startup.StartupInfo.hStdOutput = outputWrite.DangerousGetHandle();
            startup.StartupInfo.hStdError = errorWrite.DangerousGetHandle();
            startup.lpAttributeList = attributes;

            StringBuilder commandLine = new("\"" + binary + "\"" + (arguments is null ? "" : " " + arguments));
            if (!CreateProcessW(binary, commandLine, IntPtr.Zero, IntPtr.Zero, true,
                    ExtendedStartupInfoPresent | CreateSuspended | CreateUnicodeEnvironment | DetachedProcess,
                    environment, folder, ref startup, out PROCESS_INFORMATION started))
                throw new Win32Exception();

            SafeProcessHandle process = new(started.hProcess, ownsHandle: true);
            using SafeWaitHandle thread = new(started.hThread, ownsHandle: true);
            if (!AssignProcessToJobObject(job, process))
            {
                int failure = Marshal.GetLastWin32Error();
                TerminateProcess(process, 1);
                process.Dispose();
                throw new Win32Exception(failure);
            }
            if (ResumeThread(thread) == uint.MaxValue)
            {
                int failure = Marshal.GetLastWin32Error();
                TerminateJobObject(job, 1);
                process.Dispose();
                throw new Win32Exception(failure);
            }

            UTF8Encoding utf8 = new(false);
            FrogModWindowsSandbox sandbox = new(process, job, new FileStream(inputWrite, FileAccess.Write, 1),
                new StreamReader(new FileStream(outputRead, FileAccess.Read, 1), utf8),
                new StreamReader(new FileStream(errorRead, FileAccess.Read, 1), utf8));
            job = null;
            outputRead = null;
            errorRead = null;
            inputWrite = null;
            return sandbox;
        }
        finally
        {
            inputRead?.Dispose();
            inputWrite?.Dispose();
            outputWrite?.Dispose();
            errorWrite?.Dispose();
            outputRead?.Dispose();
            errorRead?.Dispose();
            job?.Dispose();
            if (attributes != IntPtr.Zero)
            {
                DeleteProcThreadAttributeList(attributes);
                Marshal.FreeHGlobal(attributes);
            }
            Marshal.FreeHGlobal(capabilities);
            Marshal.FreeHGlobal(handleList);
            Marshal.FreeHGlobal(childPolicy);
            Marshal.FreeHGlobal(environment);
            FreeSid(sid);
        }
    }

    /// <summary>Waits for the process to end; cancelling leaves it running (end it with <see cref="Kill"/>).</summary>
    public Task WaitForExitAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ManualResetEvent waitable = new(false) { SafeWaitHandle = new SafeWaitHandle(_process.DangerousGetHandle(), false) };
        RegisteredWaitHandle registration = ThreadPool.RegisterWaitForSingleObject(waitable,
            (_, _) => ended.TrySetResult(), null, Timeout.Infinite, executeOnlyOnce: true);
        CancellationTokenRegistration cancellation = cancellationToken.Register(() => ended.TrySetCanceled(cancellationToken));
        return ended.Task.ContinueWith(task =>
        {
            registration.Unregister(null);
            cancellation.Dispose();
            waitable.Dispose();
            return task;
        }, TaskScheduler.Default).Unwrap();
    }

    /// <summary>Ends every process of the job (there is only the one).</summary>
    public void Kill() => TerminateJobObject(_job, 1);

    public int ExitCode => GetExitCodeProcess(_process, out uint code) ? unchecked((int)code) : throw new Win32Exception();

    public void Dispose()
    {
        StandardInput.Dispose();
        StandardOutput.Dispose();
        StandardError.Dispose();
        _process.Dispose();
        _job.Dispose(); // KILL_ON_JOB_CLOSE: whatever was left of the process ends here.
    }

    private static IntPtr DeriveSid()
    {
        int created = CreateAppContainerProfile(ContainerName, "Froglet mods", "Native code of the games' mods",
            IntPtr.Zero, 0, out IntPtr profileSid);
        if (created == 0)
            return profileSid;
        if (created != AlreadyExists)
            throw new Win32Exception(created, $"Windows refused the AppContainer {ContainerName} (0x{created:X8}).");
        int result = DeriveAppContainerSidFromAppContainerName(ContainerName, out IntPtr sid);
        if (result != 0)
            throw new Win32Exception(result, $"Windows refused the AppContainer {ContainerName} (0x{result:X8}).");
        return sid;
    }

    /// <summary>
    /// Allows the container <paramref name="rights"/> on one file or folder, on top of its current rules. A file the
    /// user may not change (a system program, which every container may already read) is left as it is: if the
    /// container cannot read it, Windows refuses the start.
    /// </summary>
    private static void Grant(FileSystemInfo item, SecurityIdentifier container, FileSystemRights rights)
    {
        try
        {
            GrantOrThrow(item, container, rights);
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void GrantOrThrow(FileSystemInfo item, SecurityIdentifier container, FileSystemRights rights)
    {
        if (item is FileInfo file)
        {
            FileSecurity security = file.GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(container, rights, AccessControlType.Allow));
            file.SetAccessControl(security);
        }
        else
        {
            DirectoryInfo directory = (DirectoryInfo)item;
            DirectorySecurity security = directory.GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(container, rights, AccessControlType.Allow));
            directory.SetAccessControl(security);
        }
    }

    private static SafeWaitHandle CreateJob(long memoryLimit)
    {
        SafeWaitHandle job = CreateJobObjectW(IntPtr.Zero, null);
        if (job.IsInvalid)
            throw new Win32Exception();
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits = new()
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                LimitFlags = JobObjectLimitActiveProcess | JobObjectLimitProcessMemory | JobObjectLimitJobMemory
                             | JobObjectLimitDieOnUnhandledException | JobObjectLimitKillOnJobClose,
                ActiveProcessLimit = 1
            },
            ProcessMemoryLimit = (nuint)memoryLimit,
            JobMemoryLimit = (nuint)memoryLimit
        };
        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref limits,
                (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
        {
            int failure = Marshal.GetLastWin32Error();
            job.Dispose();
            throw new Win32Exception(failure);
        }
        JOBOBJECT_BASIC_UI_RESTRICTIONS ui = new() { UIRestrictionsClass = JobObjectUiLimitAll };
        if (!SetInformationJobObject(job, JobObjectBasicUIRestrictions, ref ui, (uint)Marshal.SizeOf<JOBOBJECT_BASIC_UI_RESTRICTIONS>()))
        {
            int failure = Marshal.GetLastWin32Error();
            job.Dispose();
            throw new Win32Exception(failure);
        }
        return job;
    }

    /// <summary>A pipe whose child end is inheritable and whose own end is not.</summary>
    private static (SafeFileHandle Read, SafeFileHandle Write) Pipe(bool childReads)
    {
        SECURITY_ATTRIBUTES inheritable = new() { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), bInheritHandle = true };
        if (!CreatePipe(out SafeFileHandle read, out SafeFileHandle write, ref inheritable, 0))
            throw new Win32Exception();
        SafeFileHandle own = childReads ? write : read;
        if (!SetHandleInformation(own, HandleFlagInherit, 0))
        {
            int failure = Marshal.GetLastWin32Error();
            read.Dispose();
            write.Dispose();
            throw new Win32Exception(failure);
        }
        return (read, write);
    }

    private static void Update(IntPtr attributes, nint attribute, IntPtr value, int size)
    {
        if (!UpdateProcThreadAttribute(attributes, 0, attribute, value, (nuint)size, IntPtr.Zero, IntPtr.Zero))
            throw new Win32Exception();
    }

    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const uint CreateSuspended = 0x00000004;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint DetachedProcess = 0x00000008;
    private const int StartfUseStdHandles = 0x00000100;
    private const uint HandleFlagInherit = 0x00000001;
    private const nint ProcThreadAttributeHandleList = 0x00020002;
    private const nint ProcThreadAttributeSecurityCapabilities = 0x00020009;
    private const nint ProcThreadAttributeChildProcessPolicy = 0x0002000E;
    private const int ProcessCreationChildProcessRestricted = 0x01;
    private const int JobObjectBasicUIRestrictions = 4;
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitActiveProcess = 0x00000008;
    private const uint JobObjectLimitProcessMemory = 0x00000100;
    private const uint JobObjectLimitJobMemory = 0x00000200;
    private const uint JobObjectLimitDieOnUnhandledException = 0x00000400;
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;
    private const uint JobObjectUiLimitAll = 0x000000FF;

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_CAPABILITIES
    {
        public IntPtr AppContainerSid;
        public IntPtr Capabilities;
        public uint CapabilityCount;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)] public bool bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFO
    {
        public int cb;
        public IntPtr lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public IntPtr lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public uint dwProcessId, dwThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount,
            OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_UI_RESTRICTIONS
    {
        public uint UIRestrictionsClass;
    }

    /// <summary>HRESULT_FROM_WIN32(ERROR_ALREADY_EXISTS).</summary>
    private const int AlreadyExists = unchecked((int)0x800700B7);

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int CreateAppContainerProfile(string name, string displayName, string description,
        IntPtr capabilities, uint capabilityCount, out IntPtr sid);

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int DeriveAppContainerSidFromAppContainerName(string name, out IntPtr sid);

    [DllImport("advapi32.dll")]
    private static extern IntPtr FreeSid(IntPtr sid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeWaitHandle CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeWaitHandle job, int infoClass,
        ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeWaitHandle job, int infoClass,
        ref JOBOBJECT_BASIC_UI_RESTRICTIONS info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeWaitHandle job, SafeProcessHandle process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObject(SafeWaitHandle job, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(SafeWaitHandle thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write,
        ref SECURITY_ATTRIBUTES attributes, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref nuint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, nint attribute, IntPtr value,
        nuint size, IntPtr previousValue, IntPtr returnSize);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr list);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(string application, StringBuilder commandLine, IntPtr processAttributes,
        IntPtr threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint creationFlags,
        IntPtr environment, string currentDirectory, ref STARTUPINFOEX startupInfo, out PROCESS_INFORMATION information);
}
