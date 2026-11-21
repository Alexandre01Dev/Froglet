using System.Text;

namespace Froglet.LanguageServer.Mcp.Engine;

/// <summary>
/// Where a program's <c>print</c> goes while the server runs it: kept for the result, never standard output
/// (which carries the protocol), and capped so a printing loop cannot exhaust memory.
/// </summary>
internal sealed class CapturedOutput(int limit) : TextWriter
{
    private readonly StringBuilder _text = new();
    private readonly Lock _gate = new();

    public override Encoding Encoding => Encoding.UTF8;

    /// <summary>True when the program printed more than the limit and the rest was dropped.</summary>
    public bool Truncated { get; private set; }

    public override void Write(char value)
    {
        lock (_gate)
        {
            if (_text.Length < limit)
                _text.Append(value);
            else
                Truncated = true;
        }
    }

    public override void Write(string? value)
    {
        if (value is null)
            return;
        lock (_gate)
        {
            int room = limit - _text.Length;
            if (value.Length <= room)
            {
                _text.Append(value);
                return;
            }
            if (room > 0)
                _text.Append(value, 0, room);
            Truncated = true;
        }
    }

    public override void Write(char[] buffer, int index, int count) => Write(new string(buffer, index, count));

    /// <summary>Everything printed since the previous call, and whether some of it was dropped; both reset.</summary>
    public (string Text, bool Truncated) Take()
    {
        lock (_gate)
        {
            (string, bool) taken = (_text.ToString(), Truncated);
            _text.Clear();
            Truncated = false;
            return taken;
        }
    }
}
