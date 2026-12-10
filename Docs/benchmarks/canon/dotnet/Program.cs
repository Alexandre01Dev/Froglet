// The .NET reference of the Canon benchmarks: the same cases, data and checks as ../flet, one case per process
// (`CanonBench <case> [workdir]`), printing `RESULT name check t1 … t5` (ms) after one warmup run.
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

string name = args.Length > 0 ? args[0] : throw new ArgumentException("usage: CanonBench <case> [workdir]");
string work = args.Length > 1 ? args[1] : "work";

switch (name)
{
    case "json100k":
    {
        JsonArray doc = [];
        for (int i = 0; i < 100000; i++)
            doc.Add(new JsonObject { ["id"] = i, ["name"] = "frog " + i, ["score"] = i * 7 % 1000, ["ok"] = i % 3 == 0 });
        Bench(name, () =>
        {
            string text = doc.ToJsonString();
            JsonNode? back = JsonNode.Parse(text);
            return back is JsonArray array && array.Count == 100000 ? text.Length : -2;
        });
        break;
    }
    case "csv100k":
    {
        StringBuilder lines = new();
        for (int i = 0; i < 100000; i++)
            lines.Append(i).Append(",frog ").Append(i).Append(',').Append(i * 7 % 1000).Append(',').Append(i % 10 == 0 ? "ten" : "plain").Append('\n');
        string text = lines.ToString();
        Bench(name, () =>
        {
            // A simple split: the data has no quoted field.
            List<string[]> rows = [];
            foreach (string line in text.Split('\n'))
            {
                if (line.Length > 0)
                    rows.Add(line.Split(','));
            }
            long total = 0;
            foreach (string[] row in rows)
                foreach (string field in row)
                    total += field.Length;
            return rows.Count == 100000 ? total : -2;
        });
        break;
    }
    case "gzip10mb":
    {
        byte[] data = Encoding.UTF8.GetBytes(Words(1450000, " "));
        Bench(name, () =>
        {
            MemoryStream packed = new();
            using (GZipStream gz = new(packed, new ZLibCompressionOptions { CompressionLevel = 6 }, leaveOpen: true))
                gz.Write(data);
            packed.Position = 0;
            MemoryStream back = new();
            using (GZipStream gz = new(packed, CompressionMode.Decompress))
                gz.CopyTo(back);
            return back.Length;
        });
        break;
    }
    case "sha256_100mb":
    {
        byte[] data = HundredMegabytes();
        Bench(name, () =>
        {
            byte[] d = SHA256.HashData(data);
            return ((d[0] * 256L + d[1]) * 256 + d[2]) * 256 + d[3];
        });
        break;
    }
    case "aesgcm_100mb":
    {
        byte[] data = HundredMegabytes();
        byte[] key = Encoding.ASCII.GetBytes(new string('k', 32));
        byte[] nonce = Encoding.ASCII.GetBytes(new string('n', 12));
        Bench(name, () =>
        {
            using AesGcm aes = new(key, 16);
            byte[] sealedText = new byte[data.Length];
            byte[] tag = new byte[16];
            aes.Encrypt(nonce, data, sealedText, tag);
            byte[] back = new byte[sealedText.Length];
            aes.Decrypt(nonce, sealedText, tag, back);
            return back.Length;
        });
        break;
    }
    case "files1000":
    {
        string folder = Path.Combine(work, "files");
        Directory.CreateDirectory(folder);
        string body = string.Concat(Enumerable.Repeat("ribbit ", 146));
        Bench(name, () =>
        {
            for (int i = 0; i < 1000; i++)
                File.WriteAllText(Path.Combine(folder, "f" + i + ".txt"), body);
            long total = 0;
            for (int i = 0; i < 1000; i++)
                total += File.ReadAllText(Path.Combine(folder, "f" + i + ".txt")).Length;
            for (int i = 0; i < 1000; i++)
                File.Delete(Path.Combine(folder, "f" + i + ".txt"));
            return total;
        });
        break;
    }
    case "regex10mb":
    {
        string text = Words(1450000, " ");
        Regex simple = new("w9[0-9][0-9][0-9][0-9] ", RegexOptions.CultureInvariant);
        Bench(name, () => simple.Matches(text).Count);
        break;
    }
    case "regex10mb_compiled":
    {
        string text = Words(1450000, " ");
        Regex simple = new("w9[0-9][0-9][0-9][0-9] ", RegexOptions.CultureInvariant | RegexOptions.Compiled);
        Bench(name, () => simple.Matches(text).Count);
        break;
    }
    case "decimal":
    {
        BenchText(name, () =>
        {
            decimal total = 0m, step = 1.23456789m, rate = 1.0001m;
            for (int i = 0; i < 100000; i++)
                total = Math.Round(total * rate + step, 10, MidpointRounding.ToEven);
            for (int i = 0; i < 1000; i++)
                total = Math.Round(total / 7m, 10, MidpointRounding.ToEven) + step;
            return total.ToString("F10", CultureInfo.InvariantCulture);
        });
        break;
    }
    default:
        Console.Error.WriteLine("unknown case " + name);
        return 3;
}
return 0;

static void Bench(string name, Func<long> kernel) => BenchText(name, () => kernel().ToString(CultureInfo.InvariantCulture));

static void BenchText(string name, Func<string> kernel)
{
    string check = kernel();
    StringBuilder line = new();
    for (int r = 0; r < 5; r++)
    {
        long start = Stopwatch.GetTimestamp();
        check = kernel();
        line.Append(' ').Append(Stopwatch.GetElapsedTime(start).TotalMilliseconds.ToString("R", CultureInfo.InvariantCulture));
    }
    Console.WriteLine("RESULT " + name + " " + check + line);
}

// The same pseudo-random words in every language: an LCG, "w" + a number below 100000.
static string Words(int count, string separator)
{
    List<string> output = new(count);
    long seed = 12345;
    for (int i = 0; i < count; i++)
    {
        seed = (seed * 1103515245 + 12345) % 2147483648;
        output.Add("w" + (seed % 100000).ToString(CultureInfo.InvariantCulture));
    }
    return string.Join(separator, output);
}

// 100 MiB of "0123456789abcdef".
static byte[] HundredMegabytes()
{
    byte[] data = new byte[104857600];
    byte[] pattern = Encoding.ASCII.GetBytes("0123456789abcdef");
    for (int i = 0; i < data.Length; i += 16)
        pattern.CopyTo(data, i);
    return data;
}
