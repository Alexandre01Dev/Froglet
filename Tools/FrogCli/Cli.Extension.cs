using System.Text;
using System.Text.Json;
using Froglet.Packages;
using Froglet.Packages.Projects;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── frog extension ─────────────────────────────

    private async Task<int> Extension()
    {
        string? verb = _args.Positionals.FirstOrDefault();
        string[] rest = _args.Positionals.Skip(1).ToArray();
        return verb switch
        {
            null or "list" or "ls" => ExtensionList(),
            "search" => await ExtensionSearch(rest),
            "inspect" => await ExtensionInspect(rest),
            "pack" => ExtensionPack(rest),
            "install" or "add" or "i" => await ExtensionInstall(rest),
            "update" or "up" => await ExtensionUpdate(rest),
            "enable" => ExtensionToggle(rest, enable: true),
            "disable" => ExtensionToggle(rest, enable: false),
            "remove" or "rm" or "uninstall" => ExtensionRemove(rest),
            _ => throw new CliUsageException(
                $"unknown verb '{verb}': frog extension list | search | pack | install | update | enable | disable | remove [--json].")
        };
    }

    private int ExtensionList()
    {
        IReadOnlyList<FrogExtensionEntry> entries = FrogExtensions.LoadAll(out IReadOnlyList<string> storeWarnings);
        if (_args.Flag("json"))
        {
            _out.Line(FormatJson(writer =>
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", FrogProjectJson.Version);
                writer.WriteStartArray("warnings");
                foreach (string warning in storeWarnings)
                    writer.WriteStringValue(warning);
                writer.WriteEndArray();
                writer.WriteStartArray("extensions");
                foreach (FrogExtensionEntry entry in entries)
                    WriteExtensionEntry(writer, entry);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }));
            return 0;
        }

        foreach (string warning in storeWarnings)
            Warn(warning);

        if (entries.Count == 0)
        {
            _out.Line("No extensions installed.");
            _out.Line(_out.Dim("  Search or install one: ") + Code("frog extension search") + _out.Dim(" · ") + Code("frog extension install <file.frogpkg|package>"));
            return 0;
        }

        foreach (FrogExtensionEntry entry in entries)
        {
            FrogExtensionRecord record = entry.Record;
            string status = !entry.Usable
                ? _out.Red("broken")
                : record.Enabled ? _out.Green("enabled") : _out.Dim("disabled");
            _out.Line($"  {_out.Bold(record.Id)}  {record.Version}  [{status}]  {record.Name}  {_out.Dim("by " + record.Publisher)}");
            if (record.Description.Length > 0)
                _out.Line("    " + _out.Dim(record.Description));
            if (entry.Manifest is { } manifest)
            {
                _out.Line("    " + _out.Dim(
                    $"{manifest.Templates.Count} template(s), {manifest.Examples.Count} example(s), " +
                    $"{manifest.StoredFields.Count()} setting(s), {manifest.IdeDetectors.Count} IDE detector(s)" +
                    (manifest.Generator is not null ? ", generator" : "")));
            }
            foreach (string warning in entry.Warnings)
                Warn($"{record.Id}: {warning}");
        }
        return 0;
    }

    private async Task<int> ExtensionSearch(string[] rest)
    {
        string query = string.Join(' ', rest).Trim();
        using RegistryScope scope = new(OpenRegistry(null));
        IReadOnlyList<FrogSearchHit> hits;
        try
        {
            hits = await scope.Registry.SearchAsync(query);
        }
        catch (FrogPackageException) when (_args.Flag("json"))
        {
            hits = [];
        }

        IReadOnlyList<FrogSearchHit> shown = hits.Where(IsExtensionHit).ToList();
        HashSet<string> installed = FrogExtensions.LoadAll(out _).Select(entry => entry.Record.Id).ToHashSet(StringComparer.Ordinal);

        if (_args.Flag("json"))
        {
            _out.Line(FormatJson(writer =>
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", FrogProjectJson.Version);
                writer.WriteString("registry", scope.Registry.Location);
                writer.WriteStartArray("results");
                foreach (FrogSearchHit hit in shown)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", hit.Name);
                    writer.WriteString("version", hit.Version);
                    writer.WriteString("description", hit.Description ?? "");
                    string shortId = FletPackageNaming.ShortName(hit.Name);
                    writer.WriteBoolean("installed", installed.Contains(shortId) || installed.Contains(hit.Name));
                    writer.WriteStartArray("keywords");
                    foreach (string keyword in hit.Keywords ?? [])
                        writer.WriteStringValue(keyword);
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }));
            return 0;
        }

        if (shown.Count == 0)
        {
            _out.Line(query.Length == 0
                ? $"No extensions found in {DisplayRegistry(scope.Registry)}."
                : $"No extensions match '{query}' in {DisplayRegistry(scope.Registry)}.");
            return 0;
        }

        foreach (FrogSearchHit hit in shown)
        {
            _out.Line($"  {_out.Bold(_out.Green(hit.Name))}  {hit.Version}  {hit.Description ?? ""}");
        }
        return 0;
    }

    /// <summary><c>frog extension pack &lt;folder&gt; [--output file.frogpkg]</c>: checks the folder's frog-extension.json and packs it.</summary>
    private int ExtensionPack(string[] rest)
    {
        string folder = Path.GetFullPath(Single(rest, "frog extension pack <folder> [--output file.frogpkg]"));
        FrogExtensionManifest manifest = FrogExtensionManifest.Load(folder);
        byte[] archive = FrogArchive.Pack(folder);
        string output = Path.GetFullPath(_args.Value("output") ?? Path.Combine(Environment.CurrentDirectory, $"{manifest.Id}-{manifest.Version}.frogpkg"));
        File.WriteAllBytes(output, archive);
        if (_args.Flag("json"))
        {
            _out.Line(FormatJson(writer =>
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", FrogProjectJson.Version);
                writer.WriteString("id", manifest.Id);
                writer.WriteString("extensionVersion", manifest.Version);
                writer.WriteString("file", output);
                writer.WriteNumber("bytes", archive.Length);
                writer.WriteString("integrity", FrogArchive.Integrity(archive));
                writer.WriteEndObject();
            }));
            return 0;
        }
        Succeed($"Packed extension '{manifest.Id}' {manifest.Version}", [$"{DisplayPath(output)} ({FrogFormat.Bytes(archive.Length)})", $"Install it: frog install {DisplayPath(output)}"]);
        return 0;
    }

    private async Task<int> ExtensionInspect(string[] rest)
    {
        string source = Single(rest, "frog extension inspect <file.frogpkg | owner.name>");
        using RegistryScope? scope = FrogExtensions.IsLocalArchive(source) ? null : new RegistryScope(OpenRegistry(null));
        FrogExtensionInspection inspection = await FrogExtensions.InspectSourceAsync(source, scope?.Registry);
        try
        {
            if (_args.Flag("json"))
            {
                _out.Line(FormatJson(writer => WriteInspection(writer, inspection)));
                return 0;
            }
            PrintTrustSummary(inspection);
            return 0;
        }
        finally
        {
            FrogExtensions.CleanupInspection(inspection);
        }
    }

    private async Task<int> ExtensionInstall(string[] rest)
    {
        string source = Single(rest, "frog extension install <file.frogpkg | owner.name[@range]> [--yes] [--expect-integrity <sha256:…>]");
        using RegistryScope? scope = FrogExtensions.IsLocalArchive(source) ? null : new RegistryScope(OpenRegistry(null));
        string? expected = ExpectedIntegrity(registrySource: scope is not null);
        FrogExtensionInspection inspection = await FrogExtensions.InspectSourceAsync(source, scope?.Registry, expectedIntegrity: expected);
        try
        {
            if (!_args.Flag("yes"))
            {
                if (!CanAsk)
                {
                    throw new FrogPackageException(
                        $"Installing extension '{inspection.Manifest.Id}' requires trust confirmation.",
                        $"Review its contents with `frog extension inspect {source}` and pass `--yes` to confirm.");
                }
                PrintTrustSummary(inspection);
                Prompter ask = new(_out, Console.In);
                if (!ask.YesNo($"Trust and install '{inspection.Manifest.Name}' ({inspection.Manifest.Id} {inspection.Manifest.Version})?",
                        "Extensions can add templates, project settings, IDE detectors, and generator scripts.", @default: false))
                {
                    _out.Line("Cancelled.");
                    return FailureExitCode;
                }
            }

            FrogExtensionEntry installed = FrogExtensions.CommitInstall(inspection, trustGenerator: _args.Flag("trust-generator"));
            if (_args.Flag("json"))
            {
                _out.Line(FormatJson(writer =>
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("version", FrogProjectJson.Version);
                    writer.WritePropertyName("extension");
                    WriteExtensionEntry(writer, installed);
                    writer.WriteEndObject();
                }));
                return 0;
            }
            Succeed($"Installed extension '{installed.Record.Id}' {installed.Record.Version}",
            [
                $"{installed.Record.Name} by {installed.Record.Publisher}",
                .. installed.Warnings.Select(warning => "warning: " + warning)
            ]);
            return 0;
        }
        catch
        {
            FrogExtensions.CleanupInspection(inspection);
            throw;
        }
    }

    private static readonly System.Text.RegularExpressions.Regex IntegrityShape =
        new("^sha256:[0-9a-f]{64}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.NonBacktracking);

    /// <summary>
    /// <c>--expect-integrity</c>: the integrity <c>frog extension inspect --json</c> showed, which what is installed must
    /// have, so that what is installed is what was looked at. <c>--yes</c> on a registry package asks for it: a registry's
    /// answer can change between the looking and the installing.
    /// </summary>
    private string? ExpectedIntegrity(bool registrySource)
    {
        string? expected = _args.Value("expect-integrity");
        if (expected is not null && !IntegrityShape.IsMatch(expected))
            throw new CliUsageException("--expect-integrity takes the integrity frog extension inspect --json shows: sha256: and 64 lower-case hex digits.");
        if (expected is null && registrySource && _args.Flag("yes"))
        {
            throw new CliUsageException("--yes on a registry package needs --expect-integrity <integrity>, " +
                                        "the one frog extension inspect <package>@<version> --json showed (or drop --yes and answer in a terminal).");
        }
        return expected;
    }

    private async Task<int> ExtensionUpdate(string[] rest)
    {
        if (_args.Flag("yes") && rest.Length != 1)
            throw new CliUsageException("--yes updates one extension, whose new version was inspected: frog extension update <id> --yes --expect-integrity <integrity>.");
        if (_args.Value("expect-integrity") is not null && rest.Length != 1)
            throw new CliUsageException("--expect-integrity is for one extension: frog extension update <id> --expect-integrity <integrity>.");
        if (_args.Flag("check") && rest.Length != 1)
            throw new CliUsageException("--check looks at one extension: frog extension update <id> --check [--json].");
        string? expectedIntegrity = ExpectedIntegrity(registrySource: !_args.Flag("check"));
        IReadOnlyList<FrogExtensionEntry> all = FrogExtensions.LoadAll(out _);
        List<FrogExtensionEntry> targets;
        if (rest.Length == 0)
        {
            targets = all.Where(entry => !string.IsNullOrEmpty(entry.Record.Registry)).ToList();
        }
        else
        {
            string id = Single(rest, "frog extension update [id] [--yes]");
            FrogExtensionEntry found = all.FirstOrDefault(entry => entry.Record.Id == id)
                ?? throw new FrogPackageException($"Extension '{id}' is not installed.");
            if (string.IsNullOrEmpty(found.Record.Registry))
                throw new FrogPackageException($"Extension '{id}' was installed from a local archive ({found.Record.Source}), not a registry.",
                    $"Reinstall from a newer .frogpkg file: frog extension install <file.frogpkg>");
            targets = [found];
        }

        List<FrogExtensionEntry> updated = [];
        foreach (FrogExtensionEntry entry in targets)
        {
            string packageSpec = entry.Record.Source.Contains('@', StringComparison.Ordinal)
                ? entry.Record.Source[..entry.Record.Source.IndexOf('@')]
                : entry.Record.Source;
            string location = _args.Value("registry") ?? entry.Record.Registry!;
            using RegistryScope scope = new(FrogRegistries.Open(location, null, Tokens, Warn));
            FrogExtensionInspection inspection = await FrogExtensions.InspectSourceAsync(packageSpec, scope.Registry, expectedIntegrity: expectedIntegrity);
            try
            {
                if (_args.Flag("check"))
                {
                    // What the update would bring, to be confirmed (and pinned with --expect-integrity) before it is made.
                    if (_args.Flag("json"))
                    {
                        bool current = inspection.Manifest.Version == entry.Record.Version && inspection.Integrity == entry.Record.Integrity;
                        _out.Line(FormatJson(writer => WriteInspection(writer, inspection, entry.Record.Version, current)));
                    }
                    else
                    {
                        PrintTrustSummary(inspection);
                    }
                    FrogExtensions.CleanupInspection(inspection);
                    return 0;
                }
                if (inspection.Manifest.Version == entry.Record.Version && inspection.Integrity == entry.Record.Integrity)
                {
                    FrogExtensions.CleanupInspection(inspection);
                    continue;
                }
                if (!_args.Flag("yes"))
                {
                    if (!CanAsk)
                    {
                        throw new FrogPackageException(
                            $"Updating extension '{inspection.Manifest.Id}' to {inspection.Manifest.Version} requires confirmation.",
                            "Pass `--yes` to confirm.");
                    }
                    PrintTrustSummary(inspection);
                    Prompter ask = new(_out, Console.In);
                    if (!ask.YesNo($"Trust and update '{inspection.Manifest.Id}' from {entry.Record.Version} to {inspection.Manifest.Version}?", "", @default: true))
                    {
                        FrogExtensions.CleanupInspection(inspection);
                        continue;
                    }
                }
                updated.Add(FrogExtensions.CommitInstall(inspection));
            }
            catch
            {
                FrogExtensions.CleanupInspection(inspection);
                throw;
            }
        }

        if (_args.Flag("json"))
        {
            _out.Line(FormatJson(writer =>
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", FrogProjectJson.Version);
                writer.WriteStartArray("updated");
                foreach (FrogExtensionEntry entry in updated)
                    WriteExtensionEntry(writer, entry);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }));
            return 0;
        }
        if (updated.Count == 0)
            _out.Line("All registry extensions are up to date.");
        else
            Succeed($"Updated {FrogFormat.Count(updated.Count, "extension", "extensions")}",
                updated.Select(entry => $"{entry.Record.Id} -> {entry.Record.Version}").ToList());
        return 0;
    }

    private int ExtensionToggle(string[] rest, bool enable)
    {
        string id = Single(rest, $"frog extension {(enable ? "enable" : "disable")} <id>");
        FrogExtensionEntry updated = FrogExtensions.SetEnabled(id, enable);
        if (_args.Flag("json"))
        {
            _out.Line(FormatJson(writer =>
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", FrogProjectJson.Version);
                writer.WritePropertyName("extension");
                WriteExtensionEntry(writer, updated);
                writer.WriteEndObject();
            }));
            return 0;
        }
        Succeed($"{(enable ? "Enabled" : "Disabled")} extension '{id}'",
            [$"{updated.Record.Name} {updated.Record.Version}"]);
        return 0;
    }

    private int ExtensionRemove(string[] rest)
    {
        string id = Single(rest, "frog extension remove <id>");
        FrogExtensionRecord removed = FrogExtensions.Remove(id);
        if (_args.Flag("json"))
        {
            _out.Line(FormatJson(writer =>
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", FrogProjectJson.Version);
                writer.WriteString("removed", removed.Id);
                writer.WriteBoolean("settingsPreserved", true);
                writer.WriteEndObject();
            }));
            return 0;
        }
        Succeed($"Removed extension '{removed.Id}'",
            [$"Any existing ext.{removed.Id} settings in your projects were kept."]);
        return 0;
    }

    private void PrintTrustSummary(FrogExtensionInspection inspection)
    {
        FrogExtensionManifest manifest = inspection.Manifest;
        _out.Line();
        _out.Line(_out.Bold($"Extension: {manifest.Name}") + _out.Dim($" ({manifest.Id} {manifest.Version})"));
        _out.Line($"  Publisher : {manifest.Publisher}");
        _out.Line($"  Source    : {DisplayPath(inspection.Source)}");
        _out.Line($"  Integrity : {inspection.Integrity}");
        if (manifest.Homepage is { } url)
            _out.Line($"  Homepage  : {url}");
        if (manifest.Description.Length > 0)
            _out.Line($"  About     : {manifest.Description}");
        _out.Line($"  Provides  : {manifest.Templates.Count} template(s), {manifest.Examples.Count} example(s), " +
                  $"{manifest.StoredFields.Count()} setting(s), {manifest.IdeDetectors.Count} IDE detector(s)");
        if (manifest.Generator is { } generator)
            _out.Line("  " + _out.Yellow($"Includes generator script '{generator}' (additional trust prompt before first run)."));
        foreach (string warning in manifest.Warnings)
            Warn(warning);
    }

    private static void WriteInspection(Utf8JsonWriter writer, FrogExtensionInspection inspection, string? installedVersion = null, bool? upToDate = null)
    {
        FrogExtensionManifest manifest = inspection.Manifest;
        writer.WriteStartObject();
        writer.WriteNumber("version", FrogProjectJson.Version);
        if (installedVersion is not null)
            writer.WriteString("installedVersion", installedVersion);
        if (upToDate is { } current)
            writer.WriteBoolean("upToDate", current);
        writer.WriteString("id", manifest.Id);
        writer.WriteString("name", manifest.Name);
        writer.WriteString("publisher", manifest.Publisher);
        writer.WriteString("extensionVersion", manifest.Version);
        writer.WriteString("description", manifest.Description);
        writer.WriteString("source", inspection.Source);
        writer.WriteString("integrity", inspection.Integrity);
        if (manifest.Homepage is { } homepage)
            writer.WriteString("homepage", homepage);
        writer.WriteBoolean("hasGenerator", manifest.Generator is not null);
        if (manifest.Generator is { } generator)
            writer.WriteString("generator", generator);
        writer.WriteNumber("templateCount", manifest.Templates.Count);
        writer.WriteNumber("exampleCount", manifest.Examples.Count);
        writer.WriteNumber("fieldCount", manifest.Fields.Count);
        writer.WriteNumber("ideDetectorCount", manifest.IdeDetectors.Count);
        if (FrogExtensions.PngDataUri(manifest, manifest.Logo) is { } logo)
            writer.WriteString("logo", logo);
        writer.WriteStartArray("templates");
        foreach (FrogExtensionTemplate template in manifest.Templates)
        {
            writer.WriteStartObject();
            writer.WriteString("id", template.Id);
            writer.WriteString("name", template.Name);
            writer.WriteString("kind", template.Kind);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("examples");
        foreach (FrogExtensionExample example in manifest.Examples)
        {
            writer.WriteStartObject();
            writer.WriteString("id", example.Id);
            writer.WriteString("name", example.Name);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("fields");
        foreach (FrogExtensionField field in manifest.Fields)
        {
            writer.WriteStartObject();
            writer.WriteString("id", field.Id);
            writer.WriteString("label", field.Label);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("ideDetectors");
        foreach (FrogIdeDetector detector in manifest.IdeDetectors)
        {
            writer.WriteStartObject();
            writer.WriteString("id", detector.Id);
            writer.WriteString("name", detector.Name);
            writer.WriteStartArray("commands");
            foreach (string command in detector.Commands)
                writer.WriteStringValue(command);
            writer.WriteEndArray();
            writer.WriteStartArray("paths");
            foreach (string path in detector.Paths)
                writer.WriteStringValue(path);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("warnings");
        foreach (string warning in manifest.Warnings)
            writer.WriteStringValue(warning);
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteExtensionEntry(Utf8JsonWriter writer, FrogExtensionEntry entry)
    {
        FrogExtensionRecord record = entry.Record;
        FrogExtensionManifest? manifest = entry.Manifest;
        writer.WriteStartObject();
        writer.WriteString("id", record.Id);
        writer.WriteString("name", record.Name);
        writer.WriteString("publisher", record.Publisher);
        writer.WriteString("version", record.Version);
        writer.WriteString("description", record.Description);
        writer.WriteString("source", record.Source);
        if (record.Registry is { } registry)
            writer.WriteString("registry", registry);
        writer.WriteString("integrity", record.Integrity);
        writer.WriteBoolean("enabled", record.Enabled);
        writer.WriteBoolean("trusted", record.Trusted);
        writer.WriteBoolean("generatorTrusted", record.GeneratorTrusted);
        writer.WriteBoolean("usable", entry.Usable);
        if (record.Homepage is { } homepage)
            writer.WriteString("homepage", homepage);
        if (manifest is not null && FrogExtensions.PngDataUri(manifest, manifest.Logo) is { } logo)
            writer.WriteString("logo", logo);
        writer.WriteNumber("templates", manifest?.Templates.Count ?? 0);
        writer.WriteNumber("examples", manifest?.Examples.Count ?? 0);
        writer.WriteNumber("settings", manifest?.StoredFields.Count() ?? 0);
        writer.WriteNumber("ideDetectors", manifest?.IdeDetectors.Count ?? 0);
        writer.WriteBoolean("hasGenerator", manifest?.Generator is not null);
        writer.WriteStartArray("warnings");
        foreach (string warning in entry.Warnings)
            writer.WriteStringValue(warning);
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static string FormatJson(Action<Utf8JsonWriter> write)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = true }))
            write(writer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
