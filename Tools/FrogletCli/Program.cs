using System.Globalization;
using System.Text;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;

const int compilationErrorExitCode = 1;
const int runtimeErrorExitCode = 2;
const int usageErrorExitCode = 64;
const int inputErrorExitCode = 66;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

if (args.Length == 1 && args[0] is "--help" or "-h")
{
    PrintUsage();
    return 0;
}

long instructionBudget = FletExecutionOptions.DefaultInstructionBudget;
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

FletHost host = new FletHostBuilder()
            .AddStandardLoweringHandlers()
    .AddModule(new StandardFletModule(Console.Out), exposeGlobally: true)
    .Build();
FletCompilationResult compilation = FletCompilation.Create(source, filePath).Compile(host);
if (!compilation.IsSuccess)
{
    foreach (Diagnostic diagnostic in compilation.Diagnostics)
        Console.Error.WriteLine(diagnostic);
    return compilationErrorExitCode;
}

FletVirtualMachine virtualMachine = new(compilation.Module!, host);
FletExecutionResult execution = virtualMachine.Execute(new FletExecutionOptions
{
    InstructionBudget = instructionBudget
});
if (!execution.IsSuccess)
{
    Console.Error.WriteLine(execution.Error);
    return runtimeErrorExitCode;
}

FletExecutionOptions eventOptions = new() { InstructionBudget = instructionBudget };
foreach (EventInvocation invocation in eventInvocations)
{
    execution = virtualMachine.InvokeEvent(
        invocation.EventName,
        invocation.Arguments.ToArray(),
        eventOptions);
    if (!execution.IsSuccess)
    {
        Console.Error.WriteLine(execution.Error);
        return runtimeErrorExitCode;
    }
}

return 0;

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
        "[--max-instructions <count>] [--invoke <event> [--arg <value>]...] <file.flet>");
}

internal sealed class EventInvocation(string eventName)
{
    public string EventName { get; } = eventName;

    public List<FletValue> Arguments { get; } = [];
}
