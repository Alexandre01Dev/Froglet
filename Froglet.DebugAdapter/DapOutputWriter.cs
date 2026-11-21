using System.Text;
using System.Text.Json.Nodes;

namespace Froglet.DebugAdapter;

/// <summary>
/// A writer whose text becomes DAP <c>output</c> events: what the program prints shows in the editor's debug
/// console. Text is sent line by line, or on flush, so a partial line is not split across events needlessly.
/// </summary>
internal sealed class DapOutputWriter(DapChannel channel, string category) : TextWriter
{
    private readonly StringBuilder _pending = new();
    private readonly object _gate = new();

    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        lock (_gate)
        {
            _pending.Append(value);
            if (value == '\n')
                FlushPending();
        }
    }

    public override void Write(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return;
        lock (_gate)
        {
            _pending.Append(value);
            if (value.Contains('\n'))
                FlushPending();
        }
    }

    public override void Write(char[] buffer, int index, int count) => Write(new string(buffer, index, count));

    public override void Flush()
    {
        lock (_gate)
            FlushPending();
    }

    private void FlushPending()
    {
        if (_pending.Length == 0)
            return;
        string text = _pending.ToString();
        _pending.Clear();
        channel.SendEvent("output", new JsonObject { ["category"] = category, ["output"] = text });
    }
}
