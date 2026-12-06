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
                            [--theme DIR] [--playground DIR] [--run-origin URL] [--backup-every MINUTES] [--no-worker] [--no-mirror]
                            [--private]      reading needs a token (read or publish scope) or a signed-in account
              frogpkg admin user add <name> [--admin]      creates an account, prints a one-time password
              frogpkg admin token add <user> [--scopes publish,yank,keys,read] [--days 90] [--packages a,owner.*]
              frogpkg admin verify <user> | unverify <user>
              frogpkg admin reserve <name|prefix*> [--owner user] [--reason text]   'frog_*' holds every frog_ name
              frogpkg admin jobs                            runs every pending job (docs, mirror) now
              frogpkg admin audit [--target t]              the last audit lines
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
                    case ("jobs", _):
                    {
                        RegistryService registry = new(options, repository, options.OpenBlobs());
                        Worker worker = new(registry, new Froglet.Registry.Docs.DocBuilder(registry),
                            Microsoft.Extensions.Logging.Abstractions.NullLogger<Worker>.Instance);
                        Console.WriteLine($"{await worker.DrainAsync()} jobs run.");
                        return 0;
                    }
                    case ("audit", _):
                        foreach (AuditEntry entry in await repository.AuditLogAsync(arguments.Value("target"), 50))
                            Console.WriteLine($"{DateTimeOffset.FromUnixTimeMilliseconds(entry.At):u}  {entry.Actor,-12} {entry.Action,-22} {entry.Target} {entry.Detail}");
                        return 0;
                    default:
                        return Print(Help, 64);
                }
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
                if (Value("theme") is { } theme) options.ThemeDirectory = theme;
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
