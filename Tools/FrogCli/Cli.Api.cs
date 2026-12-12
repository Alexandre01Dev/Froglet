using System.Text.Json;
using Froglet.Packages;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    /// <summary>
    /// <c>frog api diff &lt;old&gt; [&lt;new&gt;] [--json]</c>: what changed in a package's public API (its api.json,
    /// FrogDocModel: the exported declarations of its API modules, internal ones left out) and whether the new version
    /// number says as much (FrogApiDiff). Each side is a package folder, an api.json file, a package archive, or, for
    /// the old side, a version of the current package fetched from its registry. Exits with 1 when the API breaks
    /// and the version does not say so.
    /// </summary>
    private async Task<int> Api()
    {
        if (_args.Positionals.FirstOrDefault() != "diff")
            throw new CliUsageException("frog api diff <old> [<new>] [--json]: compare two versions of a package's public API.");
        IReadOnlyList<string> sides = _args.Positionals.Skip(1).ToArray();
        if (sides.Count is < 1 or > 2)
            throw new CliUsageException("frog api diff <old> [<new>] [--json]: give the old API, and the new one unless it is this project.");

        byte[] after = sides.Count == 2 ? await ApiOf(sides[1], null) : ApiOfFolder(Environment.CurrentDirectory);
        byte[] before = await ApiOf(sides[0], sides.Count == 2 ? null : Environment.CurrentDirectory);
        FrogApiDiff diff = FrogApiDiff.Compare(before, after);

        if (_args.Flag("json"))
        {
            _out.Line(FormatJson(writer => WriteApiDiff(writer, diff)));
            return diff.VersionFits ? 0 : 1;
        }

        string title = $"{diff.Package} {diff.OldVersion ?? "?"} → {diff.NewVersion ?? "?"}";
        List<string> lines = [];
        foreach (FrogApiChange change in diff.Changes)
        {
            string what = change.Kind switch
            {
                FrogApiChangeKind.Removed => "removed  ",
                FrogApiChangeKind.Changed => "changed  ",
                FrogApiChangeKind.AddedToInterface => "added to an interface",
                _ => "added    "
            };
            string line = $"{(change.IsBreaking ? "✗" : "+")} {what} {change.Name}";
            lines.Add(change.IsBreaking ? _out.Red(line) : line);
            if (change.Before is not null && change.After is not null)
                lines.Add(_out.Dim($"      was {change.Before}") + "\n" + _out.Dim($"      now {change.After}"));
        }
        if (diff.Changes.Count == 0)
            lines.Add("The public API is the same.");
        string needs = diff.Required switch
        {
            FrogApiBump.Major => "a new major version",
            FrogApiBump.Minor => "a new minor version",
            _ => "a patch version"
        };
        lines.Add(_out.Dim($"{FrogFormat.Count(diff.Changes.Count(change => change.IsBreaking), "breaking change", "breaking changes")}: needs {needs}."));

        if (!diff.VersionFits)
        {
            Fail($"{title}: the version number does not say what the API does",
                string.Join("\n", lines),
                $"Publish it as {Suggested(diff)}, or keep what dependents use (an internal declaration, an api block, a new name beside the old one).");
            return 1;
        }
        Succeed(title, lines);
        return 0;
    }

    private static string Suggested(FrogApiDiff diff)
    {
        if (!Froglet.Extensions.FletSemanticVersion.TryParse(diff.OldVersion, out Froglet.Extensions.FletSemanticVersion old))
            return "a higher version";
        return diff.Required switch
        {
            FrogApiBump.Major => $"{old.Major + 1}.0.0",
            FrogApiBump.Minor => $"{old.Major}.{old.Minor + 1}.0",
            _ => $"{old.Major}.{old.Minor}.{old.Patch + 1}"
        };
    }

    /// <summary>A side of the comparison: a folder, an api.json, an archive, or a version of <paramref name="project"/>'s package.</summary>
    private async Task<byte[]> ApiOf(string side, string? project)
    {
        string full = Path.GetFullPath(side);
        if (Directory.Exists(full))
            return ApiOfFolder(full);
        if (File.Exists(full))
        {
            byte[] bytes = File.ReadAllBytes(full);
            return full.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? bytes : FrogDocModel.FromArchive(bytes).ToJson();
        }
        if (project is not null && Froglet.Extensions.FletSemanticVersion.TryParse(side, out _))
        {
            FrogProject loaded = LoadProject(project);
            string name = loaded.Package.Name ??
                throw new FrogPackageException("This project is not a package: it has no name to look its versions up by.",
                    "Give the old API as a folder or an api.json file.");
            byte[] archive = await OpenRegistry(loaded).DownloadAsync(name, side);
            return FrogDocModel.FromArchive(archive).ToJson();
        }
        throw new FrogPackageException($"'{side}' is neither a folder, a file nor a version of this package.",
            "Give a package folder, its api.json (frog doc --json), a package archive, or a published version.");
    }

    private byte[] ApiOfFolder(string folder)
    {
        string root = FrogProject.FindRoot(Path.GetFullPath(folder)) ??
            throw new FrogPackageException($"No {FletProjectManifest.DefaultFileName} in {DisplayPath(folder)} or above it.",
                "frog api diff compares packages.");
        return FrogDocModel.FromDirectory(root).ToJson();
    }

    private static void WriteApiDiff(Utf8JsonWriter writer, FrogApiDiff diff)
    {
        writer.WriteStartObject();
        writer.WriteString("package", diff.Package);
        writer.WriteString("old", diff.OldVersion);
        writer.WriteString("new", diff.NewVersion);
        writer.WriteBoolean("breaking", diff.IsBreaking);
        writer.WriteString("requires", diff.Required.ToString().ToLowerInvariant());
        writer.WriteBoolean("versionFits", diff.VersionFits);
        writer.WriteStartArray("changes");
        foreach (FrogApiChange change in diff.Changes)
        {
            writer.WriteStartObject();
            writer.WriteString("kind", change.Kind switch
            {
                FrogApiChangeKind.Removed => "removed",
                FrogApiChangeKind.Changed => "changed",
                FrogApiChangeKind.AddedToInterface => "added-to-interface",
                _ => "added"
            });
            writer.WriteString("name", change.Name);
            writer.WriteBoolean("breaking", change.IsBreaking);
            if (change.Before is not null)
                writer.WriteString("before", change.Before);
            if (change.After is not null)
                writer.WriteString("after", change.After);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
