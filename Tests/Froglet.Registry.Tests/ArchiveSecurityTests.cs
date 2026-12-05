using Froglet.ProjectSystem;
using System.Net;
using System.Text;
using Froglet.Packages;
using Froglet.Registry.Store;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// Hostile archives sent to the registry (class A): zip slip, bombs, lying sizes, too many entries, duplicates. Each
/// is refused with a 400 (never a 500), and nothing of it is stored.
/// </summary>
public sealed class ArchiveSecurityTests
{
    private static readonly byte[] Source = Encoding.UTF8.GetBytes("export fun f(): Int { return 1; }\n");

    public static TheoryData<string> EscapingNames =>
    [
        "../evil.flet", "../../etc/passwd", "/etc/passwd", "a/../../b.flet", "C:/windows/evil.flet", "C:evil.flet",
        "a\\..\\..\\evil.flet", "\\\\server\\share\\x", "a//b.flet", "./a.flet", "a/./b.flet",
        "nul\0.flet", "a/\u0001b.flet", "CON", "con.flet", "aux/x.flet", "COM1.txt", "lpt9", "a./b.flet", "a /b.flet", "a<b.flet", "a|b",
        "what?.flet", "star*.flet", "quote\".flet",
    ];

    [Theory]
    [MemberData(nameof(EscapingNames))]
    public async Task PathsThatLeaveThePackageAreRefused(string name)
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        byte[] archive = RegistryFixture.RawZip(($"{FletProjectManifest.DefaultFileName}", RegistryFixture.Manifest("evil")), ("evil.flet", Source),
            (name, Encoding.UTF8.GetBytes("pwned")));
        HttpResponseMessage response = await registry.PublishAsync(token, archive);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(await registry.Store.PackageAsync("evil"));
        Assert.Throws<FrogPackageException>(() => FrogArchive.ExtractTo(archive, Path.Combine(registry.Root, "x", "out")));
        Assert.False(File.Exists(Path.Combine(registry.Root, "evil.flet")));
        Assert.False(File.Exists(Path.Combine(registry.Root, "x", "evil.flet")));
    }

    [Fact]
    public async Task DuplicateEntriesAreRefusedEvenWhenTheyDifferOnlyByCase()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        byte[] archive = RegistryFixture.RawZip(($"{FletProjectManifest.DefaultFileName}", RegistryFixture.Manifest("dup")), ("dup.flet", Source),
            ("Dup.flet", Encoding.UTF8.GetBytes("export fun g(): Int { return 2; }")));
        Assert.Equal(HttpStatusCode.BadRequest, (await registry.PublishAsync(token, archive)).StatusCode);
    }

    [Fact]
    public async Task AnEntryThatLiesAboutItsSizeIsRefusedWhenRead()
    {
        // A small declared size over a large compressed payload: the classic zip bomb trick.
        byte[] archive = RegistryFixture.RawZip(($"{FletProjectManifest.DefaultFileName}", RegistryFixture.Manifest("bomb")), ("bomb.flet", Source),
            ("payload.txt", new byte[1024 * 1024]));
        byte[] lying = SetDeclaredSize(archive, "payload.txt", 10);
        Assert.NotEqual(archive, lying);
        // Never more than the declared size is written: either the read is refused, or it stops at the declared size.
        string target = Path.Combine(Path.GetTempPath(), "bomb-" + Guid.NewGuid().ToString("N"));
        try
        {
            FrogArchive.ExtractTo(lying, target);
            Assert.True(new FileInfo(Path.Combine(target, "payload.txt")).Length <= 10);
        }
        catch (FrogPackageException)
        {
            Assert.False(Directory.Exists(target));
        }
        finally
        {
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
        }
        try
        {
            IReadOnlyDictionary<string, string> texts = FrogArchive.ReadTextEntries(lying, _ => true, _ => 1 << 20, 1 << 22);
            Assert.True(texts["payload.txt"].Length <= 10);
        }
        catch (FrogPackageException)
        {
            // refused: as good
        }

        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        HttpResponseMessage response = await registry.PublishAsync(token, SetDeclaredSize(
            RegistryFixture.RawZip(($"{FletProjectManifest.DefaultFileName}", RegistryFixture.Manifest("bomb")), ("bomb.flet", new byte[1024 * 1024])), "bomb.flet", 10));
        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Created, response.StatusCode.ToString());
        if (response.StatusCode == HttpStatusCode.Created)
        {
            // Accepted as bytes (the registry stores what it got); the docs job reads no more than the declared size.
            await registry.RunJobsAsync();
            HttpResponseMessage model = await registry.Http.GetAsync("/docs/bomb/1.0.0/api.json");
            Assert.True(model.StatusCode != HttpStatusCode.OK || (await model.Content.ReadAsByteArrayAsync()).Length < 16 * 1024);
        }
    }

    [Fact]
    public void ABombDeclaringItsRealSizeIsRefusedBeforeAnythingIsUnpacked()
    {
        // 210 MiB of zeros compress to a few hundred kilobytes; the declared total is over the 200 MiB bound.
        byte[] archive = RegistryFixture.RawZip(($"{FletProjectManifest.DefaultFileName}", RegistryFixture.Manifest("bomb")), ("bomb.flet", Source),
            ("a.bin", new byte[110 * 1024 * 1024]), ("b.bin", new byte[100 * 1024 * 1024]));
        Assert.True(archive.Length < 2 * 1024 * 1024);
        string target = Path.Combine(Path.GetTempPath(), "bomb-" + Guid.NewGuid().ToString("N"));
        FrogPackageException refused = Assert.Throws<FrogPackageException>(() => FrogArchive.ExtractTo(archive, target));
        Assert.Contains("too large", refused.Message);
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public void ACorruptCentralDirectoryIsARefusalNotACrash()
    {
        // Regression (FuzzTests, seed 20261202): the entry count of the end record no longer matches the directory.
        byte[] archive = RegistryFixture.RawZip(($"{FletProjectManifest.DefaultFileName}", RegistryFixture.Manifest("corrupt")), ("corrupt.flet", Source));
        int end = archive.Length - 22; // the end-of-central-directory record, without comment
        Assert.Equal(0x06054b50u, BitConverter.ToUInt32(archive, end));
        archive[end + 10] = 7; // total entries
        archive[end + 8] = 7;  // entries on this disk
        Assert.Throws<FrogPackageException>(() => FrogArchive.ListEntries(archive));
        Assert.Throws<FrogPackageException>(() => FrogArchive.ReadManifestText(archive));
        Assert.Throws<FrogPackageException>(() => FrogFolderRegistry.Describe(archive, out _));
    }

    [Fact]
    public void TooManyEntriesAreRefused()
    {
        (string, byte[])[] entries = [($"{FletProjectManifest.DefaultFileName}", RegistryFixture.Manifest("many")), .. Enumerable.Range(0, FrogArchive.MaxEntries + 1)
            .Select(index => ($"f{index}.txt", Array.Empty<byte>()))];
        Assert.Throws<FrogPackageException>(() => FrogArchive.ListEntries(RegistryFixture.RawZip(entries)));
    }

    [Fact]
    public async Task AnArchiveOverTheLimitIsRefusedBeforeItIsRead()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        byte[] huge = new byte[FrogArchive.MaxArchiveBytes + 1];
        try
        {
            HttpResponseMessage response = await registry.PublishAsync(token, huge);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        }
        catch (HttpRequestException)
        {
            // The server answered 413 and closed the connection while the body was still being sent: refused as well.
        }
        Assert.Null(await registry.Store.PackageAsync("huge"));
    }

    [Fact]
    public async Task GarbageIsABadRequestNotAServerError()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        foreach (byte[] body in new[] { Array.Empty<byte>(), "PK\u0003\u0004"u8.ToArray(), Encoding.UTF8.GetBytes("not a zip"), new byte[4096] })
            Assert.Equal(HttpStatusCode.BadRequest, (await registry.PublishAsync(token, body)).StatusCode);
    }

    [Fact]
    public async Task InstallScriptsAndExecutablesAreNeitherRunNorMadeExecutable()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        string marker = Path.Combine(registry.Root, "ran");
        byte[] archive = registry.Archive("scripts", manifestExtra: $"postinstall touch {marker}\npreinstall touch {marker}",
            files: new Dictionary<string, string> { ["install.sh"] = $"#!/bin/sh\ntouch {marker}\n" });
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token, archive)).StatusCode);
        await registry.RunJobsAsync(); // docs read the archive: still nothing runs
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public void TheDocModelIsBoundedOnUntrustedArchives()
    {
        byte[] big = RegistryFixture.RawZip(($"{FletProjectManifest.DefaultFileName}", RegistryFixture.Manifest("big")),
            ("big.flet", Encoding.UTF8.GetBytes(new string('/', FrogDocModel.MaxModuleBytes + 1))));
        Assert.Throws<FrogPackageException>(() => FrogDocModel.FromArchive(big));
        (string, byte[])[] modules = [($"{FletProjectManifest.DefaultFileName}", RegistryFixture.Manifest("wide")),
            .. Enumerable.Range(0, FrogDocModel.MaxModules + 1).Select(index => ($"wide/m{index}.flet", Source))];
        Assert.Throws<FrogPackageException>(() => FrogDocModel.FromArchive(RegistryFixture.RawZip(modules)));
    }

    /// <summary>Rewrites the uncompressed size an entry declares, in its local header and the central directory.</summary>
    internal static byte[] SetDeclaredSize(byte[] zip, string name, uint size)
    {
        byte[] copy = (byte[])zip.Clone();
        byte[] nameBytes = Encoding.UTF8.GetBytes(name);
        for (int offset = 0; offset + 46 < copy.Length; offset++)
        {
            uint signature = BitConverter.ToUInt32(copy, offset);
            if (signature == 0x04034b50 && Matches(copy, offset + 30, BitConverter.ToUInt16(copy, offset + 26), nameBytes))
                BitConverter.TryWriteBytes(copy.AsSpan(offset + 22), size);
            else if (signature == 0x02014b50 && Matches(copy, offset + 46, BitConverter.ToUInt16(copy, offset + 28), nameBytes))
                BitConverter.TryWriteBytes(copy.AsSpan(offset + 24), size);
        }
        return copy;

        static bool Matches(byte[] data, int start, int length, byte[] expected) =>
            length == expected.Length && start + length <= data.Length && data.AsSpan(start, length).SequenceEqual(expected);
    }
}
