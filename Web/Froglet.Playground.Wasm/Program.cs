using System.Runtime.InteropServices.JavaScript;
using Froglet.Playground.Wasm.Lsp;

namespace Froglet.Playground.Wasm;

/// <summary>
/// The JS-visible surface of the module. <c>froglet-worker.js</c> is its only caller; pages use
/// the promise API of <c>froglet-playground.js</c>.
/// </summary>
/// <remarks>
/// Main is empty and never called: the worker reaches these exports through
/// <c>getAssemblyExports</c>, which needs a live runtime, not a finished program (calling
/// <c>dotnet.run()</c> would even shut the runtime down after Main returns).
/// </remarks>
public static partial class Program
{
    public static void Main()
    {
    }

    /// <summary>Compiles <paramref name="source"/>; JSON answer, see <see cref="PlaygroundRunner.Compile"/>.</summary>
    [JSExport]
    public static string Compile(string source) => PlaygroundRunner.Compile(source);

    /// <summary>Compiles and runs <paramref name="source"/>; JSON answer, see <see cref="PlaygroundRunner.Run"/>.</summary>
    /// <param name="source">The program.</param>
    /// <param name="stdin">What <c>readLine()</c> reads, or null.</param>
    /// <param name="maxInstructions">VM instruction budget; 0 or less means the default. A double
    /// because JS numbers are; budgets stay far below 2^53.</param>
    /// <param name="maxOutputChars">Output cap in UTF-16 code units; 0 or less means the default.</param>
    /// <param name="traceValues">Also answer with the values each line assigned or computed.</param>
    [JSExport]
    public static string Run(string source, string? stdin, double maxInstructions, int maxOutputChars, bool traceValues) =>
        PlaygroundRunner.Run(source, stdin, (long)maxInstructions, maxOutputChars, traceValues);

    /// <summary>
    /// Runs a <c>froglet-embed/2</c> request (several files, standard input, declared capabilities, budget); JSON in
    /// and out, see <see cref="PlaygroundRunner.RunRequest"/>.
    /// </summary>
    [JSExport]
    public static string RunRequest(string json) => PlaygroundRunner.RunRequest(json);

    /// <summary>Loads a runnable example's packages, checked against their integrity; see <see cref="PlaygroundRunner.LoadPackages"/>.</summary>
    [JSExport]
    public static string LoadPackages(string json) => PlaygroundRunner.LoadPackages(json);

    /// <summary>
    /// Handles one LSP JSON-RPC message and returns a JSON array of the messages to send back
    /// (the response, if any, then notifications such as <c>publishDiagnostics</c>).
    /// </summary>
    [JSExport]
    public static string Lsp(string message) => WebLanguageServer.Instance.Handle(message);

    /// <summary>Versions and defaults, as JSON.</summary>
    [JSExport]
    public static string Info() => PlaygroundRunner.Write(writer =>
    {
        writer.WriteString("playground", "0.1.0");
        writer.WriteString("froglet", typeof(Froglet.Runtime.FletVirtualMachine).Assembly.GetName().Version?.ToString() ?? "?");
        writer.WriteString("languageServer", Froglet.LanguageServer.FrogletServerInfo.Version);
        writer.WriteString("runtime", System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
        writer.WriteNumber("defaultMaxInstructions", PlaygroundRunner.DefaultInstructionBudget);
        writer.WriteNumber("defaultMaxOutputChars", PlaygroundRunner.DefaultOutputLimit);
    });
}
