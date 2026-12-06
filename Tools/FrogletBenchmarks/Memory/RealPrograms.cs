namespace FrogletBenchmarks.Memory;

/// <summary>
/// Whole programs for the allocation table, beside the suite's kernels: code written to do a job rather than to
/// exercise one construct. Each reads the global <c>iterationCount</c> the benchmark prepends.
/// </summary>
internal static class RealPrograms
{
    public static IEnumerable<(string Name, string Source, int Iterations)> All(double scale)
    {
        int Scaled(int count) => Math.Max(1, (int)(count * scale));

        if (FindRepository() is { } repository)
        {
            // The package's own source, its exports made plain functions so it is one module with its driver.
            string lz4 = File.ReadAllText(Path.Combine(repository, "Packages", "lz4_block", "lz4_block.flet"))
                .Replace("export fun ", "fun ", StringComparison.Ordinal);
            yield return ("lz4 (package)", lz4 + Environment.NewLine + Lz4Driver, Scaled(64));
        }
        yield return ("word count", WordCount, Scaled(20_000));
        yield return ("inventory", Inventory, Scaled(20_000));
    }

    private static string? FindRepository()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                return directory.FullName;
        }
        return null;
    }

    // Compresses and decompresses text-like bytes: 16 kB per round, mostly repetitive with a varying tail.
    private const string Lz4Driver = """
        fun sample(round: Int): List<UInt8> {
            List<UInt8> bytes = List<UInt8>();
            Int state = round + 1;
            for (i in 0..16384) {
                state = (state * 1103515245 + 12345) % 2147483648;
                Int pick = (state / 65536) % 16;
                UInt8 value = 97 + (i / 7 + pick / 12) % 26;
                bytes.add(value);
            }
            return bytes;
        }

        fun run(rounds: Int): Int {
            Int total = 0;
            for (round in 0..rounds) {
                List<UInt8> source = sample(round);
                List<UInt8> packed = compress(source);
                List<UInt8> output = List<UInt8>();
                Int code = decompress(packed, 0, packed.length, source.length, output);
                total += packed.length + output.length + code;
            }
            return total;
        }

        Int checksum = run(iterationCount);
        """;

    // Splits generated lines into words, counts them in a Map and keeps the longest words.
    private const string WordCount = """
        fun word(seed: Int): String {
            List<String> syllables = ["fro", "g", "let", "ta", "d", "pole", "lily", "pad", "ri", "bbit"];
            String text = "";
            Int state = seed;
            for (i in 0..3) {
                text = text + syllables[state % 10];
                state = state / 10 + seed % 7;
            }
            return text;
        }

        fun run(lines: Int): Int {
            Map<String, Int> counts = {};
            List<String> longest = List<String>();
            for (line in 0..lines) {
                for (k in 0..4) {
                    String w = word(line * (k * 2 + 1) + k);
                    if (counts.containsKey(w)) {
                        counts[w] = counts[w] + 1;
                    } else {
                        counts[w] = 1;
                    }
                    if (w.length > 9) {
                        longest.add(w.toUpper());
                    }
                }
            }
            return counts.length * 1000 + longest.length;
        }

        Int checksum = run(iterationCount);
        """;

    // Records in lists, an Optional lookup, a closure-driven filter and a Result per order.
    private const string Inventory = """
        record Item { id: Int, name: String, price: Float, stock: Int }

        fun find(items: List<Item>, id: Int): Item? {
            for (item in items) {
                if (item.id == id) {
                    return item;
                }
            }
            return null;
        }

        fun keep(items: List<Item>, test: fun(Item): Bool): List<Item> {
            List<Item> kept = List<Item>();
            for (item in items) {
                if (test(item)) {
                    kept.add(item);
                }
            }
            return kept;
        }

        fun order(items: List<Item>, id: Int, quantity: Int): Result<Float, Error> {
            Item? item = find(items, id);
            if (item == null) {
                return Err(Error("Missing", "no item " + str(id)));
            }
            if (item.stock < quantity) {
                return Err(Error("Stock", "not enough " + item.name));
            }
            return Ok(item.price * Float(quantity));
        }

        fun run(orders: Int): Int {
            List<Item> items = List<Item>();
            for (i in 0..64) {
                items.add(Item(id: i, name: "item" + str(i), price: Float(i) * 1.25, stock: i % 9));
            }
            Float revenue = 0.0;
            Int failures = 0;
            for (n in 0..orders) {
                Int wanted = n % 70;
                Result<Float, Error> outcome = order(items, wanted, n % 5);
                match (outcome) {
                    Ok(amount) => { revenue = revenue + amount; },
                    Err(error) => { failures += 1; }
                }
                if (n % 100 == 0) {
                    Int threshold = n % 9;
                    List<Item> cheap = keep(items, fun(candidate: Item): Bool => candidate.stock > threshold);
                    failures += cheap.length;
                }
            }
            return Int(revenue) + failures;
        }

        Int checksum = run(iterationCount);
        """;
}
