using System.Diagnostics;
using System.Text;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Process;

/// <summary>The bounds of <see cref="StandardProcessModule"/>: how long a program may run and how much it may print.</summary>
public sealed class FletProcessOptions
{
    /// <summary>How long a program may run before it is stopped, with its children (30 seconds by default).</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How many bytes of standard output (and, apart, of standard error) a program may print (1 MiB by default).</summary>
    public int MaxOutputBytes { get; init; } = 1 << 20;

    /// <summary>The folder programs start in, or null for the host's current folder.</summary>
    public string? WorkingDirectory { get; init; }
}

/// <summary>
/// <c>std.process</c> (FROGLET_SPEC.md §15.4.8): starts a program of the system the application runs on —
/// <c>uname</c>, <c>cmd</c>, <c>sw_vers</c> — the native-command half of calling each OS natively (the other half is
/// <c>extern</c> with <c>@platform</c>). It stands for the <c>process</c> capability: an application requests it with a
/// <c>capability process</c> line (FLET4202 otherwise), and a package declares it in its <c>capabilities</c> line and
/// is granted it in <c>frog.lock</c> (FLET1736). It exists on Windows, macOS, Linux and Android; iOS and the web start
/// no other program.
/// </summary>
/// <remarks>
/// No shell is involved: the program is started directly and each argument reaches it as one argument, so text from
/// the program's data cannot become another command. A program runs at most <see cref="FletProcessOptions.Timeout"/>
/// and prints at most <see cref="FletProcessOptions.MaxOutputBytes"/>; past either it is stopped with its children and
/// the call fails with FLET3005. A host offers the module by registering it; <c>std</c> does not bring it.
/// </remarks>
/// <example>
/// <code>
/// include std.process as process;
///
/// var system = when platform {
///     windows => process.output("cmd", ["/c", "echo Windows"])
///     macos, linux => process.output("uname", ["-s"])
/// }
/// print(system.trim())    // "Linux" on Linux, "Darwin" on macOS, "Windows" on Windows
/// </code>
/// </example>
public sealed class StandardProcessModule(FletProcessOptions? options = null) : IFletModule
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.process";

    /// <summary>The failure code of a program that cannot start, runs too long, prints too much or fails.</summary>
    public const string FailureCode = "FLET3005";

    private readonly FletProcessOptions _options = options ?? new FletProcessOptions();

    /// <inheritdoc />
    public FletModuleInfo Info { get; } = new(
        Name,
        new Version(1, 0, 0),
        FletApiVersion.V1,
        Capability: "process",
        Platforms: "windows, macos, linux, android");

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        FletNativeParameterInfo program = new("program", FletTypeFacts.String, Description: "The program: a name the system finds on its PATH, or a path.");
        FletNativeParameterInfo arguments = new("arguments", "List<String>", IsOptional: true,
            Description: "Its arguments, each passed as one argument: no shell reads them.");
        module.NativeFunction("run", 1, 2, Run, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Runs a program of the system and waits for it; returns its exit code (0 when it succeeded).",
                FletTypeFacts.Int, [program, arguments]));
        module.NativeFunction("output", 1, 2, Output, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Runs a program of the system and returns what it printed; fails with FLET3005 when it exits with " +
                "another code than 0.",
                FletTypeFacts.String, [program, arguments]));
    }

    private FletCallResult Run(ref FletCallContext context, ReadOnlySpan<FletValue> values)
    {
        if (!TryStart(values, out ProcessOutcome outcome, out FletCallResult failure))
            return failure;
        return FletCallResult.Success(FletValue.FromInteger(outcome.ExitCode));
    }

    private FletCallResult Output(ref FletCallContext context, ReadOnlySpan<FletValue> values)
    {
        if (!TryStart(values, out ProcessOutcome outcome, out FletCallResult failure))
            return failure;
        if (outcome.ExitCode != 0)
        {
            string error = outcome.Error.Trim();
            return FletCallResult.Failure(FailureCode,
                $"'{outcome.Program}' exited with code {outcome.ExitCode}" + (error.Length == 0 ? "." : $": {Shorten(error)}"));
        }
        return FletCallResult.Success(FletValue.FromString(outcome.Output));
    }

    private sealed record ProcessOutcome(string Program, int ExitCode, string Output, string Error);

    private bool TryStart(ReadOnlySpan<FletValue> values, out ProcessOutcome outcome, out FletCallResult failure)
    {
        outcome = new ProcessOutcome(string.Empty, -1, string.Empty, string.Empty);
        failure = default;
        if (values[0].Kind != FletValueKind.String || values[0].AsString() is not { Length: > 0 } program ||
            program.Contains('\0'))
        {
            failure = FletCallResult.Failure("FLET3002", "A program is a non-empty String without NUL characters.");
            return false;
        }
        List<string> arguments = [];
        if (values.Length > 1 && values[1].Kind != FletValueKind.Null)
        {
            if (values[1].Kind != FletValueKind.List)
            {
                failure = FletCallResult.Failure("FLET3002", "The arguments of a program are a List<String>.");
                return false;
            }
            foreach (FletValue argument in values[1].AsList())
            {
                if (argument.Kind != FletValueKind.String || argument.AsString().Contains('\0'))
                {
                    failure = FletCallResult.Failure("FLET3002", "Each argument of a program is a String without NUL characters.");
                    return false;
                }
                arguments.Add(argument.AsString());
            }
        }

        ProcessStartInfo start = new(program)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        if (_options.WorkingDirectory is { } directory)
            start.WorkingDirectory = directory;
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);

        System.Diagnostics.Process process;
        try
        {
            process = System.Diagnostics.Process.Start(start) ??
                throw new InvalidOperationException("the system started nothing");
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException
                                              or PlatformNotSupportedException)
        {
            failure = FletCallResult.Failure(FailureCode, $"'{program}' cannot be started: {exception.Message}");
            return false;
        }

        using (process)
        {
            process.StandardInput.Close();
            BoundedReader output = new(process.StandardOutput, _options.MaxOutputBytes);
            BoundedReader error = new(process.StandardError, _options.MaxOutputBytes);
            bool exited = process.WaitForExit(_options.Timeout);
            if (exited)
                process.WaitForExit(); // the redirected streams reach their end
            bool tooLong = output.Exceeded || error.Exceeded;
            if (!exited || tooLong)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // It ended meanwhile.
                }
                failure = FletCallResult.Failure(FailureCode, !exited
                    ? $"'{program}' ran longer than {_options.Timeout.TotalSeconds:0.###} s and was stopped."
                    : $"'{program}' printed more than {_options.MaxOutputBytes} bytes and was stopped.");
                return false;
            }
            outcome = new ProcessOutcome(program, process.ExitCode, output.Text(), error.Text());
            return true;
        }
    }

    private static string Shorten(string text) => text.Length <= 400 ? text : text[..400] + "…";

    /// <summary>Reads a redirected stream on its own thread, keeping at most a bound of characters.</summary>
    private sealed class BoundedReader
    {
        private readonly StringBuilder _text = new();
        private readonly Task _reading;
        private readonly int _limit;
        private volatile bool _exceeded;

        public BoundedReader(StreamReader reader, int limit)
        {
            _limit = limit;
            _reading = Task.Run(async () =>
            {
                char[] buffer = new char[8192];
                int read;
                while ((read = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                {
                    lock (_text)
                    {
                        if (_text.Length + read > _limit)
                        {
                            _exceeded = true;
                            continue; // keep draining, so the program does not block on a full pipe
                        }
                        _text.Append(buffer, 0, read);
                    }
                }
            });
        }

        public bool Exceeded => _exceeded;

        public string Text()
        {
            _reading.Wait(TimeSpan.FromSeconds(5));
            lock (_text)
                return _text.ToString();
        }
    }
}
