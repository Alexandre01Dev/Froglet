public static class Things
{
    public static int Fine() => 1;
    public static Span<int> Slice(int[] numbers) => numbers;
    public static T Same<T>(T value) => value;
    public static unsafe void Raw(int* at) { }
}

public static class Words
{
    public static string Shout(string text) => text.ToUpperInvariant();
}

public interface IMade { static abstract int Count(); }

/// <summary>Holds one of anything.</summary>
public class Box<T> { }
