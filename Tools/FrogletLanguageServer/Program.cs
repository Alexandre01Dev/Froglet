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

// The server never runs inside the folder it analyses. An editor may start it there (JetBrains does), and on Windows
// a process's current directory is one of the places native libraries are searched: a library planted in a cloned
// repository must never be the one the runtime finds. Every path the server handles is absolute; the log file, the
// one relative path it accepts, is resolved first. See Docs/froglet/security.md.
string? logFile = options.LogFile is null ? null : Path.GetFullPath(options.LogFile);
Directory.SetCurrentDirectory(AppContext.BaseDirectory);

ServerLog.Configure(options.LogLevel, logFile, writeToStandardError: true);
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
            .AddSingleton(new Froglet.LanguageServer.Engine.NativeContractLocator())
            .AddSingleton<NativeNavigator>()
            // Resolved lazily so language features build the library index only if requested.
            .AddSingleton(provider => new LanguageFeatures(
                provider.GetRequiredService<FrogletAnalyzer>().Library))
            .AddSingleton(provider => provider.GetRequiredService<FrogletAnalyzer>().Engine))
        .WithHandler<DocumentSyncHandler>()
        .WithHandler<CompletionRequestHandler>()
        .WithHandler<HoverRequestHandler>()
        .WithHandler<DefinitionRequestHandler>()
        .WithHandler<TypeDefinitionRequestHandler>()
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
        .OnRequest<ContractAccessParams, ContractAccessResult>(
            ContractAccessEndpoint.Method,
            request => Task.FromResult(ContractAccessEndpoint.Describe(request)))
        .OnInitialize((_, request, _) =>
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

            // The folders the editor opened: where find-references looks when it starts from a contract that
            // lives outside every project, bundled beside this server.
            List<string> roots = [];
            foreach (OmniSharp.Extensions.LanguageServer.Protocol.Models.WorkspaceFolder folder in
                     request.WorkspaceFolders ?? [])
            {
                roots.Add(folder.Uri.GetFileSystemPath());
            }

            if (roots.Count == 0 && request.RootUri is { } rootUri)
                roots.Add(rootUri.GetFileSystemPath());

            workspaceIndex.WorkspaceRoots = roots;

            return Task.CompletedTask;
        })
        .OnInitialized((_, _, response, _) =>
        {
            // Tells clients they may ask which documents to open read-only (froglet/contractAccess).
            response.Capabilities.Experimental ??= new Dictionary<string, Newtonsoft.Json.Linq.JToken>();
            response.Capabilities.Experimental[ContractAccessEndpoint.Capability] = true;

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
    await using DiagnosticsPublisher publisher = new(server, documents);
    await using AnalysisScheduler scheduler = new(analyzer, statistics, publisher.PublishAsync);

    Task ScheduleCurrentSnapshotAsync(TextDocumentState document)
    {
        if (!ReferenceEquals(documents.TryGet(document.Uri), document))
        {
            ServerLog.Debug(
                $"skipping superseded document event for {document.FilePath} v{document.Version}");
            return Task.CompletedTask;
        }

        scheduler.Schedule(document);
        return Task.CompletedTask;
    }

    broker.Attach(
        (document, _) => ScheduleCurrentSnapshotAsync(document),
        (document, _) => ScheduleCurrentSnapshotAsync(document),
        (document, _) =>
        {
            scheduler.Cancel(document.Uri);
            return publisher.ClearAsync(document);
        });

    await server.WaitForExit;
    await broker.WaitForIdleAsync();
    await scheduler.WaitForIdleAsync();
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
