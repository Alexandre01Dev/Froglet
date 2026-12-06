using Froglet.ProjectSystem;
using Froglet.LanguageServer.Mcp;
using Froglet.LanguageServer.Mcp.Skills;
using Froglet.Packages;

namespace Froglet.Cli;

/// <summary>
/// <c>frog mcp</c> and <c>frog ai skills</c>: the tools for AI agents (LILYFRAME_PLAN.md, Part F4). Kept in a file of
/// their own while the one-CLI work reorganises the other commands; only their names are registered in Cli.cs.
/// </summary>
internal sealed partial class Cli
{
    /// <summary>The lines <c>frog help</c> lists for these commands.</summary>
    private static readonly (string Usage, string Text)[] AiHelpRows =
    [
        ("mcp [folder]", "serve the Froglet tools to an AI agent (MCP, stdio)"),
        ("ai skills [folder]", "write the agent skill and register the MCP server"),
        .. AiSkillHelpRows,
    ];

    static Cli()
    {
        CommandHelp["mcp"] = ("mcp [folder] [--allow-native]",
        [
            "Serves the Model Context Protocol on standard input and output, for an AI agent such as",
            "Claude Code: the client starts 'frog mcp' and talks to it; you do not run it by hand.",
            "The tools use the language server's engine, the compiler the editors and frog use:",
            "",
            "frog_check            diagnostics of a file or a project: codes, spans, help, fixes",
            "frog_explain          a code's cause, how to fix it, a failing and a fixed program",
            "frog_fix              the mechanical fixes as a diff; written only when asked",
            "frog_definition       where a symbol is declared",
            "frog_references       every use of a symbol in the project",
            "frog_hover            a symbol's signature and documentation",
            "frog_test             the project's tests (*_test.flet), on the VM",
            "frog_verify_snippet   compile and run a small program with an instruction budget",
            "",
            "Relative paths start in [folder], by default the current folder. The log goes to",
            "standard error. 'frog ai skills' registers the server in the project's .mcp.json.",
            "",
            "Only frog_test and frog_verify_snippet run code, on the VM, under an instruction budget.",
            "--allow-native   let frog_test call native (extern) libraries. Off by default: an agent",
            "                 testing a cloned repository would otherwise load the libraries it names.",
        ]);
        CommandHelp["ai"] = ("ai skills|list|show|enable|disable|export …",
        [
            "frog ai list | show <package>[/<skill>] | enable <package>[/<skill>] | disable <package>[/<skill>]",
            "frog ai export [--to agents,claude,agents-md,cursor,copilot] [--check]",
            "",
            "Packages may carry AI skills: text an AI coding agent reads to use the package well. They",
            "are off until you read one (show) and accept its exact bytes (enable): frog.lock records its",
            "hash, a version that changes it asks again, and --frozen refuses it. export writes the",
            "enabled skills for your agents, each package's wrapped as untrusted third-party content.",
            "enable without a terminal needs --accept sha256:<hash shown by show>, and --accept-findings",
            "when its review flagged something; --allow-new before the 24-hour cooldown; --offline skips",
            "the registry (quarantine and yank are then not checked).",
            "",
            "frog ai skills [folder] [--force] [--server-command <command>]",
            "Writes .agents/skills/froglet/SKILL.md — how to write Froglet in this project: the",
            "language essentials, its edition and rules, its installed packages and .fleti modules,",
            "and the commands that check and test — and a .mcp.json that registers 'frog mcp'.",
            "",
            "Run it again whenever the project changes: sections frog wrote are regenerated, a",
            "section you edited is kept as you wrote it, and nothing is written when nothing changed.",
            "An existing 'froglet' entry of .mcp.json that differs is kept unless --force is given.",
            "",
            "--server-command <command>   the command .mcp.json starts (default: frog when this frog",
            "                             is the one on PATH, else this frog's full path).",
        ]);
    }

    // ───────────────────────────── frog mcp ─────────────────────────────

    /// <summary>
    /// <c>frog mcp [folder]</c>. Standard output belongs to the protocol from here on: nothing else may write
    /// there, which is why this command prints no banner and reports failures on standard error.
    /// </summary>
    private async Task<int> Mcp()
    {
        if (_args.Positionals.Count > 1)
            throw new CliUsageException("frog mcp takes at most one folder.");
        string directory = Path.GetFullPath(_args.Positionals.FirstOrDefault() ?? Environment.CurrentDirectory);
        if (!Directory.Exists(directory))
            throw new FrogPackageException($"The folder '{DisplayPath(directory)}' does not exist.");

        return await FrogletMcpServer.RunStdioAsync(new FrogletMcpOptions
        {
            WorkingDirectory = directory,
            Version = FrogVersion.Text,
            AllowNativeLibraries = _args.Flag("allow-native"),
        });
    }

    // ───────────────────────────── frog ai skills ─────────────────────────────

    private async Task<int> Ai()
    {
        string? action = _args.Positionals.FirstOrDefault();
        if (action is null)
            throw new CliUsageException("frog ai needs an action: skills, list, show, enable, disable or export");
        if (action != "skills")
            return await AiSkills(action);
        if (_args.Positionals.Count > 2)
            throw new CliUsageException("frog ai skills takes at most one folder.");

        string start = Path.GetFullPath(_args.Positionals.ElementAtOrDefault(1) ?? Environment.CurrentDirectory);
        if (!Directory.Exists(start))
            throw new FrogPackageException($"The folder '{DisplayPath(start)}' does not exist.");
        // The project governing the folder, when there is one: the skill belongs at its root.
        string directory = FrogProject.FindRoot(start) ?? start;

        (string command, IReadOnlyList<string> arguments, string? note) = ServerCommand(_args.Value("server-command"));
        AgentSkillsReport report = AgentSkills.Write(new AgentSkillsOptions
        {
            ProjectDirectory = directory,
            ServerCommand = command,
            ServerArguments = arguments,
            CliCommands = Commands,
            Force = _args.Flag("force"),
        });

        List<string> lines =
        [
            Describe(report.Skill, directory),
            Describe(report.McpConfiguration, directory),
            _out.Dim($"MCP server: {command} {string.Join(' ', arguments)}"),
        ];
        if (report.Project.ManifestPath is null)
            lines.Add(_out.Dim($"No {FletProjectManifest.DefaultFileName} here: the skill describes loose files."));
        if (note is not null)
            lines.Add(_out.Dim(note));
        foreach (AgentFileReport file in new[] { report.Skill, report.McpConfiguration })
        {
            if (file.Note is not null)
                Warn(file.Note);
        }

        bool changed = report.Skill.Status is AgentFileStatus.Created or AgentFileStatus.Updated ||
                       report.McpConfiguration.Status is AgentFileStatus.Created or AgentFileStatus.Updated;
        Succeed(changed ? "Agent skill written" : "Agent skill already up to date", lines);
        return 0;
    }

    private string Describe(AgentFileReport file, string directory)
    {
        string path = Path.GetRelativePath(directory, file.Path);
        string status = file.Status switch
        {
            AgentFileStatus.Created => _out.Green("created"),
            AgentFileStatus.Updated => _out.Yellow("updated"),
            AgentFileStatus.Unchanged => _out.Dim("unchanged"),
            _ => _out.Yellow("kept"),
        };
        string detail = file.KeptByHand.Count > 0 ? $" (kept as edited: {string.Join(", ", file.KeptByHand)})" : "";
        if (file.Added.Count > 0 && file.Status != AgentFileStatus.Created)
            detail += $" (added: {string.Join(", ", file.Added)})";
        return $"{status} {path}{_out.Dim(detail)}";
    }

    /// <summary>
    /// What .mcp.json should run. Plain <c>frog</c> keeps the file portable, so it is used when the frog on PATH
    /// is this very frog; otherwise the full path of this one, which is known to have <c>frog mcp</c>.
    /// </summary>
    private static (string Command, IReadOnlyList<string> Arguments, string? Note) ServerCommand(string? requested)
    {
        if (requested is not null)
            return (requested, ["mcp"], null);

        string? self = Environment.ProcessPath;
        // Under `dotnet frog.dll` the process is dotnet; the apphost beside the assembly is this frog.
        if (self is null || Path.GetFileNameWithoutExtension(self) == "dotnet")
        {
            string apphost = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "frog.exe" : "frog");
            self = File.Exists(apphost) ? apphost : null;
        }
        string? onPath = FindOnPath(OperatingSystem.IsWindows() ? "frog.exe" : "frog");
        if (self is null)
            return ("frog", ["mcp"], null);
        if (onPath is not null && SameFile(onPath, self))
            return ("frog", ["mcp"], null);
        return (self, ["mcp"], onPath is null
            ? "frog is not on PATH, so .mcp.json names this frog by its full path (--server-command frog to change it)."
            : $"The frog on PATH ({onPath}) is another binary, so .mcp.json names this one (--server-command frog to change it).");
    }

    private static string? FindOnPath(string name)
    {
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator,
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                string candidate = Path.Combine(folder, name);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
                // A malformed PATH entry is skipped.
            }
        }
        return null;
    }

    private static bool SameFile(string left, string right)
    {
        static string Real(string path)
        {
            try
            {
                FileSystemInfo? target = File.ResolveLinkTarget(path, returnFinalTarget: true);
                return Path.GetFullPath(target?.FullName ?? path);
            }
            catch (IOException)
            {
                return Path.GetFullPath(path);
            }
        }

        return string.Equals(Real(left), Real(right),
            OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
    }
}
