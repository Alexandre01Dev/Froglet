using System.Diagnostics;
using System.Text;
using Froglet.Packages;

namespace Froglet.Cli;

/// <summary>
/// The progress display of long operations: a frog crossing a river by hopping from log to log, one
/// log per slice of progress, landing on the far bank when the work is done. Waves drift and logs
/// bob on their own, so the scene never looks frozen even while a single step takes its time.
/// The scene appears only if the work lasts more than a moment, and only on an interactive
/// terminal; otherwise each stage is printed once as a plain line.
/// </summary>
internal sealed class RiverLoader : IDisposable
{
    private const int FrameMilliseconds = 45;
    private const int AppearAfterMilliseconds = 160;
    private const int LogLength = 7;
    private const string WavePattern = "~  ~~ ~   ~ ~~  ";
    private const int SceneRows = 4;

    private readonly Terminal _terminal;
    private readonly object _gate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Thread? _thread;
    private readonly int _width;
    private readonly int _logs;

    private double _progress;
    private string _label;
    private string _detail = "";
    private string? _lastPlainLabel;
    private bool _finishing;
    private bool _stopped;
    private bool _drawn;

    // Frog state: the stop it sits on (0 = near bank, 1..logs = logs, logs + 1 = far bank),
    // and the hop in flight, if any.
    private int _stop;
    private int _hopTo = -1;
    private int _hopFrame;
    private int _hopLength;
    private int _splash;
    private int _tick;

    public RiverLoader(Terminal terminal, string label) : this(terminal, label, animate: true)
    {
    }

    private RiverLoader(Terminal terminal, string label, bool animate)
    {
        _terminal = terminal;
        _label = label;
        _width = Math.Clamp(terminal.Width - 6, 36, 64);
        _logs = Math.Clamp((_width - 10) / 10, 3, 6);
        if (!animate)
            return;
        if (terminal.Interactive)
        {
            Console.CancelKeyPress += RestoreOnCancel;
            _thread = new Thread(Run) { IsBackground = true, Name = "frog-river" };
            _thread.Start();
        }
        else
        {
            PrintPlain(label);
        }
    }

    /// <summary>How many places the frog can stand on: the near bank, each log, the far bank.</summary>
    internal int Stops => _logs + 2;

    /// <summary>A loader that never animates, for rendering frames one by one (the hidden showcase).</summary>
    internal static RiverLoader ForFrames(Terminal terminal) => new(terminal, "", animate: false);

    /// <summary>Overall progress in [0, 1]; it never goes backwards.</summary>
    public void Report(double progress, string label, string detail)
    {
        lock (_gate)
        {
            _progress = Math.Max(_progress, Math.Clamp(progress, 0, 1));
            _label = label;
            _detail = detail;
        }
        if (!_terminal.Interactive)
            PrintPlain(label);
    }

    private void PrintPlain(string label)
    {
        lock (_gate)
        {
            if (label == _lastPlainLabel)
                return;
            _lastPlainLabel = label;
        }
        // Progress is not output: it goes to standard error, so `frog run … > fichier` keeps only the program's.
        _terminal.Error("· " + label + "…");
    }

    /// <summary>Lets the frog reach the far bank (on success), then removes the scene.</summary>
    public void Complete(bool success)
    {
        if (_thread is null)
            return;
        lock (_gate)
        {
            if (success)
                _progress = 1;
            _finishing = true;
            if (!success)
                _stopped = true;
        }
        _thread.Join();
        Console.CancelKeyPress -= RestoreOnCancel;
    }

    public void Dispose() => Complete(success: false);

    private void Run()
    {
        try
        {
            while (true)
            {
                Thread.Sleep(FrameMilliseconds);
                bool done;
                lock (_gate)
                {
                    done = _stopped || (_finishing && _stop == _logs + 1 && _hopTo < 0 && _splash == 0);
                    if (_finishing && !_drawn && _clock.ElapsedMilliseconds < AppearAfterMilliseconds)
                        done = true;
                }
                if (done)
                    break;
                if (_clock.ElapsedMilliseconds < AppearAfterMilliseconds)
                    continue;
                Step();
                Draw();
            }
        }
        finally
        {
            Erase();
        }
    }

    private void Step()
    {
        lock (_gate)
        {
            _tick++;
            if (_splash > 0)
                _splash--;
            int target = _progress >= 1 ? _logs + 1 : (int)Math.Floor(_progress * (_logs + 1));
            target = Math.Min(target, _logs + 1);
            if (_hopTo >= 0)
            {
                _hopFrame++;
                if (_hopFrame >= _hopLength)
                {
                    _stop = _hopTo;
                    _hopTo = -1;
                    _splash = 2;
                }
                return;
            }
            if (_stop < target)
            {
                _hopTo = _stop + 1;
                _hopFrame = 0;
                // Catch up quickly when the work has run ahead of the frog, or is already over.
                _hopLength = _finishing || target - _stop > 1 ? 3 : 6;
            }
        }
    }

    private void Draw()
    {
        string[] lines;
        lock (_gate)
            lines = Render(_tick, _stop, _hopTo, _hopFrame, _hopLength, _splash, _progress, _label, _detail);
        StringBuilder output = new();
        if (!_drawn)
        {
            output.Append("\u001b[?25l");
            _drawn = true;
        }
        else
        {
            output.Append($"\u001b[{SceneRows}F");
        }
        foreach (string line in lines)
            output.Append("\u001b[2K").Append(line).Append('\n');
        Console.Out.Write(output.ToString());
        Console.Out.Flush();
    }

    private void Erase()
    {
        if (!_drawn)
            return;
        StringBuilder output = new();
        output.Append($"\u001b[{SceneRows}F");
        for (int row = 0; row < SceneRows; row++)
            output.Append("\u001b[2K\n");
        output.Append($"\u001b[{SceneRows}F");
        output.Append("\u001b[?25h");
        Console.Out.Write(output.ToString());
        Console.Out.Flush();
        _drawn = false;
    }

    private static void RestoreOnCancel(object? sender, ConsoleCancelEventArgs e)
    {
        Console.Out.Write(Terminal.Reset + "\u001b[?25h\n");
        Console.Out.Flush();
    }

    /// <summary>One frame: waves above, the log row, waves below, and the status line.</summary>
    internal string[] Render(int tick, int stop, int hopTo, int hopFrame, int hopLength, int splash,
        double progress, string label, string detail)
    {
        int width = _width;
        Cell[] top = Waves(width, tick, 0);
        Cell[] middle = Waves(width, tick, 5);
        Cell[] bottom = Waves(width, tick, 9);

        // Banks: grass on the near side, a flowering lily pad on the far side.
        Put(top, 0, ".,.", Ink.Grass);
        Put(middle, 0, "wWw", Ink.Grass);
        Put(bottom, 0, "',.", Ink.Grass);
        Put(top, width - 3, ".,.", Ink.Grass);
        Put(middle, width - 3, "w", Ink.Grass);
        Put(middle, width - 2, "*", Ink.Flower);
        Put(middle, width - 1, "w", Ink.Grass);
        Put(bottom, width - 3, ",.'", Ink.Grass);
        for (int column = 3; column < 4; column++)
        {
            top[column] = middle[column] = bottom[column] = new Cell(' ', Ink.Water);
            top[width - 4] = middle[width - 4] = bottom[width - 4] = new Cell(' ', Ink.Water);
        }

        int span = width - 8;
        int[] centers = new int[_logs + 2];
        centers[0] = 1;
        centers[_logs + 1] = width - 2;
        for (int log = 0; log < _logs; log++)
        {
            int center = 4 + (int)((log + 0.5) * span / _logs);
            int bob = (int)Math.Round(0.9 * Math.Sin(tick * 0.11 + log * 1.9));
            int start = center - LogLength / 2 + bob;
            // Logs already crossed fade, the one under the frog warms up: the river doubles as a
            // progress bar that reads at a glance.
            int standing = hopTo < 0 ? stop : hopTo - 1;
            Ink body = log + 1 < standing ? Ink.LogCrossed : log + 1 == standing ? Ink.LogUnderFrog : Ink.Log;
            Ink ends = log + 1 < standing ? Ink.LogCrossed : Ink.LogEnd;
            for (int column = start; column < start + LogLength; column++)
                middle[column] = new Cell('=', body);
            middle[start] = new Cell('(', ends);
            middle[start + LogLength - 1] = new Cell(')', ends);
            centers[log + 1] = center + bob;
        }

        if (hopTo < 0)
        {
            int x = centers[stop];
            middle[x] = new Cell('ö', Ink.Frog);
            if (splash > 0 && stop > 0)
            {
                // A little splash where the frog lands.
                top[Math.Max(0, x - 2)] = new Cell('\'', Ink.Splash);
                top[Math.Min(width - 1, x + 2)] = new Cell('\'', Ink.Splash);
            }
        }
        else
        {
            double fraction = (hopFrame + 1) / (double)(hopLength + 1);
            int from = centers[hopTo - 1];
            int to = centers[hopTo];
            int x = (int)Math.Round(from + (to - from) * fraction);
            top[Math.Clamp(x, 0, width - 1)] = new Cell('ö', Ink.Frog);
        }

        string percent = $"{(int)Math.Round(progress * 100),3} %";
        string status = Terminal.Truncate(detail.Length == 0 ? label : $"{label} · {detail}", width - percent.Length - 1);
        string statusLine = _terminal.Paint(status[..Math.Min(label.Length, status.Length)], "1;38;5;252") +
            _terminal.Dim(status[Math.Min(label.Length, status.Length)..]);
        statusLine = Terminal.PadVisible(statusLine, width - percent.Length) + _terminal.Paint(percent, "38;5;114");

        return
        [
            "  " + Paint(top),
            "  " + Paint(middle),
            "  " + Paint(bottom),
            "  " + statusLine,
        ];
    }

    private static Cell[] Waves(int width, int tick, int phase)
    {
        Cell[] cells = new Cell[width];
        int drift = tick / 3;
        for (int column = 0; column < width; column++)
        {
            char character = WavePattern[(((column - drift + phase) % WavePattern.Length) + WavePattern.Length) % WavePattern.Length];
            cells[column] = new Cell(character, (column + phase) % 3 == 0 ? Ink.WaterLight : Ink.Water);
        }
        return cells;
    }

    private static void Put(Cell[] row, int column, string text, Ink ink)
    {
        for (int index = 0; index < text.Length && column + index < row.Length; index++)
            row[column + index] = new Cell(text[index], ink);
    }

    private string Paint(Cell[] row)
    {
        if (!_terminal.Interactive)
            return new string(row.Select(cell => cell.Character).ToArray());
        StringBuilder builder = new();
        Ink? open = null;
        foreach (Cell cell in row)
        {
            if (cell.Ink != open)
            {
                builder.Append("\u001b[0;").Append(Sgr(cell.Ink)).Append('m');
                open = cell.Ink;
            }
            builder.Append(cell.Character);
        }
        builder.Append(Terminal.Reset);
        return builder.ToString();
    }

    private static string Sgr(Ink ink) => ink switch
    {
        Ink.Water => "38;5;25",
        Ink.WaterLight => "38;5;32",
        Ink.Log => "38;5;137",
        Ink.LogEnd => "38;5;94",
        Ink.LogCrossed => "38;5;59",
        Ink.LogUnderFrog => "38;5;179",
        Ink.Frog => "1;38;5;82",
        Ink.Grass => "38;5;71",
        Ink.Flower => "1;38;5;211",
        Ink.Splash => "38;5;153",
        _ => "39"
    };

    private readonly record struct Cell(char Character, Ink Ink);

    private enum Ink : byte
    {
        Water,
        WaterLight,
        Log,
        LogEnd,
        LogCrossed,
        LogUnderFrog,
        Frog,
        Grass,
        Flower,
        Splash
    }
}

/// <summary>Maps the installer's stages onto one crossing of the river.</summary>
internal sealed class InstallProgress(RiverLoader loader) : IFrogProgress
{
    public void Report(FrogPhase phase, double fraction, string detail)
    {
        (double start, double weight, string label) = phase switch
        {
            FrogPhase.Resolve => (0.0, 0.35, "Résolution des dépendances"),
            FrogPhase.Download => (0.35, 0.45, "Téléchargement"),
            _ => (0.80, 0.20, "Installation")
        };
        loader.Report(start + weight * Math.Clamp(fraction, 0, 1), label, detail);
    }
}
