using Froglet.Packages;
using Froglet.Registry.Docs;
using Froglet.Registry.Store;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Froglet.Registry;

/// <summary>
/// The background work of a node: jobs from the shared <c>jobs</c> table (docs, the static mirror), the batched
/// download counts, the purge of expired sessions and counters, and — for the simple profile — backups of the SQLite
/// store to the blob store. Any node may run it; a job is claimed by one node at a time and taken over when its node
/// dies (the lease).
/// </summary>
public sealed class Worker(RegistryService registry, DocBuilder docs, ILogger<Worker> log) : BackgroundService
{
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    private DateTimeOffset _lastFlush = DateTimeOffset.UtcNow;
    private DateTimeOffset _lastPurge = DateTimeOffset.MinValue;
    private DateTimeOffset _lastBackup = DateTimeOffset.UtcNow;

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            bool worked = false;
            try
            {
                if (registry.Options.Worker)
                    worked = await RunOneJobAsync(stopping).ConfigureAwait(false);
                await PeriodicAsync(stopping).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                log.LogError(exception, "Background work failed; retrying.");
            }
            if (!worked)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(500), stopping).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        await registry.FlushDownloadsAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Claims and runs one job; false when there was none.</summary>
    public async Task<bool> RunOneJobAsync(CancellationToken cancellation = default)
    {
        Job? job = await registry.Repository.ClaimJobAsync(registry.Options.NodeName, Lease, cancellation).ConfigureAwait(false);
        if (job is null)
            return false;
        try
        {
            await RunAsync(job, cancellation).ConfigureAwait(false);
            await registry.Repository.FinishJobAsync(job.Id, cancellation).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            log.LogWarning("Job {Kind} {Payload} failed (attempt {Attempt}): {Message}", job.Kind, job.Payload, job.Attempts, exception.Message);
            await registry.Repository.FailJobAsync(job.Id, job.Attempts, exception.Message, cancellation).ConfigureAwait(false);
            if (job.Kind == "docs" && Split(job.Payload) is ({ } name, { } version) && job.Attempts >= 5)
                await registry.Repository.SetDocStatusAsync(name, version, "failed", cancellation).ConfigureAwait(false);
        }
        return true;
    }

    /// <summary>Runs every job that is due, for tests and <c>frogpkg admin jobs</c>.</summary>
    public async Task<int> DrainAsync(CancellationToken cancellation = default)
    {
        int count = 0;
        while (await RunOneJobAsync(cancellation).ConfigureAwait(false))
            count++;
        return count;
    }

    private async Task RunAsync(Job job, CancellationToken cancellation)
    {
        switch (job.Kind)
        {
            case "docs" when Split(job.Payload) is ({ } name, { } version):
                await docs.BuildAsync(name, version, cancellation).ConfigureAwait(false);
                break;
            case "mirror":
                await MirrorAsync(job.Payload, cancellation).ConfigureAwait(false);
                break;
            default:
                throw new InvalidOperationException($"Unknown job '{job.Kind}'.");
        }
    }

    /// <summary>
    /// Writes protocol v1's read side into the blob store: the package index at <c>v1/packages/&lt;name&gt;</c> and the
    /// archives at <c>v1/packages/&lt;name&gt;/&lt;version&gt;.zip</c>. A CDN in front of the bucket then serves
    /// <c>frog install</c> even with every node down; frog checks every archive against the SHA-256 in the index.
    /// </summary>
    private async Task MirrorAsync(string name, CancellationToken cancellation)
    {
        if (!registry.Options.StaticMirror)
            return;
        FrogPackageIndex? index = await registry.IndexAsync(name, cancellation).ConfigureAwait(false);
        if (index is null)
            return;
        foreach (FrogPublishedVersion version in index.Versions)
        {
            string key = BlobKeys.Archive(name, version.Version);
            if (await registry.Blobs.ExistsAsync(key, cancellation).ConfigureAwait(false))
                continue;
            byte[] archive = await registry.Blobs.GetAsync(RegistryService.ArchiveKey(version.Integrity), cancellation).ConfigureAwait(false) ??
                throw new InvalidOperationException($"The archive of {name} {version.Version} is missing.");
            await registry.Blobs.PutAsync(key, archive, "application/zip", BlobCache.Immutable, cancellation).ConfigureAwait(false);
        }
        await registry.Blobs.PutAsync(BlobKeys.Index(name), FrogJson.Serialize(index), "application/json; charset=utf-8", BlobCache.Short,
            cancellation).ConfigureAwait(false);
    }

    private async Task PeriodicAsync(CancellationToken cancellation)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (now - _lastFlush > TimeSpan.FromSeconds(30))
        {
            _lastFlush = now;
            await registry.FlushDownloadsAsync(cancellation).ConfigureAwait(false);
        }
        if (now - _lastPurge > TimeSpan.FromHours(1))
        {
            _lastPurge = now;
            await registry.Repository.PurgeExpiredAsync(cancellation).ConfigureAwait(false);
        }
        if (registry.Options.BackupEvery is { } every && now - _lastBackup > every && !registry.Repository.Db.Dialect.IsPostgres)
        {
            _lastBackup = now;
            string key = await BackupAsync(registry, cancellation).ConfigureAwait(false);
            log.LogInformation("Backed the store up to {Key}.", key);
        }
    }

    /// <summary>Copies the SQLite store, consistently, to <c>backups/registry-&lt;time&gt;.db</c> in the blob store.</summary>
    public static async Task<string> BackupAsync(RegistryService registry, CancellationToken cancellation = default)
    {
        string temporary = Path.Combine(Path.GetTempPath(), "frogpkg-backup-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            await registry.Repository.Db.BackupToAsync(temporary, cancellation).ConfigureAwait(false);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            string key = BlobKeys.Backup(DateTimeOffset.UtcNow);
            await registry.Blobs.PutAsync(key, await File.ReadAllBytesAsync(temporary, cancellation).ConfigureAwait(false),
                "application/vnd.sqlite3", BlobCache.Private, cancellation).ConfigureAwait(false);
            return key;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static (string?, string?) Split(string payload)
    {
        int at = payload.IndexOf('@');
        return at <= 0 ? (null, null) : (payload[..at], payload[(at + 1)..]);
    }
}
