using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Froglet.Packages;
using Froglet.Registry.Security;
using Froglet.Registry.Store;

namespace Froglet.Registry.Docs;

/// <summary>
/// The documentation of one published version (docs.rs's role), built by a background job (DESIGN-FROGPKG.md F12):
/// the model is read from the archive by the parser (<see cref="FrogDocModel"/>: nothing compiled, nothing run), then
/// frog-docs renders it when <see cref="RegistryOptions.DocsCommand"/> names it, else the registry's own pages do.
/// Either way the AI mode is there: <c>api.json</c> (the model), <c>index.md</c> and <c>llms.txt</c>.
/// </summary>
public sealed class DocBuilder(RegistryService registry)
{
    /// <summary>Bounds on what frog-docs may hand back: past them the docs fail, nothing is half stored.</summary>
    public const int MaxFiles = 2000;
    public const long MaxBytes = 50L * 1024 * 1024;
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".mjs"] = "text/javascript; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".md"] = "text/markdown; charset=utf-8",
        [".txt"] = "text/plain; charset=utf-8",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".avif"] = "image/avif",
        [".woff2"] = "font/woff2",
    };

    /// <summary>The registry's own files in a version's docs, which frog-docs may not write and readers may not fetch.</summary>
    public static bool IsReserved(string path) => path is "_files.json" or "_body.html";

    /// <summary>The content type a docs file is served with, or null when such files are not served at all.</summary>
    public static string? ContentTypeOf(string path) => ContentTypes.GetValueOrDefault(Path.GetExtension(path));

    /// <summary>Builds and stores the docs of <paramref name="name"/> <paramref name="version"/>.</summary>
    public async Task BuildAsync(string name, string version, CancellationToken cancellation = default)
    {
        VersionRecord record = await registry.Repository.VersionAsync(name, version, cancellation).ConfigureAwait(false) ??
            throw new InvalidOperationException($"{name} {version} is not in the store.");
        byte[] archive = await registry.Blobs.GetAsync(RegistryService.ArchiveKey(record.Entry.Integrity), cancellation).ConfigureAwait(false) ??
            throw new InvalidOperationException($"The archive of {name} {version} is missing from the blob store.");
        FrogDocModel model = FrogDocModel.FromArchive(archive);
        byte[] modelJson = model.ToJson();
        string basePath = $"/docs/{name}/{version}/";

        Dictionary<string, (byte[] Bytes, string Type)> files = new(StringComparer.Ordinal)
        {
            ["api.json"] = (modelJson, "application/json; charset=utf-8"),
            ["index.md"] = (Encoding.UTF8.GetBytes(Markdown(model)), "text/markdown; charset=utf-8"),
            ["llms.txt"] = (Encoding.UTF8.GetBytes(LlmsTxt.ForVersion(model, registry.Options.PublicUrl)), "text/plain; charset=utf-8"),
            ["_body.html"] = (Encoding.UTF8.GetBytes(Body(model).ToString()), "text/html; charset=utf-8"),
        };
        if (registry.Options.DocsCommand is { } command)
        {
            // frog-docs' own api.json, index.md and llms.txt are richer than the built-in ones: its files win.
            foreach ((string path, (byte[] bytes, string type)) in await RunFrogDocsAsync(command, modelJson, archive, name, version,
                         basePath, cancellation).ConfigureAwait(false))
                files[path] = (bytes, type);
        }
        foreach ((string path, (byte[] bytes, string type)) in files)
            await registry.Blobs.PutAsync(BlobKeys.Doc(name, version, path), bytes, type, BlobCache.Immutable, cancellation).ConfigureAwait(false);
        string manifest = JsonSerializer.Serialize(files.Keys.Order(StringComparer.Ordinal).ToArray());
        await registry.Blobs.PutAsync(BlobKeys.Doc(name, version, "_files.json"), Encoding.UTF8.GetBytes(manifest),
            "application/json; charset=utf-8", BlobCache.Immutable, cancellation).ConfigureAwait(false);
        await registry.Repository.SetDocStatusAsync(name, version, registry.Options.DocsCommand is null ? "built-in" : "frog-docs", cancellation)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Runs frog-docs on the model: no shell, a private temporary folder as working and home directory, an
    /// environment reduced to PATH, a time limit after which the process tree is killed, and the output bounded and
    /// filtered (known extensions, valid key names, no links followed).
    /// </summary>
    /// <remarks>
    /// The command's words may use <c>{model}</c> (the model JSON), <c>{root}</c> (the package unpacked by the same
    /// hostile-archive extraction as frog install), <c>{out}</c> (an empty folder), <c>{version}</c>, <c>{name}</c> and
    /// <c>{base}</c> (the URL path the docs are served under). frog-docs writes a version under
    /// <c>{out}/{version}/</c>; that folder is what is kept. The expected command is
    /// <c>frog-docs build --untrusted --root {root} --model {model} --out {out} --version-name {version}</c>.
    /// </remarks>
    internal static async Task<Dictionary<string, (byte[], string)>> RunFrogDocsAsync(string command, byte[] modelJson, byte[] archive,
        string name, string version, string basePath, CancellationToken cancellation)
    {
        string work = Path.Combine(Path.GetTempPath(), "frogpkg-docs-" + Guid.NewGuid().ToString("N"));
        string output = Path.Combine(work, "out");
        string root = Path.Combine(work, "package");
        Directory.CreateDirectory(output);
        try
        {
            string modelPath = Path.Combine(work, "model.json");
            await File.WriteAllBytesAsync(modelPath, modelJson, cancellation).ConfigureAwait(false);
            FrogArchive.ExtractTo(archive, root);
            string[] words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            ProcessStartInfo start = new(words[0])
            {
                WorkingDirectory = work,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string word in words.Skip(1))
                start.ArgumentList.Add(word.Replace("{model}", modelPath).Replace("{out}", output).Replace("{base}", basePath)
                    .Replace("{root}", root).Replace("{version}", version).Replace("{name}", name));
            string? path = Environment.GetEnvironmentVariable("PATH");
            start.Environment.Clear();
            start.Environment["PATH"] = path;
            start.Environment["HOME"] = work;
            using Process process = Process.Start(start) ?? throw new InvalidOperationException("frog-docs did not start.");
            Task<string> errors = process.StandardError.ReadToEndAsync(cancellation);
            Task<string> _ = process.StandardOutput.ReadToEndAsync(cancellation);
            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            limit.CancelAfter(Timeout);
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException($"frog-docs took more than {Timeout.TotalSeconds:0} s.");
            }
            if (process.ExitCode != 0)
            {
                string text = await errors.ConfigureAwait(false);
                throw new InvalidOperationException($"frog-docs failed ({process.ExitCode}): {(text.Length > 500 ? text[..500] : text)}");
            }
            string versioned = Path.Combine(output, version);
            return Collect(Directory.Exists(versioned) ? versioned : output);
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A temporary folder left behind is not worth failing the docs for.
            }
        }
    }

    private static Dictionary<string, (byte[], string)> Collect(string output)
    {
        Dictionary<string, (byte[], string)> files = new(StringComparer.Ordinal);
        long total = 0;
        Walk(output, "");
        return files;

        void Walk(string directory, string prefix)
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
            {
                FileAttributes attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    continue; // never follow a link out of the output folder
                string relative = prefix + Path.GetFileName(entry);
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    Walk(entry, relative + "/");
                    continue;
                }
                if (ContentTypeOf(relative) is not { } type || !BlobKeys.IsValid(relative) || IsReserved(relative))
                    continue;
                long length = new FileInfo(entry).Length;
                total += length;
                if (files.Count >= MaxFiles || total > MaxBytes)
                    throw new InvalidOperationException("frog-docs produced more than the registry keeps for one version.");
                files[relative] = (File.ReadAllBytes(entry), type);
            }
        }
    }

    /// <summary>The model as one Markdown page: what <c>index.md</c> serves and what an AI reads.</summary>
    public static string Markdown(FrogDocModel model)
    {
        StringBuilder text = new();
        text.Append("# ").Append(model.Name).Append(' ').Append(model.Version).Append("\n\n");
        if (model.Description is not null)
            text.Append("> ").Append(OneLine(model.Description)).Append("\n\n");
        text.Append("Install: `frog add ").Append(model.Name).Append("@").Append(model.Version).Append("`\n\n");
        foreach (FrogDocModule module in model.Modules)
        {
            text.Append("## Module `").Append(module.Name).Append("`\n\n");
            if (module.Doc is not null)
                text.Append(module.Doc).Append("\n\n");
            foreach (FrogDocItem item in module.Items.Where(item => item.Exported))
                AppendItem(text, item, "###");
        }
        return text.ToString();
    }

    private static void AppendItem(StringBuilder text, FrogDocItem item, string heading)
    {
        text.Append(heading).Append(' ').Append(item.Kind).Append(" `").Append(item.Name).Append("`\n\n");
        text.Append("```froglet\n").Append(item.Signature).Append("\n```\n\n");
        if (item.Doc is not null)
            text.Append(item.Doc).Append("\n\n");
        foreach (FrogDocItem member in item.Members)
            AppendItem(text, member, heading + "#");
    }

    /// <summary>The registry's own page body for the docs (used when frog-docs is not configured).</summary>
    public static Html Body(FrogDocModel model)
    {
        List<Html> parts = [Html.Of($"<h1>{model.Name} <span class=\"muted\">{model.Version}</span></h1>")];
        if (model.Description is not null)
            parts.Add(Html.Of($"<p class=\"lead\">{model.Description}</p>"));
        parts.Add(Html.Of($"<nav class=\"toc\"><h2>Modules</h2><ul>{Html.Join(model.Modules.Select(module =>
            Html.Of($"<li><a href=\"#mod-{module.Name}\"><code>{module.Name}</code></a></li>")))}</ul></nav>"));
        foreach (FrogDocModule module in model.Modules)
        {
            parts.Add(Html.Of($"<section class=\"module\" id=\"mod-{module.Name}\"><h2>Module <code>{module.Name}</code></h2>"));
            if (module.Doc is not null)
                parts.Add(SafeMarkdown.Render(module.Doc));
            foreach (FrogDocItem item in module.Items.Where(item => item.Exported))
                parts.Add(ItemHtml(module.Name, item));
            if (!module.Items.Any(item => item.Exported))
                parts.Add(Html.Raw("<p class=\"muted\">This module exports nothing.</p>"));
            parts.Add(Html.Raw("</section>"));
        }
        return Html.Join(parts);
    }

    private static Html ItemHtml(string module, FrogDocItem item) =>
        Html.Of($"<article class=\"item\" id=\"{module}.{item.Name}\"><h3><span class=\"kind\">{item.Kind}</span> {item.Name}</h3>" +
                $"<pre class=\"signature\"><code>{item.Signature}</code></pre>{SafeMarkdown.Render(item.Doc)}" +
                $"{Html.Join(item.Members.Select(member => ItemHtml(module + "." + item.Name, member)))}</article>");

    internal static string OneLine(string text) => string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>
/// <c>llms.txt</c> (llmstxt.org): a short Markdown index an AI reads first. One per version, one per package, one for
/// the registry, each bounded so it stays small at any scale.
/// </summary>
public static class LlmsTxt
{
    public const int MaxPackagesListed = 1000;

    private static string Url(Uri? publicUrl, string path) => publicUrl is null ? path : new Uri(publicUrl, path).AbsoluteUri;

    public static string ForVersion(FrogDocModel model, Uri? publicUrl)
    {
        StringBuilder text = new();
        text.Append("# ").Append(model.Name).Append(' ').Append(model.Version).Append('\n');
        if (model.Description is not null)
            text.Append("\n> ").Append(DocBuilder.OneLine(model.Description)).Append('\n');
        text.Append("\nA Froglet library. Install it with `frog add ").Append(model.Name).Append("`.\n\n## Docs\n\n");
        text.Append("- [API reference](").Append(Url(publicUrl, $"/docs/{model.Name}/{model.Version}/index.md"))
            .Append("): every exported module, function and type, with signatures\n");
        text.Append("- [Model (JSON)](").Append(Url(publicUrl, $"/docs/{model.Name}/{model.Version}/api.json")).Append("): the same, machine-readable\n");
        text.Append("- [Package page](").Append(Url(publicUrl, $"/packages/{model.Name}/{model.Version}")).Append(")\n");
        return text.ToString();
    }

    public static string ForPackage(string name, string? description, IReadOnlyList<VersionRecord> versions, Uri? publicUrl)
    {
        StringBuilder text = new();
        text.Append("# ").Append(name).Append('\n');
        if (description is not null)
            text.Append("\n> ").Append(DocBuilder.OneLine(description)).Append('\n');
        text.Append("\nA Froglet library on frogpkg. Install it with `frog add ").Append(name).Append("`.\n\n## Versions\n\n");
        foreach (VersionRecord version in versions.AsEnumerable().Reverse().Take(50))
        {
            text.Append("- [").Append(version.Version).Append("](").Append(Url(publicUrl, $"/docs/{name}/{version.Version}/index.md")).Append(')');
            if (version.Yanked)
                text.Append(": yanked, do not use");
            text.Append('\n');
        }
        return text.ToString();
    }

    public static string ForRegistry(IReadOnlyList<PackageSummary> popular, long total, Uri? publicUrl)
    {
        StringBuilder text = new();
        text.Append("# frogpkg\n\n> The package registry of Froglet: libraries installed with `frog add <name>`.\n\n");
        text.Append("## How to use it\n\n");
        text.Append("- [Search API](").Append(Url(publicUrl, "/api/v2/search?q=")).Append("): JSON, by name, keyword or description\n");
        text.Append("- Each package has `/docs/<name>/llms.txt`, and each version `/docs/<name>/<version>/index.md`\n\n");
        text.Append("## Most used packages (").Append(Math.Min(popular.Count, MaxPackagesListed)).Append(" of ").Append(total).Append(")\n\n");
        foreach (PackageSummary package in popular.Take(MaxPackagesListed))
        {
            text.Append("- [").Append(package.Name).Append("](").Append(Url(publicUrl, $"/docs/{package.Name}/llms.txt")).Append(')');
            if (package.Description is not null)
                text.Append(": ").Append(DocBuilder.OneLine(package.Description));
            text.Append('\n');
        }
        return text.ToString();
    }
}
