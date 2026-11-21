using Froglet.Hosting;
using Froglet.LanguageServer.Mcp.Engine;
using Froglet.LanguageServer.Mcp.Explain;
using Froglet.LanguageServer.Mcp.Protocol;
using Froglet.LanguageServer.Mcp.Toolset;

namespace Froglet.LanguageServer.Mcp;

/// <summary>How a host sets up the Froglet MCP server.</summary>
public sealed class FrogletMcpOptions
{
    /// <summary>Where relative paths start; the client usually starts the server in the project's folder.</summary>
    public string WorkingDirectory { get; init; } = Environment.CurrentDirectory;

    /// <summary>The version reported in <c>serverInfo</c>: the host's (frog's) version.</summary>
    public string Version { get; init; } = FrogletServerInfo.Version;

    /// <summary>
    /// Extends every analysis host, as the language server's own option does — for example to register host
    /// analyzers, whose diagnostics and fixes frog_check and frog_fix then report.
    /// </summary>
    public Action<FletHostBuilder>? ConfigureAnalysisHost { get; init; }

    /// <summary>Where frog_explain reads explanations; derived from the compiler unless a catalogue is given.</summary>
    public IFrogletExplanationSource Explanations { get; init; } = CompilerExplanationSource.Instance;

    /// <summary>
    /// Lets frog_test run tests whose code calls native (<c>extern</c>) libraries, mapping those the installed packages
    /// ship. Off by default: an agent asked to test a cloned repository would otherwise load whatever library the
    /// repository names, which is running its native code. Only the person who starts the server turns it on
    /// (<c>frog mcp --allow-native</c>); nothing in the project can. frog_verify_snippet never allows native code.
    /// </summary>
    public bool AllowNativeLibraries { get; init; }
}

/// <summary>The Froglet MCP server: the tools, over the language server's engine.</summary>
public static class FrogletMcpServer
{
    public const string Name = "froglet";

    /// <summary>What the server tells the model about itself in <c>initialize</c>.</summary>
    public const string Instructions =
        "Tools for the Froglet language (.flet files), backed by the engine of the Froglet language server: the " +
        "same compiler and analysis the editors and frog use. After editing .flet files, call frog_check on the " +
        "file or the project and correct every error before going on. For a code you do not know, call " +
        "frog_explain. To try how something behaves, run a small program with frog_verify_snippet. Run the " +
        "project's tests with frog_test. Navigate with frog_definition, frog_references and frog_hover. " +
        "frog_fix previews mechanical fixes and writes them only with apply=true. Positions are 1-based lines " +
        "and columns.";

    /// <summary>The tool definitions, for a host that wants to inspect or test them.</summary>
    public static IReadOnlyList<McpToolDefinition> CreateTools(FrogletMcpOptions options) =>
        new FrogletToolset(
                new FrogletWorkspace(options.WorkingDirectory, options.ConfigureAnalysisHost),
                options.Explanations,
                options.AllowNativeLibraries)
            .All();

    public static McpServer Create(FrogletMcpOptions options) =>
        new(new McpServerIdentity(Name, "Froglet", options.Version, Instructions), CreateTools(options));

    /// <summary>
    /// Serves on this process's standard input and output until the client closes the input. The log goes to
    /// standard error. Returns the process exit code.
    /// </summary>
    public static async Task<int> RunStdioAsync(FrogletMcpOptions options, CancellationToken cancellationToken = default)
    {
        ServerLog.Configure(ServerLogLevel.Warning, filePath: null, writeToStandardError: true);
        McpServer server = Create(options);
        await using Stream input = Console.OpenStandardInput();
        await using Stream output = Console.OpenStandardOutput();
        try
        {
            await server.RunAsync(input, output, cancellationToken);
            return 0;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ServerLog.Error($"mcp: fatal: {exception}");
            return 1;
        }
    }
}
