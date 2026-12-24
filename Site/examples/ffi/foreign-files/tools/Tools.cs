/// <summary>A word and how many times it is written.</summary>
public record Count(string Word, int Times);

public static class Tools
{
    /// <summary>The words written most, the most frequent first.</summary>
    public static List<Count> MostUsed(string text, int howMany) =>
        text.Split(' ')
            .GroupBy(word => word)
            .Select(group => new Count(group.Key, group.Count()))
            .OrderByDescending(count => count.Times).ThenBy(count => count.Word)
            .Take(howMany)
            .ToList();

    /// <summary>The port a text says.</summary>
    /// <exception cref="FormatException">When it is not a number.</exception>
    public static int ParsePort(string text) => int.Parse(text);
}

/// <summary>Counts steps.</summary>
public class Counter(int start)
{
    /// <summary>Where it is.</summary>
    public int Value { get; private set; } = start;

    public void Add(int steps) => Value += steps;
}
