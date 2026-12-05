using Froglet.Packages;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

/// <summary>
/// <c>frog migrate</c>: moves a project from the names packages had before owners (<c>paged_map</c>) to
/// <c>owner.name</c> (<c>frogengine.paged_map</c>). See <see cref="FrogNameMigration"/>.
/// </summary>
internal sealed partial class Cli
{
    private async Task<int> Migrate()
    {
        FrogProject project = FrogProject.Load(Environment.CurrentDirectory);
        string? owner = _args.Value("owner");
        bool check = _args.Flag("check");
        bool offline = _args.Flag("offline");

        Dictionary<string, string> renames;
        if (offline)
        {
            renames = await FrogNameMigration.FindRenamesAsync(project, registry: null, owner);
        }
        else
        {
            using RegistryScope scope = new(OpenRegistry(project));
            renames = await FrogNameMigration.FindRenamesAsync(project, scope.Registry, owner);
        }

        FrogMigrationReport report = FrogNameMigration.Apply(project.Directory, renames, write: !check);
        if (!report.HasChanges)
        {
            Succeed("Nothing to migrate", [_out.Dim(renames.Count == 0
                ? "Every name this project uses is current."
                : "The files already use the new names.")]);
            return 0;
        }

        List<string> lines = [];
        foreach ((string from, string to) in renames.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            lines.Add(_out.Yellow("~ ") + from + " → " + _out.Bold(to));
        foreach (FrogMigratedFile file in report.Files)
            lines.Add(_out.Dim($"  {file.Path} ({FrogFormat.Count(file.Changes, "name", "names")})"));

        if (check)
        {
            Fail("This project uses old package names", string.Join("\n", lines.Select(Plain)),
                "Run frog migrate to rewrite them.");
            return FailureExitCode;
        }

        if (_args.Flag("no-install") || project.Manifest.Dependencies.Count == 0)
        {
            Succeed("Migrated", lines);
            if (project.Manifest.Dependencies.Count > 0)
                _out.Line("  " + _out.Dim("Run ") + Code("frog install") + _out.Dim(" to write frog.lock with the new names."));
            return 0;
        }
        // The lock is written again under the canonical names: install from the rewritten manifest.
        return await Install(update: null, verb: "install", FrogProject.Load(project.Directory), title: "Migrated", headline: lines);

        static string Plain(string line) => System.Text.RegularExpressions.Regex.Replace(line, "\u001b\\[[0-9;]*m", "");
    }
}
