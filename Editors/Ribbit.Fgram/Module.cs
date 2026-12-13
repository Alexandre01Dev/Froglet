using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.StandardLibrary;

public static partial class Program
{
    // Use the same templates that the VM and web conformance tests build.
    private static string Template(string name)
    {
        using var reader = new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("Templates/" + name)!);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    [JSExport]
    public static string Module(string model, string system, string component, bool export)
    {
        Dictionary<string, string> words = new()
        {
            ["model"] = model, ["system"] = system, ["component"] = component
        };
        if (words.Values.Any(word => !Regex.IsMatch(word, @"\A[a-zA-Z_][a-zA-Z0-9_]{0,47}\z")) ||
            words.Values.Distinct().Count() != words.Count)
            return JsonSerializer.Serialize(new { problem = "keywords" });

        var package = JsonNode.Parse(Template("froglet-package.json"))!;
        foreach (var syntax in package["features"]![0]!["syntaxes"]!.AsArray())
            syntax!["pattern"]![0]!["text"] = words[syntax["id"]!.GetValue<string>()];
        string Rewrite(string file) => Regex.Replace(Template(file),
            @"(?m)^([ \t]*)(model|system|component)\b", m => m.Groups[1].Value + words[m.Groups[2].Value]);
        Dictionary<string, string> files = new()
        {
            ["main.flet"] = Rewrite("main.flet"),
            ["web/app.fletx"] = Rewrite("app.fletx"),
            ["project.pad"] = Template("project.pad"),
            ["froglet-package.json"] = package.ToJsonString(new() { WriteIndented = true }) + "\n"
        };

        // This directory is private to the worker's in-memory filesystem. No user programs run here.
        string folder = Directory.CreateTempSubdirectory("ribbit-").FullName;
        try
        {
            foreach (string file in new[] { "project.pad", "froglet-package.json", "main.flet" })
                File.WriteAllText(Path.Combine(folder, file), files[file]);
            var host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
            var result = FletCompilation.Create(files["main.flet"], Path.Combine(folder, "main.flet")).Compile(host);
            if (!result.IsSuccess)
                return JsonSerializer.Serialize(new { files, problem = result.Diagnostics.First().ToString() });
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
        if (!export)
            return JsonSerializer.Serialize(new { files });
        files["README.md"] = "# Froglet declarations\n\n    frog run main.flet\n    frog build --target web web -o dist\n";
        return Draft.Zip(files);
    }
}
