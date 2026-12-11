using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Froglet.DebugAdapter;

/// <summary>
/// The Debug Adapter Protocol's wire format: JSON messages, each preceded by a <c>Content-Length</c> header.
/// </summary>
/// <remarks>
/// Reading happens on one thread (the session's request loop). Writing happens from two: responses from the request
/// loop, events (a stop, program output) from the program's thread, so every write takes a lock and sends a whole
/// message at once.
/// </remarks>
internal sealed class DapChannel
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = false };

    private readonly Stream _input;
    private readonly Stream _output;
    private readonly object _writeGate = new();
    private int _sequence;

    public DapChannel(Stream input, Stream output)
    {
        _input = input;
        _output = output;
    }

    /// <summary>Reads the next message, or null once the client has closed the stream.</summary>
    public JsonObject? Read()
    {
        int contentLength = -1;
        while (true)
        {
            string? header = ReadHeaderLine();
            if (header is null)
                return null;
            if (header.Length == 0)
            {
                if (contentLength >= 0)
                    break;
                continue;
            }

            int colon = header.IndexOf(':');
            if (colon > 0 &&
                header[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(header[(colon + 1)..].Trim(), out int length))
            {
                contentLength = length;
            }
        }

        byte[] body = new byte[contentLength];
        int read = 0;
        while (read < contentLength)
        {
            int count = _input.Read(body, read, contentLength - read);
            if (count == 0)
                return null;
            read += count;
        }

        return JsonNode.Parse(body) as JsonObject;
    }

    public void SendResponse(JsonObject request, JsonObject? body = null)
    {
        JsonObject response = new()
        {
            ["type"] = "response",
            ["request_seq"] = request["seq"]?.GetValue<int>() ?? 0,
            ["success"] = true,
            ["command"] = request["command"]?.GetValue<string>() ?? ""
        };
        if (body is not null)
            response["body"] = body;
        Send(response);
    }

    public void SendError(JsonObject request, string message) => SendError(request, message, null, null);

    /// <summary>
    /// A failed response whose body carries <paramref name="extraBody"/>'s fields beside DAP's <c>error</c>, and
    /// <paramref name="extraError"/>'s inside it (the evaluation console's <c>ok</c>, <c>id</c>, <c>line</c>…).
    /// </summary>
    public void SendError(JsonObject request, string message, JsonObject? extraBody, JsonObject? extraError)
    {
        JsonObject error = new()
        {
            ["id"] = 1,
            ["format"] = message.Replace("{", "{{", StringComparison.Ordinal)
                .Replace("}", "}}", StringComparison.Ordinal),
            ["showUser"] = false
        };
        foreach ((string name, JsonNode? value) in extraError?.ToArray() ?? [])
        {
            extraError!.Remove(name);
            error[name] = value;
        }
        JsonObject body = new() { ["error"] = error };
        foreach ((string name, JsonNode? value) in extraBody?.ToArray() ?? [])
        {
            extraBody!.Remove(name);
            body[name] = value;
        }
        Send(new JsonObject
        {
            ["type"] = "response",
            ["request_seq"] = request["seq"]?.GetValue<int>() ?? 0,
            ["success"] = false,
            ["command"] = request["command"]?.GetValue<string>() ?? "",
            ["message"] = message,
            ["body"] = body
        });
    }

    public void SendEvent(string name, JsonObject? body = null)
    {
        JsonObject message = new() { ["type"] = "event", ["event"] = name };
        if (body is not null)
            message["body"] = body;
        Send(message);
    }

    private void Send(JsonObject message)
    {
        lock (_writeGate)
        {
            message["seq"] = ++_sequence;
            byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString(WriteOptions));
            byte[] header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
            try
            {
                _output.Write(header);
                _output.Write(body);
                _output.Flush();
            }
            catch (IOException)
            {
                // The client went away; the request loop notices on its next read.
            }
            catch (ObjectDisposedException)
            {
                // Same: the session is closing.
            }
        }
    }

    private string? ReadHeaderLine()
    {
        StringBuilder line = new();
        while (true)
        {
            int next = _input.ReadByte();
            if (next < 0)
                return line.Length == 0 ? null : line.ToString();
            if (next == '\n')
                return line.ToString().TrimEnd('\r');
            line.Append((char)next);
        }
    }
}
