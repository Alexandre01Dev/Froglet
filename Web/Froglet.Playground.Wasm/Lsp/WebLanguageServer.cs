using System.Buffers;
using System.Text;
using System.Text.Json;
using Froglet.LanguageServer;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Engine;
using Froglet.LanguageServer.Language;
using Froglet.Syntax;
using Froglet.Text;
using FrogletDiagnostic = Froglet.Diagnostics.Diagnostic;
using Froglet.Diagnostics;

namespace Froglet.Playground.Wasm.Lsp;

/// <summary>
/// The Froglet language server for a browser: the desktop server's analysis core behind a
/// small JSON-RPC dispatcher instead of OmniSharp.
/// </summary>
/// <remarks>
/// <para>
/// Everything that knows the language — <see cref="FrogletAnalyzer"/>, <see cref="LanguageFeatures"/>,
/// <see cref="SemanticTokenBuilder"/>, <see cref="DeclarationIndex"/> — is compiled from the
/// desktop server's own source files. What lives here is only the protocol: reading requests,
/// shaping answers, the same mapping the desktop handlers do with OmniSharp's models. OmniSharp
/// itself (Newtonsoft, Reactive, MediatR, stream pipes and threads) is what does not belong in a
/// single-threaded browser module.
/// </para>
/// <para>
/// Synchronous by design: the browser calls <see cref="Handle"/> with one message and gets every
/// message it produces back at once. The client debounces <c>didChange</c>; each one analyses the
/// buffer and publishes its diagnostics in the same answer.
/// </para>
/// <para>
/// Single document workspace: cross-file definitions and references are left out, since a
/// playground has one file. Full text sync only.
/// </para>
/// </remarks>
internal sealed class WebLanguageServer
{
    private const int MethodNotFound = -32601;
    private const int InvalidParams = -32602;
    private const int InternalError = -32603;
    private const int ServerNotInitialized = -32002;

    public static WebLanguageServer Instance { get; } = new();

    private readonly DocumentStore _documents = new();
    private readonly FrogletAnalyzer _analyzer = new(builder => PlaygroundRunner.ConfigureHost(builder));
    private LanguageFeatures? _features;
    private bool _initialized;

    private LanguageFeatures Features => _features ??= new LanguageFeatures(_analyzer.Library);

    /// <summary>What the example's packages declare (set when they are loaded); empty for a plain playground.</summary>
    internal PackageSymbols Packages { get; set; } = PackageSymbols.Empty;

    /// <summary>Handles one message; returns a JSON array of the outgoing messages.</summary>
    public string Handle(string message)
    {
        List<string> outgoing = [];
        JsonElement id = default;
        bool isRequest = false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(message);
            JsonElement root = document.RootElement;
            isRequest = root.TryGetProperty("id", out id);
            if (isRequest)
                id = id.Clone();
            string method = root.TryGetProperty("method", out JsonElement methodElement)
                ? methodElement.GetString() ?? string.Empty
                : string.Empty;
            JsonElement parameters = root.TryGetProperty("params", out JsonElement p) ? p : default;

            if (!_initialized && method != "initialize" && isRequest)
            {
                outgoing.Add(Error(id, ServerNotInitialized, "The server is not initialized."));
                return Batch(outgoing);
            }

            switch (method)
            {
                case "initialize":
                    _initialized = true;
                    outgoing.Add(Response(id, Initialize));
                    break;
                case "initialized":
                case "$/setTrace":
                case "$/cancelRequest":
                    break;
                case "shutdown":
                    outgoing.Add(Response(id, writer => writer.WriteNullValue()));
                    break;
                case "exit":
                    break;
                case "textDocument/didOpen":
                    DidOpen(parameters, outgoing);
                    break;
                case "textDocument/didChange":
                    DidChange(parameters, outgoing);
                    break;
                case "textDocument/didClose":
                    DidClose(parameters, outgoing);
                    break;
                case "textDocument/completion":
                    outgoing.Add(Answer(id, parameters, Completion));
                    break;
                case "textDocument/hover":
                    outgoing.Add(Answer(id, parameters, Hover));
                    break;
                case "textDocument/definition":
                    outgoing.Add(Answer(id, parameters, Definition));
                    break;
                case "textDocument/signatureHelp":
                    outgoing.Add(Answer(id, parameters, SignatureHelp));
                    break;
                case "textDocument/documentSymbol":
                    outgoing.Add(Answer(id, parameters, DocumentSymbols));
                    break;
                case "textDocument/semanticTokens/full":
                    outgoing.Add(Answer(id, parameters, SemanticTokens));
                    break;
                default:
                    if (isRequest)
                        outgoing.Add(Error(id, MethodNotFound, $"Unknown method '{method}'."));
                    break;
            }
        }
        catch (Exception exception)
        {
            ServerLog.Error($"[froglet-lsp] {exception}");
            if (isRequest)
                outgoing.Add(Error(id, InternalError, exception.Message));
        }

        return Batch(outgoing);
    }

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    private static void Initialize(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteStartObject("capabilities");
        writer.WriteString("positionEncoding", "utf-16");
        writer.WriteNumber("textDocumentSync", 1);   // full
        writer.WriteStartObject("completionProvider");
        writer.WriteStartArray("triggerCharacters");
        writer.WriteStringValue(".");
        writer.WriteEndArray();
        writer.WriteBoolean("resolveProvider", false);
        writer.WriteEndObject();
        writer.WriteBoolean("hoverProvider", true);
        writer.WriteStartObject("signatureHelpProvider");
        writer.WriteStartArray("triggerCharacters");
        writer.WriteStringValue("(");
        writer.WriteStringValue(",");
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteBoolean("definitionProvider", true);
        writer.WriteBoolean("documentSymbolProvider", true);
        writer.WriteStartObject("semanticTokensProvider");
        writer.WriteStartObject("legend");
        writer.WriteStartArray("tokenTypes");
        foreach (string type in SemanticTokenBuilder.TokenTypeLegend)
            writer.WriteStringValue(type);
        writer.WriteEndArray();
        writer.WriteStartArray("tokenModifiers");
        foreach (string modifier in SemanticTokenBuilder.TokenModifierLegend)
            writer.WriteStringValue(modifier);
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteBoolean("full", true);
        writer.WriteBoolean("range", false);
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteStartObject("serverInfo");
        writer.WriteString("name", FrogletServerInfo.Name);
        writer.WriteString("version", FrogletServerInfo.Version);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    // ── Document sync ─────────────────────────────────────────────────────────

    private void DidOpen(JsonElement parameters, List<string> outgoing)
    {
        JsonElement item = parameters.GetProperty("textDocument");
        string uri = item.GetProperty("uri").GetString()!;
        TextDocumentState state = _documents.Open(
            uri,
            ToFilePath(uri),
            item.TryGetProperty("languageId", out JsonElement language) ? language.GetString() ?? FrogletServerInfo.LanguageId : FrogletServerInfo.LanguageId,
            item.TryGetProperty("version", out JsonElement version) ? version.GetInt32() : 0,
            item.GetProperty("text").GetString() ?? string.Empty);
        outgoing.Add(PublishDiagnostics(state));
    }

    private void DidChange(JsonElement parameters, List<string> outgoing)
    {
        string uri = parameters.GetProperty("textDocument").GetProperty("uri").GetString()!;
        int version = parameters.GetProperty("textDocument").TryGetProperty("version", out JsonElement v)
            ? v.GetInt32()
            : 0;
        TextDocumentState? current = _documents.TryGet(uri);
        if (current is null)
            return;

        // Full sync was negotiated: the last change carries the whole buffer.
        string? content = null;
        foreach (JsonElement change in parameters.GetProperty("contentChanges").EnumerateArray())
            content = change.GetProperty("text").GetString();
        if (content is null)
            return;

        TextDocumentState next = _documents.Open(uri, current.FilePath, current.LanguageId, version, content);
        outgoing.Add(PublishDiagnostics(next));
    }

    private void DidClose(JsonElement parameters, List<string> outgoing)
    {
        string uri = parameters.GetProperty("textDocument").GetProperty("uri").GetString()!;
        _documents.Close(uri);
        outgoing.Add(Notification("textDocument/publishDiagnostics", writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("uri", uri);
            writer.WriteStartArray("diagnostics");
            writer.WriteEndArray();
            writer.WriteEndObject();
        }));
    }

    private string PublishDiagnostics(TextDocumentState state)
    {
        AnalysisResult analysis = _analyzer.Analyze(state, CancellationToken.None);
        IReadOnlyList<FrogletDiagnostic> diagnostics =
            analysis.DiagnosticsByFile.TryGetValue(state.FilePath, out IReadOnlyList<FrogletDiagnostic>? found)
                ? found
                : [];

        return Notification("textDocument/publishDiagnostics", writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("uri", state.Uri);
            writer.WriteNumber("version", state.Version);
            writer.WriteStartArray("diagnostics");
            foreach (FrogletDiagnostic diagnostic in diagnostics)
                WriteDiagnostic(writer, diagnostic, state.Coordinates);
            writer.WriteEndArray();
            writer.WriteEndObject();
        });
    }

    /// <summary>Same shape as the desktop server's <c>DiagnosticTranslator</c>.</summary>
    private static void WriteDiagnostic(Utf8JsonWriter writer, FrogletDiagnostic diagnostic, TextCoordinates coordinates)
    {
        writer.WriteStartObject();
        WriteRange(writer, "range", coordinates, EnsureVisible(diagnostic.Span, coordinates));
        writer.WriteNumber("severity", diagnostic.Severity switch
        {
            FletDiagnosticSeverity.Warning => 2,
            FletDiagnosticSeverity.Information => 3,
            FletDiagnosticSeverity.Hint => 4,
            _ => 1,
        });
        writer.WriteString("code", diagnostic.Code);
        writer.WriteString("source", "froglet");
        List<string> parts = [diagnostic.Message];
        if (!string.IsNullOrWhiteSpace(diagnostic.Help))
            parts.Add($"help: {diagnostic.Help}");
        parts.AddRange(diagnostic.Notes.Select(note => $"note: {note}"));
        writer.WriteString("message", string.Join('\n', parts));
        writer.WriteEndObject();
    }

    /// <summary>A zero-width range draws nothing; widen it to one character.</summary>
    private static TextSpan EnsureVisible(TextSpan span, TextCoordinates coordinates)
    {
        if (span.Length > 0)
            return span;

        (int line, _) = coordinates.ToPosition(span.Start);
        int lineEndOffset = coordinates.ToOffset(line, int.MaxValue);
        return span.Start < lineEndOffset
            ? new TextSpan(span.Start, 1)
            : new TextSpan(Math.Max(0, span.Start - 1), Math.Min(1, span.Start));
    }

    // ── Requests ──────────────────────────────────────────────────────────────

    private readonly record struct Target(TextDocumentState Document, SyntaxTree Tree, int Offset);

    /// <summary>Re-parses the current buffer, as the desktop server's RequestContext does.</summary>
    private bool TryResolve(JsonElement parameters, out Target target)
    {
        target = default;
        string? uri = parameters.ValueKind == JsonValueKind.Object &&
                      parameters.TryGetProperty("textDocument", out JsonElement item)
            ? item.GetProperty("uri").GetString()
            : null;
        TextDocumentState? state = uri is null ? null : _documents.TryGet(uri);
        if (state is null)
            return false;

        int offset = 0;
        if (parameters.TryGetProperty("position", out JsonElement position))
        {
            offset = state.Coordinates.ToOffset(
                position.GetProperty("line").GetInt32(),
                position.GetProperty("character").GetInt32());
        }

        target = new Target(state, _analyzer.ParseForFeatures(state).SyntaxTree, offset);
        return true;
    }

    private void Completion(JsonElement parameters, Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteBoolean("isIncomplete", false);
        writer.WriteStartArray("items");
        if (TryResolve(parameters, out Target target))
        {
            // After import, inside import m.{…} or after m. for a package module, only the package's names fit.
            var packaged = Packages.Complete(target.Document.Content, target.Offset);
            EngineAwareness engine = _analyzer.Engine;
            EngineSlot? slot = engine.SlotAt(target.Tree, target.Offset);
            IReadOnlyList<CompletionEntry> entries = packaged is { Exclusive: true } ? Array.Empty<CompletionEntry>() : slot is null
                ? Features.Complete(target.Tree, target.Offset, _analyzer.LibraryFor(target.Document.FilePath))
                : engine.Complete(slot, engine.ProjectFor(target.Document.FilePath));
            HashSet<string> offered = new(StringComparer.Ordinal);
            foreach (CompletionEntry entry in entries)
            {
                offered.Add(entry.Label);
                writer.WriteStartObject();
                writer.WriteString("label", entry.Label);
                writer.WriteNumber("kind", CompletionKind(entry.Kind));
                if (entry.Detail is not null)
                    writer.WriteString("detail", entry.Detail);
                if (entry.Documentation is not null)
                {
                    writer.WriteStartObject("documentation");
                    writer.WriteString("kind", "markdown");
                    writer.WriteString("value", entry.Documentation);
                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
            }

            // The packages' own functions: after import, inside import m.{…}, after m. and for imported names.
            if (packaged is not null)
            {
                foreach (string module in packaged.Value.Modules)
                {
                    if (!offered.Add(module))
                        continue;
                    writer.WriteStartObject();
                    writer.WriteString("label", module);
                    writer.WriteNumber("kind", 9);   // module
                    writer.WriteEndObject();
                }
                foreach (PackageSymbols.Symbol symbol in packaged.Value.Symbols)
                {
                    if (!offered.Add(symbol.Item.Name))
                        continue;
                    writer.WriteStartObject();
                    writer.WriteString("label", symbol.Item.Name);
                    writer.WriteNumber("kind", symbol.Item.Kind switch
                    {
                        "function" or "method" => 3,
                        "class" or "record" or "type" => 7,
                        "interface" => 8,
                        "enum" => 13,
                        "field" => 5,
                        _ => 1,
                    });
                    writer.WriteString("detail", symbol.Item.Signature);
                    if (PackageSymbols.FirstParagraph(symbol.Item.Doc) is { } doc)
                    {
                        writer.WriteStartObject("documentation");
                        writer.WriteString("kind", "markdown");
                        writer.WriteString("value", doc);
                        writer.WriteEndObject();
                    }
                    writer.WriteStartObject("labelDetails");
                    writer.WriteString("description", $"{symbol.Package} · {symbol.Module}");
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }
            }
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>The identifier at an offset, and the qualifier written before it (<c>json.format</c> in <c>json.format.object</c>).</summary>
    private static (string? Qualifier, string Name, int Start, int End)? WordAt(string text, int offset)
    {
        int start = Math.Clamp(offset, 0, text.Length);
        int end = start;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_'))
            start--;
        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
            end++;
        if (end == start || char.IsDigit(text[start]))
            return null;
        string? qualifier = null;
        if (start > 1 && text[start - 1] == '.')
        {
            int qualifierStart = start - 1;
            while (qualifierStart > 0 && (char.IsLetterOrDigit(text[qualifierStart - 1]) || text[qualifierStart - 1] is '_' or '.'))
                qualifierStart--;
            if (qualifierStart < start - 1)
                qualifier = text[qualifierStart..(start - 1)];
        }
        return (qualifier, text[start..end], start, end);
    }

    private PackageSymbols.Symbol? PackageSymbolAt(Target target, out TextSpan span)
    {
        span = default;
        if (Packages.IsEmpty || WordAt(target.Document.Content, target.Offset) is not { } word)
            return null;
        span = TextSpan.FromBounds(word.Start, word.End);
        return Packages.Resolve(target.Document.Content, word.Qualifier, word.Name);
    }

    /// <summary>A package symbol's documentation page, as a path on the registry: the client turns it into a link.</summary>
    private static string DocumentationPath(PackageSymbols.Symbol symbol) =>
        $"/docs/{Uri.EscapeDataString(symbol.Package)}/{Uri.EscapeDataString(symbol.Version)}/api/{Uri.EscapeDataString(symbol.Module)}#{symbol.Anchor}";

    private void SignatureHelp(JsonElement parameters, Utf8JsonWriter writer)
    {
        if (!TryResolve(parameters, out Target target))
        {
            writer.WriteNullValue();
            return;
        }
        if (SignatureHelper.HelpAll(target.Tree, target.Offset, _analyzer.LibraryFor(target.Document.FilePath)) is { } help)
        {
            writer.WriteStartObject();
            writer.WriteNumber("activeSignature", help.ActiveSignature);
            writer.WriteNumber("activeParameter", help.ActiveParameter);
            writer.WriteStartArray("signatures");
            foreach (SignatureHelper.Signature signature in help.Signatures)
                WriteSignature(writer, signature.Label, signature.Parameters, signature.Documentation);
            writer.WriteEndArray();
            writer.WriteEndObject();
            return;
        }
        if (Packages.CallAt(target.Document.Content, target.Offset) is { } call)
        {
            (string label, IReadOnlyList<string> parameterLabels) = PackageSymbols.SignatureOf(call.Symbol.Item);
            writer.WriteStartObject();
            writer.WriteNumber("activeSignature", 0);
            writer.WriteNumber("activeParameter", Math.Min(call.Argument, Math.Max(0, parameterLabels.Count - 1)));
            writer.WriteStartArray("signatures");
            WriteSignature(writer, label, parameterLabels, PackageSymbols.FirstParagraph(call.Symbol.Item.Doc));
            writer.WriteEndArray();
            writer.WriteEndObject();
            return;
        }
        writer.WriteNullValue();
    }

    private static void WriteSignature(Utf8JsonWriter writer, string label, IReadOnlyList<string> parameters, string? documentation)
    {
        writer.WriteStartObject();
        writer.WriteString("label", label);
        if (documentation is not null)
            writer.WriteString("documentation", documentation);
        writer.WriteStartArray("parameters");
        foreach (string parameter in parameters)
        {
            writer.WriteStartObject();
            writer.WriteString("label", parameter);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private void Hover(JsonElement parameters, Utf8JsonWriter writer)
    {
        HoverInfo? info = TryResolve(parameters, out Target target)
            ? Features.Hover(target.Tree, target.Offset, _analyzer.LibraryFor(target.Document.FilePath))
            : null;
        if (info is null)
        {
            // A package's own symbol: its signature, the first paragraph of its doc, where it comes from, and its page.
            if (TryResolve(parameters, out Target packaged) && PackageSymbolAt(packaged, out TextSpan symbolSpan) is { } symbol)
            {
                string text = $"```froglet\n{symbol.Item.Signature}\n```";
                if (PackageSymbols.FirstParagraph(symbol.Item.Doc) is { } doc)
                    text += $"\n\n{doc}";
                writer.WriteStartObject();
                writer.WriteStartObject("contents");
                writer.WriteString("kind", "markdown");
                writer.WriteString("value", text);
                writer.WriteEndObject();
                WriteRange(writer, "range", packaged.Document.Coordinates, symbolSpan);
                // Not LSP: what the page needs to show it as text and link its documentation.
                writer.WriteStartObject("frogpkg");
                writer.WriteString("signature", symbol.Item.Signature);
                if (PackageSymbols.FirstParagraph(symbol.Item.Doc) is { } summary)
                    writer.WriteString("doc", summary);
                writer.WriteString("package", symbol.Package);
                writer.WriteString("version", symbol.Version);
                writer.WriteString("module", symbol.Module);
                writer.WriteString("path", DocumentationPath(symbol));
                writer.WriteEndObject();
                writer.WriteEndObject();
                return;
            }
            writer.WriteNullValue();
            return;
        }

        string markdown = $"```froglet\n{info.Signature}\n```";
        if (!string.IsNullOrWhiteSpace(info.Documentation))
            markdown += $"\n\n{info.Documentation}";

        writer.WriteStartObject();
        writer.WriteStartObject("contents");
        writer.WriteString("kind", "markdown");
        writer.WriteString("value", markdown);
        writer.WriteEndObject();
        WriteRange(writer, "range", target.Document.Coordinates, info.Span);
        writer.WriteEndObject();
    }

    private void Definition(JsonElement parameters, Utf8JsonWriter writer)
    {
        TextSpan? span = TryResolve(parameters, out Target target)
            ? Features.Definition(target.Tree, target.Offset)
            : null;
        writer.WriteStartArray();
        if (span is not null)
        {
            writer.WriteStartObject();
            writer.WriteString("uri", target.Document.Uri);
            WriteRange(writer, "range", target.Document.Coordinates, span.Value);
            writer.WriteEndObject();
        }
        else if (target.Document is not null && PackageSymbolAt(target, out TextSpan symbolSpan) is { } symbol)
        {
            // Defined in a package: its documentation page on the registry (the client checks the path's shape).
            writer.WriteStartObject();
            writer.WriteString("uri", "frogpkg-docs:" + DocumentationPath(symbol));
            WriteRange(writer, "range", target.Document.Coordinates, symbolSpan);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private void DocumentSymbols(JsonElement parameters, Utf8JsonWriter writer)
    {
        writer.WriteStartArray();
        if (TryResolve(parameters, out Target target))
        {
            foreach (Declaration declaration in Features.Symbols(target.Tree))
                WriteSymbol(writer, target.Document, declaration);
        }

        writer.WriteEndArray();
    }

    private static void WriteSymbol(Utf8JsonWriter writer, TextDocumentState document, Declaration declaration)
    {
        writer.WriteStartObject();
        writer.WriteString("name", declaration.Name.Length == 0 ? "?" : declaration.Name);
        if (declaration.Detail is not null)
            writer.WriteString("detail", declaration.Detail);
        writer.WriteNumber("kind", SymbolKind(declaration.Kind));
        WriteRange(writer, "range", document.Coordinates, declaration.FullSpan);
        WriteRange(writer, "selectionRange", document.Coordinates, declaration.NameSpan);
        writer.WriteStartArray("children");
        foreach (Declaration child in declaration.Children)
            WriteSymbol(writer, document, child);
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private void SemanticTokens(JsonElement parameters, Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("data");
        if (TryResolve(parameters, out Target target))
        {
            // LSP's relative encoding: each token as (Δline, Δstart, length, type, modifiers),
            // in document order. Tokens are sorted first because the builder's two sources
            // (lexer, declaration index) are not interleaved for us.
            List<(int Line, int Start, int Length, int Type, int Modifiers)> tokens = [];
            foreach (SemanticToken token in SemanticTokenBuilder.Build(target.Document.Text, target.Tree))
            {
                ((int Line, int Character) start, (int Line, int Character) end) =
                    target.Document.Coordinates.ToRange(token.Span);
                if (start.Line != end.Line || end.Character <= start.Character)
                    continue;
                tokens.Add((start.Line, start.Character, end.Character - start.Character,
                    (int)token.Type, token.IsDeclaration ? 1 : 0));
            }

            tokens.Sort((a, b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Start.CompareTo(b.Start));
            int previousLine = 0;
            int previousStart = 0;
            foreach ((int line, int start, int length, int type, int modifiers) in tokens)
            {
                int deltaLine = line - previousLine;
                int deltaStart = deltaLine == 0 ? start - previousStart : start;
                if (deltaLine == 0 && deltaStart < 0)
                    continue;   // overlapping token: the protocol cannot say it
                writer.WriteNumberValue(deltaLine);
                writer.WriteNumberValue(deltaStart);
                writer.WriteNumberValue(length);
                writer.WriteNumberValue(type);
                writer.WriteNumberValue(modifiers);
                previousLine = line;
                previousStart = start;
            }
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    // ── Protocol mapping (the desktop handlers' tables) ───────────────────────

    private static int CompletionKind(CompletionEntryKind kind) => kind switch
    {
        CompletionEntryKind.Keyword => 14,
        CompletionEntryKind.Constant => 21,
        CompletionEntryKind.Function => 3,
        CompletionEntryKind.Method => 2,
        CompletionEntryKind.Property => 10,
        CompletionEntryKind.Class => 7,
        CompletionEntryKind.Interface => 8,
        CompletionEntryKind.Parameter or CompletionEntryKind.Variable => 6,
        CompletionEntryKind.Field => 5,
        CompletionEntryKind.Event => 23,
        CompletionEntryKind.Module => 9,
        _ => 1,
    };

    private static int SymbolKind(DeclarationKind kind) => kind switch
    {
        DeclarationKind.Constant => 14,
        DeclarationKind.Function => 12,
        DeclarationKind.Method => 6,
        DeclarationKind.Constructor => 9,
        DeclarationKind.Class => 5,
        DeclarationKind.Struct => 23,
        DeclarationKind.Interface => 11,
        DeclarationKind.Field => 8,
        DeclarationKind.Event => 24,
        DeclarationKind.Import => 2,
        _ => 13,
    };

    /// <summary>A URI's path, which is what the analyzer uses as the file name.</summary>
    private static string ToFilePath(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) && parsed.IsFile
            ? parsed.LocalPath
            : "/" + uri.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();

    // ── JSON-RPC plumbing ─────────────────────────────────────────────────────

    private static void WriteRange(Utf8JsonWriter writer, string name, TextCoordinates coordinates, TextSpan span)
    {
        ((int Line, int Character) start, (int Line, int Character) end) = coordinates.ToRange(span);
        writer.WriteStartObject(name);
        writer.WriteStartObject("start");
        writer.WriteNumber("line", start.Line);
        writer.WriteNumber("character", start.Character);
        writer.WriteEndObject();
        writer.WriteStartObject("end");
        writer.WriteNumber("line", end.Line);
        writer.WriteNumber("character", end.Character);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static string Answer(JsonElement id, JsonElement parameters, Action<JsonElement, Utf8JsonWriter> handler)
    {
        if (parameters.ValueKind != JsonValueKind.Object)
            return Error(id, InvalidParams, "Missing params.");
        return Response(id, writer => handler(parameters, writer));
    }

    private static string Response(JsonElement id, Action<Utf8JsonWriter> result) => Message(writer =>
    {
        writer.WritePropertyName("id");
        id.WriteTo(writer);
        writer.WritePropertyName("result");
        result(writer);
    });

    private static string Error(JsonElement id, int code, string message) => Message(writer =>
    {
        writer.WritePropertyName("id");
        if (id.ValueKind == JsonValueKind.Undefined)
            writer.WriteNullValue();
        else
            id.WriteTo(writer);
        writer.WriteStartObject("error");
        writer.WriteNumber("code", code);
        writer.WriteString("message", message);
        writer.WriteEndObject();
    });

    private static string Notification(string method, Action<Utf8JsonWriter> parameters) => Message(writer =>
    {
        writer.WriteString("method", method);
        writer.WritePropertyName("params");
        parameters(writer);
    });

    private static string Message(Action<Utf8JsonWriter> body)
    {
        ArrayBufferWriter<byte> buffer = new(512);
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions
               {
                   Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
               }))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            body(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static string Batch(List<string> messages) => "[" + string.Join(',', messages) + "]";
}
