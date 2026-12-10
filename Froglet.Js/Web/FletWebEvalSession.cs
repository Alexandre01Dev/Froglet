using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Debugging;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Js.Web;

/// <summary>What the host does with a console request: answer it now, or post a message to the page.</summary>
/// <param name="Answer">The console's answer (a compile error), when there is nothing to run.</param>
/// <param name="PagePayload">The payload to post to the page on <see cref="FletWebEvalSession.Channel"/>.</param>
public sealed record FletWebEvalStep(string? Answer, string? PagePayload);

/// <summary>A hot reload prepared by <see cref="FletWebEvalSession.PrepareReload"/>: the payload to post, or why there is none.</summary>
/// <param name="PagePayload">
/// <c>{type: "reload", js, templates}</c>, to post to the page on <see cref="FletWebEvalSession.Channel"/>; null when the
/// new source does not build.
/// </param>
/// <param name="Diagnostics">The dev build's diagnostics (its errors when <paramref name="PagePayload"/> is null).</param>
public sealed record FletWebReloadStep(string? PagePayload, IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>Whether there is a payload to post.</summary>
    public bool IsSuccess => PagePayload is not null;
}

/// <summary>
/// The evaluation console of a web app in dev mode (Docs/froglet/web.md, "Dev eval"). The host (the Studio) keeps
/// one session per running dev build (<c>frog build --target web --dev</c>, <see cref="FletWebCompiler.CompileFile(string, FletHost?, bool)"/>):
/// <see cref="Prepare"/> compiles a request <c>{id, expr, scope?}</c> in the context of the entry module (or of the
/// screen or store <c>scope</c> names) with the real compiler, and gives the JavaScript to post to the page on
/// <see cref="Channel"/>; the page's agent runs it and sends its value back on that channel; <see cref="Complete"/>
/// turns that into the answer <c>{id, ok: true, value, type, ms}</c> or <c>{id, ok: false, error: {message, line,
/// column}}</c>, the shape <c>frog debug</c>'s evaluate gives while paused. The value is written by
/// <see cref="FletValuePreview"/>, the debugger's formatter.
/// </summary>
public sealed partial class FletWebEvalSession
{
    /// <summary>The page channel the console's messages travel on, both ways.</summary>
    public const string Channel = "froglet.eval";

    private const string EvalName = "__froglet_eval";

    private string _entry;
    private readonly Func<FletHost> _host;
    private BytecodeModule _page;
    private (string Entry, BytecodeModule Page)? _reloading;
    private readonly Dictionary<string, int> _functions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _globals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _records = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _enums = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _classes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _pending = new(StringComparer.Ordinal);

    private FletWebEvalSession(string entry, Func<FletHost> host, BytecodeModule page)
    {
        _entry = entry;
        _host = host;
        _page = page;
        Index(page);
    }

    /// <summary>The page's names, which the expressions' compiled code is renamed to.</summary>
    private void Index(BytecodeModule page)
    {
        foreach (Dictionary<string, int> names in new[] { _functions, _globals, _records, _enums, _classes })
            names.Clear();
        for (int id = 0; id < page.Functions.Count; id++)
        {
            if (FunctionKey(page, id) is { } key)
                Add(_functions, key, id);
        }
        for (int slot = 0; slot < page.GlobalNames.Count; slot++)
            Add(_globals, GlobalKey(page, slot), slot);
        for (int id = 0; id < page.Records.Count; id++)
            Add(_records, page.Records[id].Name, id);
        for (int id = 0; id < page.Enums.Count; id++)
            Add(_enums, page.Enums[id].Name, id);
        for (int id = 0; id < page.Classes.Count; id++)
            Add(_classes, page.Classes[id].Name, id);
    }

    /// <summary>
    /// A session for the dev build of <paramref name="entryPath"/>, as it was built: the page's program is compiled again
    /// here to know its names. <paramref name="host"/> makes the build's host (<see cref="FletWebCompiler.CreateHost()"/>
    /// by default).
    /// </summary>
    public static FletWebEvalSession Open(string entryPath, Func<FletHost>? host = null)
    {
        host ??= FletWebCompiler.CreateHost;
        string entry = FletBuildTargets.ResolveSourceFile(Path.GetFullPath(entryPath), FletBuildTarget.Web);
        FletCompilationResult compiled = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host());
        if (!compiled.IsSuccess)
        {
            throw new InvalidOperationException("The page's program does not compile: " +
                string.Join("; ", compiled.Diagnostics.Where(d => d.Severity == FletDiagnosticSeverity.Error).Take(3)));
        }
        return new FletWebEvalSession(entry, host, compiled.Module!);
    }

    /// <summary>Compiles the console's request; see <see cref="FletWebEvalStep"/>.</summary>
    public FletWebEvalStep Prepare(string request)
    {
        JsonNode? id = null;
        string expression;
        string scope;
        try
        {
            JsonObject parsed = JsonNode.Parse(request) as JsonObject ?? throw new JsonException("not an object");
            id = parsed["id"]?.DeepClone();
            expression = parsed["expr"]?.GetValue<string>() ?? throw new JsonException("no expr");
            scope = parsed["scope"]?.GetValue<string>() ?? "global";
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return new FletWebEvalStep(Error(id, "The request is not {id, expr, scope?}: " + exception.Message, 1, 1), null);
        }
        if (string.IsNullOrWhiteSpace(expression))
            return new FletWebEvalStep(Error(id, "The expression is empty.", 1, 1), null);

        string? file = scope == "global" ? _entry : ScopeFile(scope);
        if (file is null)
            return new FletWebEvalStep(Error(id, $"There is no screen or store named '{scope}' in this app.", 1, 1), null);

        string source = File.ReadAllText(file);
        // As a value first; an expression that has none (a call of a Void function) as a statement.
        // The value is held in a local whose type the compiler infers: the answer's type.
        string prefix = "\nfun " + EvalName + "(): Any? {\nconst " + EvalName + "_value = (";
        (FletWebCompiler.DevEvalCompilation compiled, int start) =
            Compile(source, file, prefix, expression, ");\nreturn " + EvalName + "_value;\n}\n");
        if (compiled.JavaScript is null)
        {
            (FletWebCompiler.DevEvalCompilation statement, int statementStart) =
                Compile(source, file, "\nfun " + EvalName + "(): Any? {\n", expression, ";\nreturn null;\n}\n");
            if (statement.JavaScript is not null)
                (compiled, start) = (statement, statementStart);
        }
        if (compiled.JavaScript is null)
        {
            Diagnostic? first = compiled.Diagnostics.FirstOrDefault(d => d.Severity == FletDiagnosticSeverity.Error);
            (int line, int column) = first is not null && first.FilePath == file &&
                first.Span.Start >= start && first.Span.Start <= start + expression.Length
                ? Position(expression, first.Span.Start - start)
                : (1, 1);
            return new FletWebEvalStep(Error(id, first?.Message ?? "The expression does not compile.", line, column), null);
        }

        string javaScript;
        try
        {
            javaScript = Rename(compiled);
        }
        catch (InvalidOperationException exception)
        {
            return new FletWebEvalStep(Error(id, exception.Message, 1, 1), null);
        }
        string? type = compiled.ReturnTypeName is { Length: > 0 } t && t != FletTypeFacts.Any ? t : null;
        _pending[Key(id)] = type;
        return new FletWebEvalStep(null, new JsonObject { ["id"] = id?.DeepClone(), ["js"] = javaScript }.ToJsonString());
    }

    /// <summary>
    /// Hot reload (Docs/froglet/web.md, "Hot reload"): the dev build of <paramref name="newEntryPath"/> (the app's
    /// entry, edited) as the payload <c>{type: "reload", js, templates}</c> to post to the page on <see cref="Channel"/>.
    /// The page carries its stores' values over to the new module and answers on that channel
    /// <c>{type: "reloaded", statePreserved, reason?}</c> (or <c>{type: "reloadFailed", reason}</c>), which
    /// <see cref="Complete"/> takes: from a <c>reloaded</c> on, expressions are compiled against the new program.
    /// </summary>
    public FletWebReloadStep PrepareReload(string newEntryPath)
    {
        string entry = FletBuildTargets.ResolveSourceFile(Path.GetFullPath(newEntryPath), FletBuildTarget.Web);
        FletWebCompilationResult built = FletWebCompiler.CompileFile(entry, _host(), dev: true);
        if (!built.IsSuccess)
            return new FletWebReloadStep(null, built.Diagnostics);
        FletCompilationResult compiled = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(_host());
        if (!compiled.IsSuccess)
            return new FletWebReloadStep(null, compiled.Diagnostics);
        _reloading = (entry, compiled.Module!);
        JsonObject templates = [];
        foreach ((string id, string html) in built.Templates)
            templates[id] = html;
        string payload = new JsonObject { ["type"] = "reload", ["js"] = built.JavaScript, ["templates"] = templates }.ToJsonString();
        return new FletWebReloadStep(payload, built.Diagnostics);
    }

    /// <summary>
    /// The console's answer to the page's message on <see cref="Channel"/>. A hot reload's notice (a message with a
    /// <c>type</c>: <c>reloaded</c>, <c>reloadFailed</c>) is given back as the page wrote it; after <c>reloaded</c> the
    /// session names the new program (<see cref="PrepareReload"/>).
    /// </summary>
    public string Complete(string pagePayload)
    {
        JsonObject answer = JsonNode.Parse(pagePayload) as JsonObject
            ?? throw new ArgumentException("The page's answer is not a JSON object.", nameof(pagePayload));
        if (answer["type"]?.GetValue<string>() is { } type)
        {
            if (type == "reloaded" && _reloading is { } reloaded)
            {
                (_entry, _page) = reloaded;
                Index(_page);
            }
            _reloading = null;
            return pagePayload;
        }
        JsonNode? id = answer["id"]?.DeepClone();
        string key = Key(id);
        _pending.Remove(key, out string? staticType);
        double ms = Math.Round(answer["ms"]?.GetValue<double>() ?? 0, 3);
        if (answer["ok"]?.GetValue<bool>() != true)
        {
            // A failure at run time: the page knows no position inside the expression, its start stands for it.
            string message = answer["error"]?["message"]?.GetValue<string>() ?? "The evaluation failed.";
            return Error(id, message, 1, 1);
        }
        using JsonDocument tree = JsonDocument.Parse(answer["tree"]?.ToJsonString() ?? "{\"k\":\"n\"}");
        return new JsonObject
        {
            ["id"] = id,
            ["ok"] = true,
            ["value"] = FletValuePreview.Format(FromJson(tree.RootElement)),
            ["type"] = staticType ?? answer["rt"]?.GetValue<string>() ?? FletTypeFacts.Any,
            ["ms"] = ms
        }.ToJsonString();
    }

    /// <summary>The preview the page's agent sent (froglet-dev.js's tree), for <see cref="FletValuePreview.Format"/>.</summary>
    public static FletPreviewNode FromJson(JsonElement node)
    {
        string kind = node.GetProperty("k").GetString() ?? "x";
        string? text = node.TryGetProperty("t", out JsonElement t) ? t.GetString() : null;
        string? name = node.TryGetProperty("name", out JsonElement n) ? n.GetString() : null;
        int total = node.TryGetProperty("n", out JsonElement count) ? count.GetInt32() : 0;
        bool elided = node.TryGetProperty("e", out _);
        List<FletPreviewEntry> items = [];
        if (node.TryGetProperty("i", out JsonElement list))
        {
            foreach (JsonElement pair in list.EnumerateArray())
            {
                JsonElement first = pair[0];
                FletPreviewNode value = FromJson(pair[1]);
                items.Add(kind == "m"
                    ? new FletPreviewEntry(null, FromJson(first), value)
                    : new FletPreviewEntry(first.ValueKind == JsonValueKind.String ? first.GetString() : null, null, value));
            }
        }
        FletPreviewKind previewKind = kind switch
        {
            "n" => FletPreviewKind.Null,
            "b" => FletPreviewKind.Bool,
            "i" => FletPreviewKind.Int,
            "f" => FletPreviewKind.Float,
            "s" => FletPreviewKind.String,
            "l" => FletPreviewKind.List,
            "m" => FletPreviewKind.Map,
            "r" => FletPreviewKind.Record,
            "o" => FletPreviewKind.Object,
            "e" => FletPreviewKind.Enum,
            _ => FletPreviewKind.Other
        };
        return new FletPreviewNode(previewKind, text, name, items, total, elided);
    }

    private (FletWebCompiler.DevEvalCompilation, int) Compile(string source, string file, string prefix, string expression,
        string suffix)
    {
        string separator = source.EndsWith('\n') ? "" : "\n";
        int appended = source.Length + separator.Length;
        int start = appended + prefix.Length;
        string text = source + separator + prefix + expression + suffix;
        return (FletWebCompiler.CompileEval(text, file, _host(), EvalName, appended), start);
    }

    /// <summary>The file of the module a scope names: its file name without extension (and .web, .native).</summary>
    private string? ScopeFile(string scope)
    {
        foreach (SourceText text in _page.Sources)
        {
            string name = Path.GetFileName(text.FilePath);
            int dot = name.IndexOf('.');
            if (dot > 0 && string.Equals(name[..dot], scope, StringComparison.Ordinal) && File.Exists(text.FilePath))
                return FletBuildTargets.ResolveSourceFile(text.FilePath, FletBuildTarget.Web);
        }
        return null;
    }

    // The eval's code names this program's functions, globals and definitions by number; the page numbers its own.
    // Each is renamed to the page's by its name and the file that declares it; what the expression declares itself
    // gets names of its own ($e…).
    [GeneratedRegex(@"(?<![\w$])(\$G|\$c|f|g|R|N|O)(\d+)(?![\w$])")]
    private static partial Regex Identifier();

    private string Rename(FletWebCompiler.DevEvalCompilation compiled)
    {
        BytecodeModule module = compiled.Module!;
        string code = compiled.JavaScript!;
        StringBuilder output = new();
        int index = 0;
        while (index < code.Length)
        {
            char character = code[index];
            if (character is '"' or '\'' or '`')
            {
                int end = index + 1;
                while (end < code.Length && code[end] != character)
                    end += code[end] == '\\' ? 2 : 1;
                end = Math.Min(end + 1, code.Length);
                output.Append(code, index, end - index);
                index = end;
                continue;
            }
            int next = index;
            while (next < code.Length && code[next] is not ('"' or '\'' or '`'))
                next++;
            output.Append(Identifier().Replace(code[index..next], match => Rename(module, compiled, match)));
            index = next;
        }
        return output.ToString();
    }

    private string Rename(BytecodeModule module, FletWebCompiler.DevEvalCompilation compiled, Match match)
    {
        string prefix = match.Groups[1].Value;
        int number = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        switch (prefix)
        {
            case "f" or "$c":
            {
                if (number < module.Functions.Count && compiled.IsNew(number))
                    return (prefix == "f" ? "$e" : "$ec") + number.ToString(CultureInfo.InvariantCulture);
                string? key = number < module.Functions.Count ? FunctionKey(module, number) : null;
                return prefix + Find(_functions, key, "function", key is null ? null : module.Functions[number].Name);
            }
            case "g" or "$G":
            {
                string? key = number < module.GlobalNames.Count ? GlobalKey(module, number) : null;
                return prefix + Find(_globals, key, "variable", key is null ? null : Plain(module.GlobalNames[number]));
            }
            case "R":
                return prefix + Find(_records, number < module.Records.Count ? module.Records[number].Name : null, "record", null);
            case "N":
                return prefix + Find(_enums, number < module.Enums.Count ? module.Enums[number].Name : null, "enum", null);
            default:
                return prefix + Find(_classes, number < module.Classes.Count ? module.Classes[number].Name : null, "class", null);
        }
    }

    private static string Find(Dictionary<string, int> names, string? key, string what, string? display)
    {
        if (key is null || !names.TryGetValue(key, out int id))
        {
            throw new InvalidOperationException(
                $"The {what} '{display ?? key}' is not in the running page: rebuild it with frog build --target web --dev.");
        }
        if (id < 0)
            throw new InvalidOperationException($"The {what} '{display ?? key}' is ambiguous in the running page.");
        return id.ToString(CultureInfo.InvariantCulture);
    }

    private static string? FunctionKey(BytecodeModule module, int id)
    {
        FletFunction function = module.Functions[id];
        if (function.Name.StartsWith("$lambda:", StringComparison.Ordinal) || function.EntryPoint < 0 ||
            function.EntryPoint >= module.Instructions.Count)
            return null;
        return function.Name + "\u0001" + FileOf(module, module.Instructions[function.EntryPoint].SourceIndex);
    }

    private static string GlobalKey(BytecodeModule module, int slot)
    {
        int declared = module.DebugInfo.GetGlobalDeclarationInstruction(slot);
        int store = Math.Clamp(declared - 1, 0, Math.Max(0, module.Instructions.Count - 1));
        string file = declared > 0 && module.Instructions.Count > 0 ? FileOf(module, module.Instructions[store].SourceIndex) : "";
        return Plain(module.GlobalNames[slot]) + "\u0001" + file;
    }

    // An included module's private variable is "$local:<n>:name", n counted over the program: the name is what stays.
    private static string Plain(string name)
    {
        if (!name.StartsWith("$local:", StringComparison.Ordinal))
            return name;
        int colon = name.IndexOf(':', "$local:".Length);
        return colon < 0 ? name : name[(colon + 1)..];
    }

    private static string FileOf(BytecodeModule module, int sourceIndex) =>
        sourceIndex >= 0 && sourceIndex < module.Sources.Count ? module.Sources[sourceIndex].FilePath : "";

    private static void Add(Dictionary<string, int> names, string key, int id)
    {
        if (!names.TryAdd(key, id))
            names[key] = -1;
    }

    private static string Key(JsonNode? id) => id?.ToJsonString() ?? "null";

    private static (int Line, int Column) Position(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        int line = 1;
        int lineStart = 0;
        for (int index = 0; index < offset; index++)
        {
            if (text[index] == '\n')
            {
                line++;
                lineStart = index + 1;
            }
        }
        return (line, offset - lineStart + 1);
    }

    private static string Error(JsonNode? id, string message, int line, int column) => new JsonObject
    {
        ["id"] = id?.DeepClone(),
        ["ok"] = false,
        ["error"] = new JsonObject { ["message"] = message, ["line"] = line, ["column"] = column }
    }.ToJsonString();
}
