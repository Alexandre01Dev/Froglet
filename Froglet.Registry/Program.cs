using System.Globalization;
using Froglet.Registry;
using Froglet.Registry.Security;
using Froglet.Registry.Store;
using Microsoft.AspNetCore.Builder;

// frogpkg — the Froglet package registry. `frogpkg help` lists the commands.
return await FrogpkgCli.RunAsync(args);

namespace Froglet.Registry
{
    internal static class FrogpkgCli
    {
        private const string Help = """
            frogpkg — the Froglet package registry and its site (DESIGN-FROGPKG.md)

              frogpkg serve [--db D] [--db-read R] [--blobs B] [--host 127.0.0.1] [--port 8790] [--allow-remote]
                            [--public-url URL] [--archive-base URL] [--trusted-proxy IP] [--open-registration]
                            [--playground DIR] [--run-origin URL] [--backup-every MINUTES] [--no-worker] [--no-mirror]
                            [--private]      reading needs a token (read or publish scope) or a signed-in account
              frogpkg admin user add <name> [--admin]      creates an account, prints a one-time password
              frogpkg admin token add <user> [--scopes publish,yank,keys,read] [--days 90] [--packages a,owner.*]
              frogpkg admin verify <user> | unverify <user>
              frogpkg admin reserve <name|prefix*> [--owner user] [--reason text]   'frog_*' holds every frog_ name
              frogpkg admin org add <name> --admin-user <user> [--display text]   an organisation, its first admin
              frogpkg admin org member <org> <user> [--role admin|member]       adds a member (or changes a role)
              frogpkg admin org remove <org> <user>         removes a member (never the last admin)
              frogpkg admin org show <name>
              frogpkg admin alias <old> <owner.name>        the old name now stands for owner.name (migration)
              frogpkg admin domain claim <owner> <domain>   prints the DNS TXT record that proves the domain
              frogpkg admin domain verified <owner> | unverified <owner>   records the check (no outgoing request)
              frogpkg admin jobs                            runs every pending job (docs, mirror) now
              frogpkg admin audit [--target t]              the last audit lines
              frogpkg admin ai quarantine <name>@<version>/<skill> --reason R   holds an AI skill back (owners notified)
              frogpkg admin ai release <name>@<version>/<skill>                 releases it after review
              frogpkg admin ai reports [--package P]        readers' reports, newest first
              frogpkg admin ai held                         every AI skill held back now
              frogpkg admin ai refusals                     publishes refused for their AI skills (to review a contested one)
              frogpkg backup                                copies a SQLite store to the blob store now

            D: sqlite:<path> (default sqlite:frogpkg-data/registry.db) or postgres://user:pass@host/db?sslmode=require
            B: file:<dir> (default file:frogpkg-data/blobs) or s3://<bucket>?endpoint=https://<account>.r2.cloudflarestorage.com&region=auto
               with FROGPKG_S3_ACCESS_KEY_ID and FROGPKG_S3_SECRET_ACCESS_KEY in the environment.
            Every option also reads FROGPKG_<OPTION> (FROGPKG_DB, FROGPKG_BLOBS…).
            """;

        public static async Task<int> RunAsync(string[] args)
        {
            try
            {
                Arguments arguments = new(args);
                RegistryOptions options = arguments.Options();
                return arguments.Positional(0) switch
                {
                    "serve" => await ServeAsync(options),
                    "admin" => await AdminAsync(arguments, options),
                    "backup" => await BackupAsync(options),
                    null or "help" or "--help" or "-h" => Print(Help, 0),
                    var other => Print($"Unknown command '{other}'.\n\n{Help}", 64),
                };
            }
            catch (Exception exception) when (exception is ArgumentException or FormatException or InvalidOperationException or RegistryException)
            {
                Console.Error.WriteLine("error: " + exception.Message);
                return 1;
            }
        }

        /// <summary>A package name, or a prefix of one followed by <c>*</c>; never <c>*</c> alone, which would hold every name.</summary>
        internal static bool IsReservableName(string name)
        {
            string stem = name.EndsWith('*') ? name[..^1] : name;
            return stem.Length is > 0 and <= 64 && stem[0] is >= 'a' and <= 'z' &&
                   stem.All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');
        }

        private static int Print(string text, int code)
        {
            (code == 0 ? Console.Out : Console.Error).WriteLine(text);
            return code;
        }

        private static async Task<int> ServeAsync(RegistryOptions options)
        {
            await using WebApplication app = await RegistryApp.CreateAsync(options);
            await app.StartAsync();
            string store = app.Services.GetService(typeof(RegistryDb)) is RegistryDb db ? db.Display : "?";
            Console.WriteLine($"frogpkg on {RegistryApp.Address(app)} · store {store} · blobs {options.Blobs}");
            Console.WriteLine("Ctrl+C to stop.");
            await app.WaitForShutdownAsync();
            return 0;
        }

        private static async Task<(RegistryDb, Repository)> OpenStoreAsync(RegistryOptions options)
        {
            RegistryDb db = RegistryDb.Open(options.Database);
            await db.MigrateAsync();
            return (db, new Repository(db));
        }

        private static async Task<int> BackupAsync(RegistryOptions options)
        {
            (RegistryDb db, Repository repository) = await OpenStoreAsync(options);
            await using (db)
            {
                RegistryService registry = new(options, repository, options.OpenBlobs());
                Console.WriteLine("Backed up to " + await Worker.BackupAsync(registry));
            }
            return 0;
        }

        private static async Task<int> AdminAsync(Arguments arguments, RegistryOptions options)
        {
            (RegistryDb db, Repository repository) = await OpenStoreAsync(options);
            await using (db)
            {
                string? what = arguments.Positional(1);
                string? action = arguments.Positional(2);
                string? target = arguments.Positional(3);
                switch (what, action)
                {
                    case ("user", "add") when target is not null:
                    {
                        if (!Froglet.Packages.FrogRegistryTokens.IsValidOwner(target))
                            throw new ArgumentException("Use lowercase letters, digits, '_', '-' and '.', starting with a letter.");
                        // An account is an owner of packages: the same reserved names and look-alike check as organisations.
                        RegistryService owners = new(options, repository, options.OpenBlobs());
                        if (await owners.OwnerRefusalAsync(target, byAdmin: true) is { } refusal)
                            throw new ArgumentException(refusal);
                        string password = Secrets.NewRandom()[..24];
                        await repository.CreateUserAsync(target, Passwords.Hash(password), arguments.Flag("admin"));
                        await repository.AuditAsync("admin", "user-add", target, null, null);
                        Console.WriteLine($"Created '{target}'. One-time password (change it at /account): {password}");
                        return 0;
                    }
                    case ("token", "add") when target is not null:
                    {
                        User user = await repository.UserAsync(target) ?? throw new ArgumentException($"No account '{target}'.");
                        RegistryService registry = new(options, repository, options.OpenBlobs());
                        TokenScopes scopes = Secrets.ParseScopes(arguments.Value("scopes") ?? "publish");
                        int days = int.Parse(arguments.Value("days") ?? "90", CultureInfo.InvariantCulture);
                        string[]? packages = arguments.Value("packages")?.Split(',', StringSplitOptions.RemoveEmptyEntries);
                        (string token, _) = await registry.CreateTokenAsync(user, arguments.Value("label") ?? "admin", scopes, packages,
                            TimeSpan.FromDays(days), null);
                        Console.WriteLine(token);
                        return 0;
                    }
                    case ("verify" or "unverify", { } name):
                        if (await repository.UserAsync(name) is null)
                            throw new ArgumentException($"No account '{name}'.");
                        await repository.SetVerifiedAsync(name, what == "verify" ? "admin" : null);
                        await repository.AuditAsync("admin", what, name, null, null);
                        Console.WriteLine($"{name}: {(what == "verify" ? "verified" : "no longer verified")}.");
                        return 0;
                    case ("reserve", { } name):
                    {
                        if (!IsReservableName(name))
                            throw new ArgumentException(
                                "Reserve a package name, or a prefix ending in '*' (frog_*): lowercase letters, digits and '_', starting with a letter.");
                        long? owner = arguments.Value("owner") is { } ownerName
                            ? (await repository.UserAsync(ownerName) ?? throw new ArgumentException($"No account '{ownerName}'.")).Id
                            : null;
                        await repository.ReserveAsync(name, owner, arguments.Value("reason") ?? "reserved by the registry");
                        Console.WriteLine($"'{name}' reserved.");
                        return 0;
                    }
                    case ("org", { } verb):
                        return await OrganisationAsync(arguments, options, repository, verb);
                    case ("alias", { } old):
                    {
                        string newName = arguments.Positional(3) ?? throw new ArgumentException("Name the package it now stands for: frogpkg admin alias paged_map frogengine.paged_map");
                        RegistryService registry = new(options, repository, options.OpenBlobs());
                        await registry.SetAliasAsync(old, newName, "admin");
                        Console.WriteLine($"'{old}' now stands for '{newName}': frog installs '{newName}' for it and says the old name is deprecated.");
                        return 0;
                    }
                    case ("domain", { } verb):
                        return await DomainAsync(arguments, options, repository, verb);
                    case ("jobs", _):
                    {
                        RegistryService registry = new(options, repository, options.OpenBlobs());
                        Worker worker = new(registry, new Froglet.Registry.Docs.DocBuilder(registry),
                            Microsoft.Extensions.Logging.Abstractions.NullLogger<Worker>.Instance);
                        Console.WriteLine($"{await worker.DrainAsync()} jobs run.");
                        return 0;
                    }
                    case ("ai", { } verb):
                        return await AiSkillsAsync(arguments, options, repository, verb);
                    case ("audit", _):
                        foreach (AuditEntry entry in await repository.AuditLogAsync(arguments.Value("target"), 50))
                            Console.WriteLine($"{DateTimeOffset.FromUnixTimeMilliseconds(entry.At):u}  {entry.Actor,-12} {entry.Action,-22} {entry.Target} {entry.Detail}");
                        return 0;
                    default:
                        return Print(Help, 64);
                }
            }
        }

        /// <summary><c>frogpkg admin ai …</c>: AI skills held back, released, reported, refused.</summary>
        private static async Task<int> AiSkillsAsync(Arguments arguments, RegistryOptions options, Repository repository, string verb)
        {
            RegistryService registry = new(options, repository, options.OpenBlobs());
            switch (verb)
            {
                case "quarantine" or "release":
                {
                    string target = arguments.Positional(3) ?? throw new ArgumentException("Name the skill: <name>@<version>/<skill>.");
                    int at = target.IndexOf('@'), slash = target.LastIndexOf('/');
                    if (at <= 0 || slash < at)
                        throw new ArgumentException("Name the skill: <name>@<version>/<skill>.");
                    string name = target[..at], version = target[(at + 1)..slash], skill = target[(slash + 1)..];
                    if (verb == "quarantine")
                    {
                        string reason = arguments.Value("reason") ?? throw new ArgumentException("Say why with --reason: the owners read it.");
                        bool held = await registry.QuarantineSkillAsync(name, version, skill, reason, "admin");
                        Console.WriteLine(held ? $"{target} is held back; its owners are notified." : $"{target} was already held back.");
                    }
                    else
                    {
                        bool released = await registry.ReleaseSkillAsync(name, version, skill, "admin");
                        Console.WriteLine(released ? $"{target} is released; its owners are notified." : $"{target} was not held back.");
                    }
                    return 0;
                }
                case "reports":
                    foreach (SkillReport report in await repository.SkillReportsAsync(arguments.Value("package"), limit: 100))
                    {
                        Console.WriteLine($"{DateTimeOffset.FromUnixTimeMilliseconds(report.CreatedAt):u}  {report.Package}@{report.Version}/{report.Skill}  " +
                                          $"{report.Reporter} (account {DateTimeOffset.FromUnixTimeMilliseconds(report.ReporterCreatedAt):yyyy-MM-dd}, {report.Ip ?? "no address"}): {report.Reason}");
                    }
                    return 0;
                case "held":
                    foreach (SkillQuarantine held in await repository.QuarantinesAsync(null))
                        Console.WriteLine($"{DateTimeOffset.FromUnixTimeMilliseconds(held.CreatedAt):u}  {held.Package}@{held.Version}/{held.Skill}  by {held.CreatedBy}: {held.Reason}");
                    return 0;
                case "refusals":
                    foreach (AuditEntry entry in await repository.AuditByActionAsync("ai-refused", 100))
                        Console.WriteLine($"{DateTimeOffset.FromUnixTimeMilliseconds(entry.At):u}  {entry.Actor,-12} {entry.Target}  {entry.Detail}");
                    return 0;
                default:
                    return Print(Help, 64);
            }
        }

        /// <summary><c>frogpkg admin org …</c>: organisations and their members.</summary>
        private static async Task<int> OrganisationAsync(Arguments arguments, RegistryOptions options, Repository repository, string verb)
        {
            string name = arguments.Positional(3) ?? throw new ArgumentException("Name the organisation.");
            RegistryService registry = new(options, repository, options.OpenBlobs());
            switch (verb)
            {
                case "add":
                {
                    string adminName = arguments.Value("admin-user") ?? throw new ArgumentException("--admin-user names its first admin, an existing account.");
                    User admin = await repository.UserAsync(adminName) ?? throw new ArgumentException($"No account '{adminName}'.");
                    await registry.CreateOrganisationAsync(name, arguments.Value("display"), admin, byAdmin: true, "admin");
                    Console.WriteLine($"Organisation '{name}' created; '{adminName}' is its admin. Its packages are named {name}.<name>.");
                    return 0;
                }
                case "member" or "remove":
                {
                    Organisation organisation = await repository.OrganisationAsync(name) ?? throw new ArgumentException($"No organisation '{name}'.");
                    string userName = arguments.Positional(4) ?? throw new ArgumentException("Name the account.");
                    User user = await repository.UserAsync(userName) ?? throw new ArgumentException($"No account '{userName}'.");
                    if (verb == "remove")
                    {
                        if (!await repository.RemoveMemberAsync(organisation.Id, user.Id, "admin"))
                            throw new ArgumentException($"'{userName}' is not a member of '{name}', or is its last admin.");
                        Console.WriteLine($"'{userName}' left '{name}'.");
                        return 0;
                    }
                    string role = arguments.Value("role") ?? Repository.RoleMember;
                    if (role is not (Repository.RoleAdmin or Repository.RoleMember))
                        throw new ArgumentException("--role is admin or member.");
                    if (!await repository.SetMemberAsync(organisation.Id, user.Id, role, "admin"))
                        throw new ArgumentException($"'{userName}' is the last admin of '{name}': make someone else an admin first.");
                    Console.WriteLine($"'{userName}' is a{(role == Repository.RoleAdmin ? "n admin" : " member")} of '{name}': it publishes {name}.* packages.");
                    return 0;
                }
                case "show":
                {
                    OwnerInfo info = await registry.OwnerAsync(name) ?? throw new ArgumentException($"No account or organisation '{name}'.");
                    Console.WriteLine($"{info.Name} ({info.Kind}){(info.Domain is { } domain ? " · verified domain " + domain.Domain : "")}");
                    foreach (OrganisationMember member in info.Members)
                        Console.WriteLine($"  {member.User,-24} {member.Role}");
                    foreach (PackageSummary package in info.Packages)
                        Console.WriteLine($"  package {package.Name} {package.Latest}");
                    return 0;
                }
                default:
                    return Print(Help, 64);
            }
        }

        /// <summary><c>frogpkg admin domain …</c>: a verified domain is a badge on an owner, never part of a name.</summary>
        private static async Task<int> DomainAsync(Arguments arguments, RegistryOptions options, Repository repository, string verb)
        {
            string owner = arguments.Positional(3) ?? throw new ArgumentException("Name the account or organisation.");
            switch (verb)
            {
                case "claim":
                {
                    string domain = arguments.Positional(4) ?? throw new ArgumentException("Name the domain.");
                    RegistryService registry = new(options, repository, options.OpenBlobs());
                    OwnerDomain claim = await registry.ClaimDomainAsync(owner, domain, "admin");
                    Console.WriteLine($"Ask '{owner}' to publish this DNS record, then check it and run 'frogpkg admin domain verified {owner}':");
                    Console.WriteLine($"  {claim.RecordName}  TXT  \"{claim.RecordValue}\"");
                    return 0;
                }
                case "verified" or "unverified":
                {
                    if (await repository.DomainAsync(owner) is null)
                        throw new ArgumentException($"'{owner}' claims no domain: frogpkg admin domain claim {owner} <domain> first.");
                    await repository.SetDomainVerifiedAsync(owner, verb == "verified" ? "admin:" + Environment.UserName : null);
                    Console.WriteLine(verb == "verified" ? $"'{owner}' shows its domain badge." : $"'{owner}' no longer shows its domain badge.");
                    return 0;
                }
                default:
                    return Print(Help, 64);
            }
        }

        /// <summary>The command line: positionals, <c>--name value</c>, <c>--flag</c>, with FROGPKG_* environment fallbacks.</summary>
        private sealed class Arguments
        {
            private readonly List<string> _positionals = [];
            private readonly Dictionary<string, string?> _named = new(StringComparer.Ordinal);
            private static readonly HashSet<string> Flags = ["admin", "allow-remote", "open-registration", "no-worker", "no-mirror"];

            public Arguments(string[] args)
            {
                for (int index = 0; index < args.Length; index++)
                {
                    string arg = args[index];
                    if (!arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        _positionals.Add(arg);
                        continue;
                    }
                    string name = arg[2..];
                    if (Flags.Contains(name))
                        _named[name] = "true";
                    else if (index + 1 < args.Length)
                        _named[name] = args[++index];
                    else
                        throw new ArgumentException($"--{name} needs a value.");
                }
            }

            public string? Positional(int index) => index < _positionals.Count ? _positionals[index] : null;

            public string? Value(string name) =>
                _named.TryGetValue(name, out string? value) ? value
                : Environment.GetEnvironmentVariable("FROGPKG_" + name.ToUpperInvariant().Replace('-', '_'));

            public bool Flag(string name) => Value(name) is "true" or "1";

            public RegistryOptions Options()
            {
                RegistryOptions options = new();
                if (Value("db") is { } db) options.Database = db;
                if (Value("db-read") is { } read) options.ReadReplica = read;
                if (Value("blobs") is { } blobs) options.Blobs = blobs;
                if (Value("host") is { } host) options.Host = host;
                if (Value("port") is { } port) options.Port = int.Parse(port, CultureInfo.InvariantCulture);
                if (Value("public-url") is { } url) options.PublicUrl = new Uri(url);
                if (Value("archive-base") is { } archives) options.ArchiveBase = new Uri(archives.TrimEnd('/') + "/");
                if (Value("trusted-proxy") is { } proxy) options.TrustedProxy = proxy;
                if (Value("playground") is { } playground) options.PlaygroundDirectory = playground;
                if (Value("run-origin") is { } runOrigin) options.RunOrigin = new Uri(runOrigin);
                if (Value("backup-every") is { } minutes) options.BackupEvery = TimeSpan.FromMinutes(double.Parse(minutes, CultureInfo.InvariantCulture));
                options.AllowRemote = Flag("allow-remote");
                options.OpenRegistration = Flag("open-registration");
                options.Worker = !Flag("no-worker");
                options.Private = Flag("private");
                // A private registry keeps no public copy of its archives.
                options.StaticMirror = !Flag("no-mirror") && !options.Private;
                return options;
            }
        }
    }
}
