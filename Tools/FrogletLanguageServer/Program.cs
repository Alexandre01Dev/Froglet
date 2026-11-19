using Froglet.LanguageServer;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Handlers;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Workspace;
using Microsoft.Extensions.DependencyInjection;
using OmniSharp.Extensions.JsonRpc;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Server;

ServerOptions options = ServerOptions.Parse(args);

if (options.Error is not null)
{
    Console.Error.WriteLine($"froglet-lsp: {options.Error}");
    Console.Error.WriteLine();
    Console.Error.WriteLine(ServerOptions.HelpText);
    return 2;
}

if (options.ShowHelp)
{
    Console.Error.WriteLine(ServerOptions.HelpText);
    return 0;
}

if (options.ShowVersion)
{
    // Version goes to stdout: it is a normal query, not protocol traffic.
    Console.WriteLine($"{FrogletServerInfo.Name} {FrogletServerInfo.Version}");
    return 0;
}

ServerLog.Configure(options.LogLevel, options.LogFile, writeToStandardError: true);
ServerLog.Information($"{FrogletServerInfo.Name} {FrogletServerInfo.Version} starting on stdio");

DocumentStore documents = new();
DocumentChangeBroker broker = new();
FrogletAnalyzer analyzer = new();
AnalysisStatistics statistics = new();
RequestContext requestContext = new(documents, analyzer);
WorkspaceIndex workspaceIndex = new(documents);
IntrospectionEndpoints introspection = new(documents, statistics);

try
{
    LanguageServer server = await LanguageServer.From(builder => builder
        .WithInput(Console.OpenStandardInput())
        .WithOutput(Console.OpenStandardOutput())
        .WithServerInfo(new OmniSharp.Extensions.LanguageServer.Protocol.Models.ServerInfo
        {
            Name = FrogletServerInfo.Name,
            Version = FrogletServerInfo.Version,
        })
        .WithServices(services => services
            .AddSingleton(options)
            .AddSingleton(documents)
            .AddSingleton(broker)
            .AddSingleton(analyzer)
            .AddSingleton(requestContext)
            .AddSingleton(workspaceIndex)
            // Resolved lazily: building the library index forces the host, and that cost
            // belongs to the warm-up rather than to server construction.
            .AddSingleton(provider => new LanguageFeatures(
                provider.GetRequiredService<FrogletAnalyzer>().Library))
            .AddSingleton(provider => provider.GetRequiredService<FrogletAnalyzer>().Engine))
        .WithHandler<DocumentSyncHandler>()
        .WithHandler<CompletionRequestHandler>()
        .WithHandler<HoverRequestHandler>()
        .WithHandler<DefinitionRequestHandler>()
        .WithHandler<DocumentSymbolRequestHandler>()
        .WithHandler<SemanticTokensRequestHandler>()
        .WithHandler<ReferencesRequestHandler>()
        .WithHandler<RenameRequestHandler>()
        .WithHandler<SignatureHelpRequestHandler>()
        .OnRequest<IntrospectDocumentParams, IntrospectDocumentResult>(
            IntrospectionEndpoints.DocumentMethod,
            request => Task.FromResult(introspection.Describe(request)))
        .OnRequest<IntrospectAnalysisParams, IntrospectAnalysisResult>(
            IntrospectionEndpoints.AnalysisMethod,
            request => Task.FromResult(introspection.DescribeAnalysis(request)))
        .OnInitialize(async (_, request, cancellationToken) =>
        {
            ServerLog.Information(
                $"initialize from client '{request.ClientInfo?.Name ?? "<unknown>"}' " +
                $"{request.ClientInfo?.Version ?? string.Empty} rootUri={request.RootUri?.ToString() ?? "<none>"}");

            // Positions stay UTF-16: the protocol layer offers no way to announce anything
            // else, and a server that silently used another encoding would be off by a column
            // on the first accented character. Warn if the client cannot speak it.
            IReadOnlyList<string> offered = request.Capabilities?.General?.PositionEncodings
                ?.Select(encoding => encoding.ToString()).ToArray() ?? [];

            if (offered.Count > 0 && !offered.Contains(PositionEncodingNames.Utf16))
            {
                ServerLog.Warning(
                    $"client offers position encodings [{string.Join(", ", offered)}] but not " +
                    $"'{PositionEncodingNames.Utf16}'; the server uses UTF-16 regardless and " +
                    "columns may be off on non-ASCII text");
            }

            documents.Encoding = PositionEncoding.Utf16;

            // Finish before the initialize response so didOpen never races project-interface
            // loading or compiler JIT on a cold process.
            string? workspacePath = request.RootUri?.GetFileSystemPath();
            await Task.Run(() => analyzer.WarmUp(workspacePath), cancellationToken);
        })
        .OnInitialized((_, _, _, _) =>
        {
            ServerLog.Information("initialized");
            return Task.CompletedTask;
        })
        .OnStarted((_, _) =>
        {
            ServerLog.Information("server started");
            return Task.CompletedTask;
        }));

    // Wired after construction on purpose: publishing needs the finished server, and the
    // sync handler that feeds it was built before the server existed. The broker is the seam.
    DiagnosticsPublisher publisher = new(server, documents);
    await using AnalysisScheduler scheduler = new(analyzer, statistics, publisher.PublishAsync);

    broker.Changed = (document, _) =>
    {
        scheduler.Schedule(document);
        return Task.CompletedTask;
    };

    broker.Closed = (document, _) =>
    {
        scheduler.Cancel(document.Uri);
        publisher.Clear(document);
        return Task.CompletedTask;
    };

    await server.WaitForExit;
    ServerLog.Information("exit");
    return 0;
}
catch (Exception exception)
{
    ServerLog.Error($"fatal: {exception}");
    return 1;
}
finally
{
    ServerLog.Close();
}
