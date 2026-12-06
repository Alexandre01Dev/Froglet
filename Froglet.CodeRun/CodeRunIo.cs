using System.Text;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.CodeRun;

/// <summary>
/// The program's standard output: captured in memory, capped, and retargeted for each run.
/// </summary>
/// <remarks>
/// The standard library binds its writer when the host is built, and building a host for every
/// run would repeat work that never changes. One writer therefore lives as long as the host and
/// is reset at the start of each run. The cap protects the tab, not the program: a loop that
/// prints until its instruction budget runs out would otherwise build a string of hundreds of
/// megabytes before the budget stops it.
/// </remarks>
public sealed class CapturedOutput : TextWriter
{
    private readonly StringBuilder _buffer = new();
    private int _limit = int.MaxValue;

    /// <summary>
    /// print() ends every line with WriteLine, which writes <c>CoreNewLine</c>: Environment.NewLine unless set, so
    /// "\r\n" on Windows. Set to '\n' whatever the platform, so an example prints the same bytes in a page, in CI on
    /// Linux and in CI on Windows.
    /// </summary>
    public CapturedOutput() => CoreNewLine = ['\n'];

    public override Encoding Encoding => Encoding.Unicode;

    /// <summary>Whether output was dropped because the cap was reached.</summary>
    public bool Truncated { get; private set; }

    /// <summary>Empties the buffer and sets the cap, in UTF-16 code units, for the next run.</summary>
    public void Reset(int limit)
    {
        _buffer.Clear();
        _limit = Math.Max(0, limit);
        Truncated = false;
    }

    /// <summary>Everything written since the last <see cref="Reset"/>, up to the cap.</summary>
    public string Text => _buffer.ToString();

    public override void Write(char value)
    {
        if (_buffer.Length < _limit)
            _buffer.Append(value);
        else
            Truncated = true;
    }

    public override void Write(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return;

        int room = _limit - _buffer.Length;
        if (value.Length <= room)
        {
            _buffer.Append(value);
            return;
        }

        if (room > 0)
            _buffer.Append(value, 0, room);
        Truncated = true;
    }

    public override void Write(char[] buffer, int index, int count) => Write(new string(buffer, index, count));
}

/// <summary>
/// Gives Froglet programs a standard input: <c>readLine()</c>, global, returning the next line
/// or <c>null</c> once the input is exhausted.
/// </summary>
/// <remarks>
/// The standard library has no input today, and an exercise that reads its data is the most
/// common shape there is ("read n, then n numbers"). It lives here rather than in <c>std</c>
/// because it is a host decision — a game has no standard input — and moving it into the
/// standard library later only means registering the same function there.
/// </remarks>
public sealed class StandardInputModule : IFletModule
{
    private TextReader _input = TextReader.Null;

    public FletModuleInfo Info { get; } = new("io", new Version(0, 1, 0), FletApiVersion.V1);

    /// <summary>Sets the text the next run reads from; <see langword="null"/> means an empty input.</summary>
    public void Reset(string? input) => _input = input is null ? TextReader.Null : new StringReader(input);

    public void Register(FletModuleBuilder module)
    {
        module.NativeFunction(
            "readLine",
            minimumArguments: 0,
            maximumArguments: 0,
            ReadLine,
            realTimeSafe: false,
            mayAllocate: true,
            functionInterface: new FletNativeFunctionInterface(
                "Reads the next line of standard input, without its line break, or returns null at the end of the input.",
                "String?",
                []));
    }

    private FletCallResult ReadLine(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        string? line = _input.ReadLine();
        return FletCallResult.Success(line is null ? FletValue.Null : FletValue.FromString(line));
    }
}
