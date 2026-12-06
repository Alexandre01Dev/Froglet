using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Froglet.Debugging;

namespace Froglet.CodeRun;

/// <summary>
/// Requests and results as JSON, the way the browser's runtime and a CI report carry them. Written by hand with
/// <see cref="Utf8JsonWriter"/> and read with <see cref="JsonDocument"/>: no reflection, so the wasm build trims well.
/// </summary>
public static class CodeRunJson
{
    /// <summary>
    /// A request: <c>{ files: { "main.flet": "…" }, stdin?, caps?: [], budget?, outputLimit?, trace? }</c>, or the
    /// older one-file shape <c>{ source, stdin?, … }</c>. Null, with <paramref name="error"/>, when it does not parse.
    /// </summary>
    public static CodeRunRequest? ReadRequest(string json, out string? error)
    {
        error = null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 });
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "A request is a JSON object.";
                return null;
            }
            List<CodeRunFile> files = [];
            if (root.TryGetProperty("files", out JsonElement filesElement) && filesElement.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty file in filesElement.EnumerateObject())
                {
                    if (files.Count > CodeRunLimits.MaxFiles)
                        break;
                    files.Add(new CodeRunFile(file.Name, file.Value.GetString() ?? ""));
                }
            }
            else if (root.TryGetProperty("source", out JsonElement source) && source.ValueKind == JsonValueKind.String)
            {
                files.Add(new CodeRunFile(CodeRunLimits.EntryFileName, source.GetString()!));
            }
            List<string> capabilities = [];
            if (root.TryGetProperty("caps", out JsonElement caps) && caps.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement capability in caps.EnumerateArray())
                {
                    if (capabilities.Count > CodeRunLimits.MaxCapabilities)
                        break;
                    capabilities.Add(capability.GetString() ?? "");
                }
            }
            return new CodeRunRequest
            {
                Files = files,
                Stdin = root.TryGetProperty("stdin", out JsonElement stdin) && stdin.ValueKind == JsonValueKind.String ? stdin.GetString() : null,
                Capabilities = capabilities,
                InstructionBudget = Number(root, "budget"),
                OutputLimit = (int)Math.Clamp(Number(root, "outputLimit"), 0, int.MaxValue),
                TraceValues = root.TryGetProperty("trace", out JsonElement trace) && trace.ValueKind == JsonValueKind.True,
            };
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            error = "The request is not valid JSON: " + exception.Message;
            return null;
        }
    }

    private static long Number(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number)
            ? (long)Math.Clamp(number, 0, long.MaxValue)
            : 0;

    /// <summary>
    /// A result: <c>{ ok, exitCode, reason?, stdout, stderr, stdoutTruncated, instructions, diagnostics: [{ code,
    /// message, severity, phase, file, line, column, endLine, endColumn, start, length, help?, notes? }], timings:
    /// { compileMs, runMs }, values?, valuesTruncated? }</c>.
    /// </summary>
    public static string WriteResult(CodeRunResult result) => Write(writer => WriteResultFields(writer, result));

    /// <summary>The fields of <see cref="WriteResult"/>, into an object the caller opened.</summary>
    public static void WriteResultFields(Utf8JsonWriter writer, CodeRunResult result)
    {
        writer.WriteBoolean("ok", result.IsSuccess);
        writer.WriteNumber("exitCode", result.ExitCode);
        if (result.Reason is not null)
            writer.WriteString("reason", result.Reason);
        writer.WriteString("stdout", result.Stdout);
        writer.WriteString("stderr", result.Stderr);
        writer.WriteBoolean("stdoutTruncated", result.StdoutTruncated);
        writer.WriteNumber("instructions", result.Instructions);
        writer.WriteStartArray("diagnostics");
        foreach (CodeRunDiagnostic diagnostic in result.Diagnostics)
            WriteDiagnostic(writer, diagnostic);
        writer.WriteEndArray();
        writer.WriteStartObject("timings");
        writer.WriteNumber("compileMs", result.CompileMs);
        writer.WriteNumber("runMs", result.RunMs);
        writer.WriteEndObject();
        if (result.Values is { } values)
        {
            writer.WriteStartArray("values");
            foreach (FletTracedValue value in values)
            {
                writer.WriteStartObject();
                writer.WriteNumber("line", value.Line);
                if (value.Name is null)
                    writer.WriteNull("name");
                else
                    writer.WriteString("name", value.Name);
                writer.WriteNumber("count", value.Count);
                writer.WriteString("last", value.Last);
                writer.WriteStartArray("values");
                foreach (string item in value.Values)
                    writer.WriteStringValue(item);
                writer.WriteEndArray();
                writer.WriteBoolean("more", value.MoreValues);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteBoolean("valuesTruncated", result.ValuesTruncated);
        }
    }

    public static void WriteDiagnostic(Utf8JsonWriter writer, CodeRunDiagnostic diagnostic)
    {
        writer.WriteStartObject();
        writer.WriteString("code", diagnostic.Code);
        writer.WriteString("message", diagnostic.Message);
        writer.WriteString("severity", diagnostic.Severity);
        writer.WriteString("phase", diagnostic.Phase);
        writer.WriteString("file", diagnostic.File);
        writer.WriteNumber("line", diagnostic.Line);
        writer.WriteNumber("column", diagnostic.Column);
        writer.WriteNumber("endLine", diagnostic.EndLine);
        writer.WriteNumber("endColumn", diagnostic.EndColumn);
        writer.WriteNumber("start", diagnostic.Start);
        writer.WriteNumber("length", diagnostic.Length);
        if (diagnostic.Help is not null)
            writer.WriteString("help", diagnostic.Help);
        if (diagnostic.Notes is { Count: > 0 } notes)
        {
            writer.WriteStartArray("notes");
            foreach (string note in notes)
                writer.WriteStringValue(note);
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }

    /// <summary>Writes one JSON object through <paramref name="body"/> and returns it as text.</summary>
    public static string Write(Action<Utf8JsonWriter> body)
    {
        ArrayBufferWriter<byte> buffer = new(1024);
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions
               {
                   // Pages put these strings in the DOM with textContent, never as HTML, so HTML-safe escaping would
                   // only make program output harder to read in the raw answer.
                   Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
               }))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
