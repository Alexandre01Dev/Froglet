using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Diagnostics;
using Froglet.Fory;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Http;

const int compilationErrorExitCode = 1;
const int runtimeErrorExitCode = 2;
const int usageErrorExitCode = 64;
const int inputErrorExitCode = 66;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

// `froglet debug` speaks the Debug Adapter Protocol on stdin/stdout: an editor starts it and drives a program on
// the VM through it (breakpoints, stepping, variables). See the "Debugging" page of Docs/guide.
if (args.Length > 0 && args[0] == "debug")
{
    if (args.Length > 1)
    {
        Console.Error.WriteLine("froglet debug takes no argument: the editor sends the program in its launch request.");
        return usageErrorExitCode;
    }
    return Froglet.DebugAdapter.FrogletDebugSession.RunOnStandardStreams();
}

if (args.Length == 1 && args[0] is "--help" or "-h")
{
    PrintUsage();
    return 0;
}

long instructionBudget = FletExecutionOptions.DefaultInstructionBudget;
bool instructionBudgetGiven = false;
bool useIl = false;
int? httpPort = null;
string? sourcePath = null;
List<EventInvocation> eventInvocations = [];
EventInvocation? currentInvocation = null;
for (int index = 0; index < args.Length; index++)
{
    string argument = args[index];
    if (argument == "--max-instructions")
    {
        if (index + 1 >= args.Length ||
            !long.TryParse(args[++index], out instructionBudget) ||
            instructionBudget <= 0)
        {
            Console.Error.WriteLine("--max-instructions requires a positive integer.");
            return usageErrorExitCode;
        }
        instructionBudgetGiven = true;
        continue;
    }

    if (argument == "--il")
    {
        useIl = true;
        continue;
    }

    if (argument == "--port")
    {
        if (index + 1 >= args.Length ||
            !int.TryParse(args[++index], NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
            port > 65535)
        {
            Console.Error.WriteLine("--port requires a TCP port between 0 and 65535.");
            return usageErrorExitCode;
        }
        httpPort = port;
        continue;
    }

    if (argument == "--invoke")
    {
        if (index + 1 >= args.Length)
        {
            Console.Error.WriteLine("--invoke requires an event name.");
            return usageErrorExitCode;
        }

        currentInvocation = new EventInvocation(args[++index]);
        eventInvocations.Add(currentInvocation);
        continue;
    }

    if (argument == "--arg")
    {
        if (currentInvocation is null || index + 1 >= args.Length)
        {
            Console.Error.WriteLine("--arg requires a preceding --invoke and an argument value.");
            return usageErrorExitCode;
        }

        currentInvocation.Arguments.Add(ParseValue(args[++index]));
        continue;
    }

    if (argument.StartsWith("-", StringComparison.Ordinal))
    {
        Console.Error.WriteLine($"Unknown option '{argument}'.");
        return usageErrorExitCode;
    }

    if (sourcePath is not null)
    {
        Console.Error.WriteLine("Only one Froglet source file can be executed at a time.");
        return usageErrorExitCode;
    }

    sourcePath = argument;
}

if (sourcePath is null)
{
    PrintUsage();
    return usageErrorExitCode;
}

string filePath = Path.GetFullPath(sourcePath);
if (!string.Equals(Path.GetExtension(filePath), ".flet", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Froglet source files must use the .flet extension.");
    return usageErrorExitCode;
}

string source;
try
{
    source = File.ReadAllText(filePath, Encoding.UTF8);
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"Unable to read '{filePath}': {exception.Message}");
    return inputErrorExitCode;
}

if (useIl && instructionBudgetGiven)
{
    Console.Error.WriteLine("--max-instructions applies to the VM only; the IL tier compiles its budget in.");
    return usageErrorExitCode;
}

// Froglet runs on this thread only. The http module serves sockets on the thread pool and posts each request
// here; the loop below drains those posts for as long as a server listens.
FletEventLoop eventLoop = new();
using HttpFletModule http = new(eventLoop, Console.Out) { PortOverride = httpPort, LogRequests = true };
FletHost host = new FletHostBuilder()
    .AddStandardLoweringHandlers()
    .AddModule(new StandardFletModule(Console.Out), exposeGlobally: true)
    .AddModule(http)
    .AddForyModules()
    .Build();
FletCompilationResult compilation = FletCompilation.Create(source, filePath).Compile(host);
if (!compilation.IsSuccess)
{
    foreach (Diagnostic diagnostic in compilation.Diagnostics)
        Console.Error.WriteLine(diagnostic);
    return compilationErrorExitCode;
}

int exitCode = useIl
    ? RunOnIl(compilation, host, http, eventInvocations)
    : RunOnVm(compilation, host, http, eventInvocations, instructionBudget);
if (exitCode != 0)
    return exitCode;

if (http.IsServing)
{
    // Ctrl+C and SIGTERM (what a container or a service manager sends) both stop the servers, which wakes the
    // loop; the process then exits normally instead of being torn down mid-response.
    void StopServing(PosixSignalContext signal)
    {
        signal.Cancel = true;
        Console.WriteLine("Stopping the server…");
        http.StopAll();
    }

    using PosixSignalRegistration onInterrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, StopServing);
    using PosixSignalRegistration onTerminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, StopServing);
    eventLoop.RunUntil(() => !http.IsServing, Timeout.InfiniteTimeSpan);
    Console.WriteLine("Server stopped.");
}

return 0;

static int RunOnVm(
    FletCompilationResult compilation,
    FletHost host,
    HttpFletModule http,
    List<EventInvocation> eventInvocations,
    long instructionBudget)
{
    FletExecutionOptions options = new() { InstructionBudget = instructionBudget };
    FletVirtualMachine virtualMachine = new(compilation.Module!, host);
    http.AttachRuntime(virtualMachine);
    http.HandlerExecutionOptions = options;
    FletExecutionResult execution = virtualMachine.Execute(options);
    if (!execution.IsSuccess)
    {
        Console.Error.WriteLine(execution.Error);
        return runtimeErrorExitCode;
    }

    foreach (EventInvocation invocation in eventInvocations)
    {
        execution = virtualMachine.InvokeEvent(invocation.EventName, invocation.Arguments.ToArray(), options);
        if (!execution.IsSuccess)
        {
            Console.Error.WriteLine(execution.Error);
            return runtimeErrorExitCode;
        }
    }

    return 0;
}

static int RunOnIl(
    FletCompilationResult compilation,
    FletHost host,
    HttpFletModule http,
    List<EventInvocation> eventInvocations)
{
    FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
    if (!il.IsSuccess)
    {
        Console.Error.WriteLine($"The IL tier cannot run this file: {il.FailureReason}");
        return compilationErrorExitCode;
    }

    FletIlCompiledModule module = il.Module!;
    http.AttachRuntime(module);
    try
    {
        module.Initialize();
        foreach (EventInvocation invocation in eventInvocations)
            module.InvokeEventValues(invocation.EventName, invocation.Arguments.ToArray());
    }
    catch (Exception exception)
    {
        while (exception is TargetInvocationException { InnerException: { } inner })
            exception = inner;
        Console.Error.WriteLine(IlDynamicOperations.GetExceptionValue(exception).AsError());
        return runtimeErrorExitCode;
    }

    return 0;
}

static FletValue ParseValue(string text)
{
    if (string.Equals(text, "null", StringComparison.Ordinal))
        return FletValue.Null;
    if (bool.TryParse(text, out bool boolValue))
        return FletValue.FromBoolean(boolValue);
    if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long integerValue))
        return FletValue.FromInteger(integerValue);
    if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double floatValue))
        return FletValue.FromFloat(floatValue);
    return FletValue.FromString(text);
}

static void PrintUsage()
{
    Console.WriteLine("Froglet CLI");
    Console.WriteLine(
        "Usage: dotnet run --project Tools/FrogletCli/FrogletCli.csproj -- " +
        "[--il] [--port <port>] [--max-instructions <count>] [--invoke <event> [--arg <value>]...] <file.flet>");
    Console.WriteLine("  --il       run on the typed IL tier instead of the bytecode VM");
    Console.WriteLine("  debug      start the debug adapter (Debug Adapter Protocol on stdin/stdout) for an editor");
    Console.WriteLine("  --port     impose the port every http server listens on (0 picks a free one)");
}

internal sealed class EventInvocation(string eventName)
{
    public string EventName { get; } = eventName;

    public List<FletValue> Arguments { get; } = [];
}
