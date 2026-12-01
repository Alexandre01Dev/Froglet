using System.Text;

namespace Froglet.Js.Web;

/// <summary>
/// The runtime helpers a compiled module may call (<c>froglet-lib.js</c>, embedded), as named chunks with their
/// dependencies. <see cref="Link"/> keeps the chunks a module names and what they need, in the file's order: the
/// module pays only for what its code uses (the tree-shaking of the web target).
/// </summary>
internal static class JsRuntimeLibrary
{
    private sealed record Chunk(string Name, string[] Needs, string Code);

    private static readonly Lazy<IReadOnlyList<Chunk>> CHUNKS = new(Parse);

    /// <summary>The chunk names the library defines, for tests.</summary>
    public static IEnumerable<string> Names => CHUNKS.Value.Select(chunk => chunk.Name);

    /// <summary>The code of the chunks named in <paramref name="used"/> and of everything they need, in library order.</summary>
    public static string Link(IEnumerable<string> used)
    {
        Dictionary<string, Chunk> byName = CHUNKS.Value.ToDictionary(chunk => chunk.Name, StringComparer.Ordinal);
        HashSet<string> keep = new(StringComparer.Ordinal);
        Stack<string> pending = new(used);
        while (pending.TryPop(out string? name))
        {
            if (!byName.TryGetValue(name, out Chunk? chunk))
                throw new InvalidOperationException($"The web runtime has no chunk '{name}'.");
            if (!keep.Add(name))
                continue;
            foreach (string need in chunk.Needs)
                pending.Push(need);
        }

        StringBuilder output = new();
        foreach (Chunk chunk in CHUNKS.Value)
        {
            if (keep.Contains(chunk.Name))
                output.Append(chunk.Code);
        }
        return output.ToString();
    }

    private static IReadOnlyList<Chunk> Parse()
    {
        string text = Resource("Froglet.Js.Web.froglet-lib.js");
        List<Chunk> chunks = [];
        string? name = null;
        string[] needs = [];
        StringBuilder code = new();
        foreach (string line in text.Split('\n'))
        {
            if (line.StartsWith("//# ", StringComparison.Ordinal))
            {
                if (name is not null)
                    chunks.Add(new Chunk(name, needs, code.ToString()));
                string[] words = line[4..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                name = words[0];
                needs = words[1..];
                code.Clear();
            }
            else if (!line.StartsWith("//", StringComparison.Ordinal) && line.Length > 0 && name is not null)
            {
                code.Append(line).Append('\n');
            }
        }
        if (name is not null)
            chunks.Add(new Chunk(name, needs, code.ToString()));
        return chunks;
    }

    internal static string Resource(string name)
    {
        using Stream stream = typeof(JsRuntimeLibrary).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The resource '{name}' is missing from Froglet.Js.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }
}
