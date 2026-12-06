using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Cli;

/// <summary>
/// <c>std.cli</c>: what a command-line program needs of its terminal — the words it was started with, the standard
/// error, the standard input. It reaches nothing a user did not hand the program (the arguments they typed, the
/// input they piped), so it needs no capability. <c>frog tool</c> and <c>frog x</c> give a command's arguments both
/// to its entry function and to <see cref="Name"/>'s <c>args()</c> (Docs/PACKAGES.md, "Command-line tools").
/// </summary>
/// <example>
/// <code>
/// include std.cli as cli;
///
/// fun main(args: List&lt;String&gt;): Int {
///     if (args.length == 0) {
///         cli.eprint("usage: greet &lt;name&gt;")
///         return 64
///     }
///     print("Hello, " + args[0])
///     return 0
/// }
/// </code>
/// </example>
public sealed class StandardCliModule : IFletModule
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.cli";

    /// <summary>The longest line or input <c>readLine</c> and <c>readAll</c> return (16 MiB): beyond, the call fails.</summary>
    public const int MaxInputCharacters = 16 << 20;

    private static long s_identity = 3L << 52;

    private readonly IReadOnlyList<string> _arguments;
    private readonly TextWriter _error;
    private readonly TextReader _input;
    private readonly Func<bool> _isTerminal;
    private readonly string? _frogPath;

    /// <summary>A module for a program started with <paramref name="arguments"/>.</summary>
    public StandardCliModule(IReadOnlyList<string>? arguments = null, TextWriter? error = null, TextReader? input = null,
        Func<bool>? isTerminal = null, string? frogPath = null)
    {
        _arguments = arguments ?? [];
        _error = error ?? Console.Error;
        _input = input ?? Console.In;
        _isTerminal = isTerminal ?? (() => !Console.IsInputRedirected && !Console.IsOutputRedirected);
        _frogPath = frogPath;
    }

    /// <summary>The words the program was started with, without the program's own name.</summary>
    public IReadOnlyList<string> Arguments => _arguments;

    /// <inheritdoc />
    public FletModuleInfo Info { get; } = new(
        Name,
        new Version(1, 0, 0),
        FletApiVersion.V1,
        Platforms: "windows, macos, linux");

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        module.NativeFunction("args", 0, 0, Args, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface("The words the program was started with, without its own name.", "List<String>", []));
        module.NativeFunction("eprint", 1, 1, Eprint, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("Writes a line to the standard error.", "Null",
                [new FletNativeParameterInfo("text", "Any", Description: "What to write; not a String is shown as print shows it.")]));
        module.NativeFunction("readLine", 0, 0, ReadLine, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface("The next line of the standard input, without its end, or null at its end.", "String?", []));
        module.NativeFunction("readAll", 0, 0, ReadAll, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface("The rest of the standard input.", FletTypeFacts.String, []));
        module.NativeFunction("isTerminal", 0, 0, IsTerminal, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("Whether a person is at a terminal: neither input nor output redirected.", FletTypeFacts.Bool, []));
        module.NativeFunction("frogPath", 0, 0, FrogPath, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "The frog executable to start for a frog command of its own (a native tool's library calling frog), or null when frog has none to name.",
                "String?", []));
    }

    private FletCallResult FrogPath(ref FletCallContext context, ReadOnlySpan<FletValue> values) =>
        FletCallResult.Success(_frogPath is null ? FletValue.Null : FletValue.FromString(_frogPath));

    private FletCallResult Args(ref FletCallContext context, ReadOnlySpan<FletValue> values) =>
        FletCallResult.Success(FletValue.FromList(new FletList(Interlocked.Increment(ref s_identity),
            _arguments.Select(FletValue.FromString).ToArray())));

    private FletCallResult Eprint(ref FletCallContext context, ReadOnlySpan<FletValue> values)
    {
        _error.WriteLine(values[0].Kind == FletValueKind.String ? values[0].AsString() : values[0].ToDisplayString());
        _error.Flush();
        return FletCallResult.Success(FletValue.Null);
    }

    private FletCallResult ReadLine(ref FletCallContext context, ReadOnlySpan<FletValue> values)
    {
        try
        {
            System.Text.StringBuilder line = new();
            while (true)
            {
                int next = _input.Read();
                if (next < 0)
                    return FletCallResult.Success(line.Length == 0 ? FletValue.Null : FletValue.FromString(line.ToString()));
                if (next == '\n')
                    break;
                line.Append((char)next);
                if (line.Length > MaxInputCharacters)
                    return FletCallResult.Failure("FLET3007", $"A line of the input is longer than {MaxInputCharacters} characters.");
            }
            if (line.Length > 0 && line[^1] == '\r')
                line.Length--;
            return FletCallResult.Success(FletValue.FromString(line.ToString()));
        }
        catch (IOException exception)
        {
            return FletCallResult.Failure("FLET3007", $"The input cannot be read: {exception.Message}");
        }
    }

    private FletCallResult ReadAll(ref FletCallContext context, ReadOnlySpan<FletValue> values)
    {
        try
        {
            char[] buffer = new char[8192];
            System.Text.StringBuilder text = new();
            int read;
            while ((read = _input.Read(buffer, 0, buffer.Length)) > 0)
            {
                text.Append(buffer, 0, read);
                if (text.Length > MaxInputCharacters)
                    return FletCallResult.Failure("FLET3007", $"The input is longer than {MaxInputCharacters} characters.");
            }
            return FletCallResult.Success(FletValue.FromString(text.ToString()));
        }
        catch (IOException exception)
        {
            return FletCallResult.Failure("FLET3007", $"The input cannot be read: {exception.Message}");
        }
    }

    private FletCallResult IsTerminal(ref FletCallContext context, ReadOnlySpan<FletValue> values) =>
        FletCallResult.Success(FletValue.FromBoolean(_isTerminal()));
}
