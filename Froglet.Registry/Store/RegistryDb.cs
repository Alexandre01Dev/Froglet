using System.Data;
using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace Froglet.Registry.Store;

/// <summary>The SQL that differs between the two databases; everything else is written once.</summary>
public sealed class SqlDialect
{
    public static readonly SqlDialect Sqlite = new("sqlite", "INTEGER PRIMARY KEY AUTOINCREMENT");
    public static readonly SqlDialect Postgres = new("postgres", "BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY");

    private SqlDialect(string name, string identity)
    {
        Name = name;
        Identity = identity;
    }

    public string Name { get; }

    /// <summary>An auto-numbered primary key column.</summary>
    public string Identity { get; }

    public bool IsPostgres => ReferenceEquals(this, Postgres);

    /// <summary>The clause that makes a job claim skip rows another node holds (Postgres); SQLite has one writer.</summary>
    public string SkipLocked => IsPostgres ? " FOR UPDATE SKIP LOCKED" : "";
}

/// <summary>
/// The registry's metadata store: SQLite for the simple profile, Postgres for the large one (DESIGN-FROGPKG.md F3).
/// Every statement is portable SQL with <c>@name</c> parameters; times are Unix milliseconds in <c>BIGINT</c>s,
/// booleans <c>INTEGER</c>s, so both databases hold the same rows. Nothing here keeps state between calls: any number
/// of nodes can share one Postgres. Reads that may lag (public pages) can go to a replica (<see cref="ForReads"/>).
/// </summary>
public sealed class RegistryDb : IAsyncDisposable
{
    private readonly Func<DbConnection> _open;
    private readonly NpgsqlDataSource? _source;
    private readonly RegistryDb? _replica;
    private readonly SemaphoreSlim _sqliteWriter = new(1, 1);

    private RegistryDb(SqlDialect dialect, Func<DbConnection> open, NpgsqlDataSource? source, RegistryDb? replica, string display)
    {
        Dialect = dialect;
        _open = open;
        _source = source;
        _replica = replica;
        Display = display;
    }

    public SqlDialect Dialect { get; }

    /// <summary>Where the store is, without credentials, for logs and <c>/readyz</c>.</summary>
    public string Display { get; }

    /// <summary>The store public reads go to: the replica when one is configured, else this one.</summary>
    public RegistryDb ForReads => _replica ?? this;

    /// <summary>
    /// Opens a store from <c>sqlite:&lt;path&gt;</c> (or a plain path), or a Postgres URL or connection string
    /// (<c>postgres://user:pass@host/db</c>, <c>Host=…;Database=…</c>); <paramref name="readReplica"/> likewise.
    /// </summary>
    public static RegistryDb Open(string location, string? readReplica = null)
    {
        RegistryDb? replica = readReplica is null ? null : Open(readReplica);
        if (IsPostgres(location))
        {
            string connection = ToNpgsql(location);
            NpgsqlDataSource source = new NpgsqlDataSourceBuilder(connection).Build();
            NpgsqlConnectionStringBuilder parsed = new(connection);
            return new RegistryDb(SqlDialect.Postgres, () => source.CreateConnection(), source, replica,
                $"postgres://{parsed.Host}:{parsed.Port}/{parsed.Database}");
        }
        string path = location.StartsWith("sqlite:", StringComparison.Ordinal) ? location[7..] : location;
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string sqlite = new SqliteConnectionStringBuilder { DataSource = path, Pooling = true }.ToString();
        return new RegistryDb(SqlDialect.Sqlite, () => new SqliteConnection(sqlite), null, replica, "sqlite:" + path);
    }

    private static bool IsPostgres(string location) =>
        location.StartsWith("postgres://", StringComparison.Ordinal) || location.StartsWith("postgresql://", StringComparison.Ordinal) ||
        location.Contains("Host=", StringComparison.OrdinalIgnoreCase);

    /// <summary>A <c>postgres://user:pass@host:port/db?sslmode=require</c> URL as an Npgsql connection string.</summary>
    internal static string ToNpgsql(string location)
    {
        if (!location.Contains("://", StringComparison.Ordinal))
            return location;
        Uri uri = new(location);
        NpgsqlConnectionStringBuilder builder = new()
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/'),
        };
        if (uri.UserInfo.Length > 0)
        {
            string[] parts = uri.UserInfo.Split(':', 2);
            builder.Username = Uri.UnescapeDataString(parts[0]);
            if (parts.Length == 2)
                builder.Password = Uri.UnescapeDataString(parts[1]);
        }
        foreach (string pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] kv = pair.Split('=', 2);
            if (kv.Length == 2 && kv[0] == "sslmode")
                builder.SslMode = Enum.Parse<SslMode>(kv[1], ignoreCase: true);
        }
        return builder.ToString();
    }

    public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // ───────────────────────────── plumbing ─────────────────────────────

    private async Task<DbConnection> OpenAsync(CancellationToken cancellation)
    {
        DbConnection connection = _open();
        await connection.OpenAsync(cancellation).ConfigureAwait(false);
        if (!Dialect.IsPostgres)
        {
            await using DbCommand pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000;";
            await pragma.ExecuteNonQueryAsync(cancellation).ConfigureAwait(false);
        }
        return connection;
    }

    /// <summary>One unit of work in a transaction; on SQLite writers are also serialized in this process.</summary>
    public async Task<T> WriteAsync<T>(Func<Session, Task<T>> work, CancellationToken cancellation = default)
    {
        bool gated = !Dialect.IsPostgres;
        if (gated)
            await _sqliteWriter.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    await using DbConnection connection = await OpenAsync(cancellation).ConfigureAwait(false);
                    await using DbTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellation)
                        .ConfigureAwait(false);
                    T result = await work(new Session(this, connection, transaction, cancellation)).ConfigureAwait(false);
                    await transaction.CommitAsync(cancellation).ConfigureAwait(false);
                    return result;
                }
                catch (PostgresException exception) when (attempt < 5 && exception.SqlState is "40001" or "40P01")
                {
                    // Two nodes wrote the same rows at once; Postgres kept one. Run the unit again on the new state.
                    await Task.Delay(Random.Shared.Next(5, 20 * attempt), cancellation).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (gated)
                _sqliteWriter.Release();
        }
    }

    public Task WriteAsync(Func<Session, Task> work, CancellationToken cancellation = default) =>
        WriteAsync(async session =>
        {
            await work(session).ConfigureAwait(false);
            return true;
        }, cancellation);

    /// <summary>A read without a transaction.</summary>
    public async Task<T> ReadAsync<T>(Func<Session, Task<T>> work, CancellationToken cancellation = default)
    {
        await using DbConnection connection = await OpenAsync(cancellation).ConfigureAwait(false);
        return await work(new Session(this, connection, null, cancellation)).ConfigureAwait(false);
    }

    /// <summary>A connection and maybe a transaction, with the few helpers every query uses.</summary>
    public sealed class Session(RegistryDb db, DbConnection connection, DbTransaction? transaction, CancellationToken cancellation)
    {
        public SqlDialect Dialect => db.Dialect;

        public DbConnection Connection => connection;

        private DbCommand Command(string sql, object?[] parameters)
        {
            DbCommand command = connection.CreateCommand();
            command.CommandText = sql;
            command.Transaction = transaction;
            for (int index = 0; index + 1 < parameters.Length; index += 2)
            {
                DbParameter parameter = command.CreateParameter();
                parameter.ParameterName = (string)parameters[index]!;
                parameter.Value = parameters[index + 1] ?? DBNull.Value;
                command.Parameters.Add(parameter);
            }
            return command;
        }

        /// <summary>Runs a statement; parameters as name, value pairs: <c>"@name", value</c>.</summary>
        public async Task<int> ExecuteAsync(string sql, params object?[] parameters)
        {
            await using DbCommand command = Command(sql, parameters);
            return await command.ExecuteNonQueryAsync(cancellation).ConfigureAwait(false);
        }

        public async Task<object?> ScalarAsync(string sql, params object?[] parameters)
        {
            await using DbCommand command = Command(sql, parameters);
            object? value = await command.ExecuteScalarAsync(cancellation).ConfigureAwait(false);
            return value is DBNull ? null : value;
        }

        public async Task<List<T>> QueryAsync<T>(string sql, Func<DbDataReader, T> map, params object?[] parameters)
        {
            await using DbCommand command = Command(sql, parameters);
            await using DbDataReader reader = await command.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            List<T> rows = [];
            while (await reader.ReadAsync(cancellation).ConfigureAwait(false))
                rows.Add(map(reader));
            return rows;
        }

        public async Task<T?> FirstAsync<T>(string sql, Func<DbDataReader, T> map, params object?[] parameters) where T : class =>
            (await QueryAsync(sql, map, parameters).ConfigureAwait(false)).FirstOrDefault();
    }

    // ───────────────────────────── schema ─────────────────────────────

    /// <summary>
    /// The migrations, in order; each runs once, recorded in <c>schema_migrations</c>. On Postgres they run under an
    /// advisory lock, so nodes starting together do not race.
    /// </summary>
    private IReadOnlyList<string> Migrations() =>
    [
        $"""
        CREATE TABLE users (
          id {Dialect.Identity},
          name TEXT NOT NULL UNIQUE,
          display_name TEXT,
          password_hash TEXT,
          is_admin INTEGER NOT NULL DEFAULT 0,
          verified_at BIGINT,
          verified_by TEXT,
          disabled INTEGER NOT NULL DEFAULT 0,
          created_at BIGINT NOT NULL);
        CREATE TABLE sessions (
          id_hash TEXT PRIMARY KEY,
          user_id BIGINT NOT NULL REFERENCES users(id),
          csrf TEXT NOT NULL,
          created_at BIGINT NOT NULL,
          expires_at BIGINT NOT NULL);
        CREATE INDEX sessions_user ON sessions(user_id);
        CREATE TABLE api_tokens (
          id {Dialect.Identity},
          user_id BIGINT NOT NULL REFERENCES users(id),
          hash TEXT NOT NULL UNIQUE,
          label TEXT NOT NULL,
          scopes INTEGER NOT NULL,
          packages TEXT,
          created_at BIGINT NOT NULL,
          expires_at BIGINT,
          last_used_at BIGINT,
          revoked_at BIGINT);
        CREATE INDEX api_tokens_user ON api_tokens(user_id);
        CREATE TABLE signing_keys (
          id {Dialect.Identity},
          user_id BIGINT NOT NULL REFERENCES users(id),
          key_id TEXT NOT NULL UNIQUE,
          public_key TEXT NOT NULL,
          label TEXT,
          created_at BIGINT NOT NULL,
          revoked_at BIGINT);
        CREATE INDEX signing_keys_user ON signing_keys(user_id);
        CREATE TABLE packages (
          name TEXT PRIMARY KEY,
          kind TEXT NOT NULL,
          created_at BIGINT NOT NULL,
          updated_at BIGINT NOT NULL,
          latest TEXT,
          description TEXT,
          keywords TEXT,
          downloads BIGINT NOT NULL DEFAULT 0);
        CREATE INDEX packages_updated ON packages(updated_at);
        CREATE INDEX packages_downloads ON packages(downloads);
        CREATE TABLE package_owners (
          package TEXT NOT NULL REFERENCES packages(name),
          user_id BIGINT NOT NULL REFERENCES users(id),
          added_at BIGINT NOT NULL,
          PRIMARY KEY (package, user_id));
        CREATE INDEX package_owners_user ON package_owners(user_id);
        CREATE TABLE versions (
          package TEXT NOT NULL REFERENCES packages(name),
          version TEXT NOT NULL,
          integrity TEXT NOT NULL,
          size BIGINT NOT NULL,
          entry_json TEXT NOT NULL,
          published_at BIGINT NOT NULL,
          publisher_id BIGINT REFERENCES users(id),
          yanked INTEGER NOT NULL DEFAULT 0,
          yanked_at BIGINT,
          yanked_by BIGINT,
          readme TEXT,
          doc_status TEXT NOT NULL DEFAULT 'pending',
          downloads BIGINT NOT NULL DEFAULT 0,
          PRIMARY KEY (package, version));
        CREATE INDEX versions_published ON versions(published_at);
        CREATE TABLE dependencies (
          package TEXT NOT NULL,
          version TEXT NOT NULL,
          dependency TEXT NOT NULL,
          version_range TEXT NOT NULL,
          PRIMARY KEY (package, version, dependency));
        CREATE INDEX dependencies_target ON dependencies(dependency);
        CREATE TABLE reserved_names (
          name TEXT PRIMARY KEY,
          owner_id BIGINT REFERENCES users(id),
          reason TEXT NOT NULL,
          created_at BIGINT NOT NULL);
        CREATE TABLE audit_log (
          id {Dialect.Identity},
          at BIGINT NOT NULL,
          actor TEXT,
          action TEXT NOT NULL,
          target TEXT,
          detail TEXT,
          ip TEXT);
        CREATE INDEX audit_log_target ON audit_log(target);
        CREATE TABLE jobs (
          id {Dialect.Identity},
          kind TEXT NOT NULL,
          payload TEXT NOT NULL,
          status TEXT NOT NULL,
          attempts INTEGER NOT NULL DEFAULT 0,
          run_after BIGINT NOT NULL,
          locked_by TEXT,
          locked_at BIGINT,
          error TEXT,
          created_at BIGINT NOT NULL);
        CREATE INDEX jobs_ready ON jobs(status, run_after);
        CREATE TABLE rate_counters (
          bucket TEXT NOT NULL,
          window_start BIGINT NOT NULL,
          count INTEGER NOT NULL,
          PRIMARY KEY (bucket, window_start));
        CREATE TABLE downloads_daily (
          package TEXT NOT NULL,
          version TEXT NOT NULL,
          day INTEGER NOT NULL,
          count BIGINT NOT NULL,
          PRIMARY KEY (package, version, day));
        """,
        // 2: owners (Docs/FROGPKG.md, "Owners"). Packages are named owner.name; an owner is an account or an
        // organisation (one namespace for both); a verified domain is a badge on the owner; an old name is an alias.
        $"""
        CREATE TABLE organisations (
          id {Dialect.Identity},
          name TEXT NOT NULL UNIQUE,
          display_name TEXT,
          created_at BIGINT NOT NULL);
        CREATE TABLE organisation_members (
          organisation_id BIGINT NOT NULL REFERENCES organisations(id),
          user_id BIGINT NOT NULL REFERENCES users(id),
          role TEXT NOT NULL,
          added_at BIGINT NOT NULL,
          PRIMARY KEY (organisation_id, user_id));
        CREATE INDEX organisation_members_user ON organisation_members(user_id);
        CREATE TABLE owner_domains (
          owner TEXT PRIMARY KEY,
          domain TEXT NOT NULL,
          challenge TEXT NOT NULL,
          requested_at BIGINT NOT NULL,
          verified_at BIGINT,
          verified_by TEXT);
        CREATE TABLE package_aliases (
          alias TEXT PRIMARY KEY,
          target TEXT NOT NULL,
          created_at BIGINT NOT NULL,
          created_by TEXT);
        CREATE INDEX package_aliases_target ON package_aliases(target);
        """,
        // 3: the terminal commands of a package's latest release (Docs/PACKAGES.md, "Command-line tools"), their names
        // separated by spaces, for search and the cards; written with latest, empty until the package's next publish
        // or yank.
        """
        ALTER TABLE packages ADD COLUMN commands TEXT;
        """,
        // 4: AI skills (Docs/FROGPKG.md, "AI skills"). Each published skill's review as the rules made it, the reports
        // readers send about a skill, the quarantine of a skill (automatic or by an administrator), and the
        // notifications its owners get.
        $"""
        CREATE TABLE skill_reviews (
          package TEXT NOT NULL,
          version TEXT NOT NULL,
          skill TEXT NOT NULL,
          origin TEXT NOT NULL,
          sha256 TEXT NOT NULL,
          review_json TEXT NOT NULL,
          PRIMARY KEY (package, version, skill));
        CREATE TABLE skill_reports (
          id {Dialect.Identity},
          package TEXT NOT NULL,
          version TEXT NOT NULL,
          skill TEXT NOT NULL,
          reporter_id BIGINT NOT NULL REFERENCES users(id),
          reporter_created_at BIGINT NOT NULL,
          ip TEXT,
          reason TEXT NOT NULL,
          created_at BIGINT NOT NULL);
        CREATE UNIQUE INDEX skill_reports_once ON skill_reports(package, version, skill, reporter_id);
        CREATE INDEX skill_reports_reporter ON skill_reports(reporter_id, created_at);
        CREATE TABLE skill_quarantine (
          package TEXT NOT NULL,
          version TEXT NOT NULL,
          skill TEXT NOT NULL,
          reason TEXT NOT NULL,
          created_at BIGINT NOT NULL,
          created_by TEXT NOT NULL,
          released_at BIGINT,
          released_by TEXT,
          PRIMARY KEY (package, version, skill));
        CREATE TABLE notifications (
          id {Dialect.Identity},
          user_id BIGINT NOT NULL REFERENCES users(id),
          created_at BIGINT NOT NULL,
          kind TEXT NOT NULL,
          target TEXT NOT NULL,
          text TEXT NOT NULL,
          read_at BIGINT);
        CREATE INDEX notifications_user ON notifications(user_id, created_at);
        """,
    ];

    /// <summary>Brings the schema to the current version; safe to call from every node at start.</summary>
    public async Task MigrateAsync(CancellationToken cancellation = default)
    {
        await using DbConnection connection = await OpenAsync(cancellation).ConfigureAwait(false);
        if (!Dialect.IsPostgres)
        {
            await using DbCommand wal = connection.CreateCommand();
            wal.CommandText = "PRAGMA journal_mode=WAL;";
            await wal.ExecuteNonQueryAsync(cancellation).ConfigureAwait(false);
        }
        Session plain = new(this, connection, null, cancellation);
        if (Dialect.IsPostgres)
            await plain.ExecuteAsync("SELECT pg_advisory_lock(720101)").ConfigureAwait(false);
        try
        {
            await plain.ExecuteAsync("CREATE TABLE IF NOT EXISTS schema_migrations (version INTEGER PRIMARY KEY, applied_at BIGINT NOT NULL)")
                .ConfigureAwait(false);
            long applied = Convert.ToInt64(await plain.ScalarAsync("SELECT COALESCE(MAX(version), 0) FROM schema_migrations")
                .ConfigureAwait(false), CultureInfo.InvariantCulture);
            IReadOnlyList<string> migrations = Migrations();
            for (int index = (int)applied; index < migrations.Count; index++)
            {
                await using DbTransaction transaction = await connection.BeginTransactionAsync(cancellation).ConfigureAwait(false);
                Session session = new(this, connection, transaction, cancellation);
                foreach (string statement in migrations[index].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    await session.ExecuteAsync(statement).ConfigureAwait(false);
                await session.ExecuteAsync("INSERT INTO schema_migrations (version, applied_at) VALUES (@v, @t)",
                    "@v", index + 1, "@t", Now()).ConfigureAwait(false);
                await transaction.CommitAsync(cancellation).ConfigureAwait(false);
            }
        }
        finally
        {
            if (Dialect.IsPostgres)
                await plain.ExecuteAsync("SELECT pg_advisory_unlock(720101)").ConfigureAwait(false);
        }
        if (_replica is not null && !ReferenceEquals(_replica, this))
            return; // a replica follows the primary's schema
    }

    /// <summary>The schema version applied, for <c>/readyz</c>.</summary>
    public Task<long> SchemaVersionAsync(CancellationToken cancellation = default) =>
        ReadAsync(async session => Convert.ToInt64(await session.ScalarAsync("SELECT COALESCE(MAX(version), 0) FROM schema_migrations")
            .ConfigureAwait(false), CultureInfo.InvariantCulture), cancellation);

    /// <summary>
    /// A consistent copy of a SQLite store, taken while it serves (the online backup API), for the simple profile's
    /// backups to object storage. Postgres is backed up by its host (point-in-time recovery), not here.
    /// </summary>
    public async Task BackupToAsync(string destinationPath, CancellationToken cancellation = default)
    {
        if (Dialect.IsPostgres)
            throw new InvalidOperationException("Postgres is backed up by its host (point-in-time recovery), not by frogpkg.");
        await using DbConnection connection = await OpenAsync(cancellation).ConfigureAwait(false);
        string destination = new SqliteConnectionStringBuilder { DataSource = destinationPath, Pooling = false }.ToString();
        await using SqliteConnection target = new(destination);
        await target.OpenAsync(cancellation).ConfigureAwait(false);
        ((SqliteConnection)connection).BackupDatabase(target);
    }

    public async ValueTask DisposeAsync()
    {
        if (_source is not null)
            await _source.DisposeAsync().ConfigureAwait(false);
        if (_replica is not null)
            await _replica.DisposeAsync().ConfigureAwait(false);
        SqliteConnection.ClearAllPools();
        _sqliteWriter.Dispose();
    }
}

/// <summary>Reading helpers over a data reader that work the same on SQLite and Postgres.</summary>
internal static class Columns
{
    public static long Long(this DbDataReader reader, int ordinal) => Convert.ToInt64(reader.GetValue(ordinal), CultureInfo.InvariantCulture);

    public static long? LongOrNull(this DbDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : Convert.ToInt64(reader.GetValue(ordinal), CultureInfo.InvariantCulture);

    public static string? TextOrNull(this DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    public static bool Flag(this DbDataReader reader, int ordinal) => reader.Long(ordinal) != 0;

    public static DateTimeOffset Time(long milliseconds) => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
}
