using System.Reflection;
[assembly: AssemblyTitle("x")]
namespace Shop.Tools;

public static class Sizes { public const int Small = 3; internal const int Hidden = 4; public const string Name = "n"; }
public enum Mode { Slow, Fast }

public static class Defaults
{
    public const int Limit = 10;
    const int Own = 11;
    public static int Most(int max = int.MaxValue) => max;
    public static long Least(long least = long.MinValue) => least;
    public static uint Unsigned(uint x = uint.MaxValue) => x;
    public static string Path(string path = @"C:\temp") => path;
    public static string Accent(string text = "\u00e9") => text;
    public static string Raw(string text = """a "b" c""") => text;
    public static string Joined(string text = "a" + "b") => text;
    public static int Other(int size = Sizes.Small) => size;
    public static int Mine(int size = Limit) => size;
    public static int Private(int size = Own) => size;
    public static int Sum(int size = Limit * 2 + 1) => size;
    public static int Internal(int size = Sizes.Hidden) => size;
    public static string Named(string name = Sizes.Name) => name;
    public static string Which(string name = nameof(Mode)) => name;
    public static Mode How(Mode mode = Mode.Fast) => mode;
    public static double Real(double x = Math.PI) => x;
    public static double Infinite(double x = double.PositiveInfinity) => x;
    public static float Small(float x = 1.5f) => x;
    public static char Letter(char c = '\n') => c;
    public static int Shift(int bits = 1 << 4) => bits;
    public static bool Yes(bool yes = !false) => yes;
    public static TimeSpan Wait(TimeSpan time = default) => time;
    const double Two = 2;
    const string Both = Sizes.Name + "!" + nameof(Sizes.Small);
    public static double Half(double x = 1 / Two) => x;
    public static string Text(string text = Both) => text;
    public static uint All(uint x = ~0u) => x;
    public static int Minus(int x = - -5) => x;
    public static string Holes(string text = $"a{nameof(Mode)}") => text;
    public static int? Maybe(int? x = 5) => x;
    public static int Many(int a, int b = 2, params int[] rest) => a + b + rest.Length;
}
