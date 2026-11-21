using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.Tests;

/// <summary>
/// The Froglet side of Tools/ForyInterop/interop.sh. It does nothing unless the script sets FORY_INTEROP_DIR:
/// the official library (pyfory) must be installed first, which is the user's download to approve. Then it
/// decodes every message pyfory wrote, on the VM and on typed IL, and writes Froglet's own for pyfory to read.
/// </summary>
public sealed class ForyInteropTests(ITestOutputHelper output)
{
    private const string Declarations = """
        record Point { x: Float, y: Float, label: String }
        enum Color { Red, Green, Blue }
        """;

    private const string Named = """
        fory.register<Point>("demo", "Point");
        fory.register<Color>("demo", "Color");
        """;

    private const string Numbered = """
        fory.registerId<Point>(100);
        """;

    // case -> (Froglet type, expected decoded display, Froglet expression to send back)
    private static readonly (string Case, string Type, string Expected, string Value, bool ById)[] Cases =
    [
        ("int", "Int", "Ok(300)", "300", false),
        ("negative", "Int", "Ok(-9000000000)", "-9000000000", false),
        ("string", "String", "Ok(grenouille 🐸 é)", "\"grenouille 🐸 é\"", false),
        ("float", "Float", "Ok(1.5)", "1.5", false),
        ("bool", "Bool", "Ok(true)", "true", false),
        ("list_of_strings", "List<String>", "Ok([a, bc, ])", "words", false),
        ("map_of_ints", "Map<String, Int>", "Ok({a: 1, b: 2})", "counts", false),
        ("bytes", "List<UInt8>", "Ok([0, 1, 255])", "raw", false),
        ("point_named", "Point", "Ok(Point(1.5, -2, frog))", "Point(x: 1.5, y: -2.0, label: \"frog\")", false),
        ("color", "Color", "Ok(Blue)", "Color.Blue", false),
        ("point_by_id", "Point", "Ok(Point(0.25, 8, id))", "Point(x: 0.25, y: 8.0, label: \"id\")", true)
    ];

    private const string Values = """
        List<String> words = ["a", "bc", ""];
        Map<String, Int> counts = { a: 1, b: 2 };
        List<UInt8> raw = [0, 1, 255];
        """;

    [Fact]
    public void PythonMessages_DecodeInFroglet_AndFrogletMessages_AreWrittenForPython()
    {
        string? directory = Environment.GetEnvironmentVariable("FORY_INTEROP_DIR");
        if (string.IsNullOrEmpty(directory))
            return; // Only Tools/ForyInterop/interop.sh runs this, once pyfory is installed.

        int failures = 0;
        foreach (bool byId in new[] { false, true })
        {
            StringBuilder source = new(Declarations + "\n" + (byId ? Numbered : Named) + "\n");
            List<(string Case, string Expected)> expected = [];
            foreach (var entry in Cases.Where(entry => entry.ById == byId))
            {
                string path = Path.Combine(directory, "python", entry.Case + ".bin");
                if (!File.Exists(path))
                {
                    output.WriteLine($"FAIL python/{entry.Case}.bin was not written");
                    failures++;
                    continue;
                }
                byte[] bytes = File.ReadAllBytes(path);
                source.AppendLine($"List<UInt8> in_{entry.Case} = [{string.Join(", ", bytes)}];");
                source.AppendLine($"print(\"{entry.Case}\", fory.decode<{entry.Type}>(in_{entry.Case}));");
                expected.Add((entry.Case, entry.Expected));
            }

            foreach (string tier in new[] { "VM", "IL" })
            {
                string text = tier == "VM" ? ForyTestRunner.RunVm(source.ToString()) : ForyTestRunner.RunIl(source.ToString());
                IReadOnlyList<string> lines = ForyTestRunner.Lines(text);
                for (int index = 0; index < expected.Count; index++)
                {
                    string line = index < lines.Count ? lines[index] : "(nothing)";
                    bool ok = line == $"{expected[index].Case} {expected[index].Expected}";
                    failures += ok ? 0 : 1;
                    output.WriteLine($"{(ok ? "PASS" : "FAIL")} {tier} python/{expected[index].Case}.bin -> {line}");
                }
            }

            StringBuilder writer = new(Declarations + "\n" + (byId ? Numbered : Named) + "\n" + Values + "\n");
            foreach (var entry in Cases.Where(entry => entry.ById == byId))
            {
                writer.AppendLine($"{entry.Type} out_{entry.Case} = {entry.Value};");
                writer.AppendLine($"print(\"{entry.Case}\", fory.encode(out_{entry.Case}));");
            }
            if (!byId)
            {
                writer.AppendLine("fory.headerStyle(\"guide\");");
                writer.AppendLine("print(\"int@guide\", fory.encode(300));");
            }
            Directory.CreateDirectory(Path.Combine(directory, "froglet"));
            foreach (string line in ForyTestRunner.Lines(ForyTestRunner.RunBoth(writer.ToString())))
            {
                int space = line.IndexOf(' ');
                byte[] bytes = line[(space + 2)..^1].Split(", ").Select(byte.Parse).ToArray();
                File.WriteAllBytes(Path.Combine(directory, "froglet", line[..space] + ".bin"), bytes);
                output.WriteLine($"wrote froglet/{line[..space]}.bin  {Convert.ToHexString(bytes).ToLowerInvariant()}");
            }
        }

        if (failures == 0)
            File.WriteAllText(Path.Combine(directory, "froglet.ok"), "ok");
        Assert.Equal(0, failures);
    }
}
