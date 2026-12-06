using System.Net;
using System.Text;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Registry.Security;
using Froglet.Registry.Store;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>Ed25519 signatures end to end (registry and client), and who may take which name.</summary>
public sealed class SignatureAndNameTests
{
    private const string Integrity = "sha256:0000000000000000000000000000000000000000000000000000000000000000";

    [Fact]
    public void ASignatureBindsNameVersionAndBytes()
    {
        (byte[] seed, byte[] publicKey) = FrogSignatures.Generate();
        FrogSignature signature = FrogSignatures.Sign(seed, "json", "1.0.0", Integrity);
        Assert.True(FrogSignatures.Verify(signature, "json", "1.0.0", Integrity));
        Assert.Equal(FrogSignatures.Fingerprint(publicKey), signature.KeyId);
        Assert.Matches("^ed25519:[0-9a-f]{40}$", signature.KeyId);
        Assert.False(FrogSignatures.Verify(signature, "jsonx", "1.0.0", Integrity));            // replayed on another package
        Assert.False(FrogSignatures.Verify(signature, "json", "1.0.1", Integrity));             // or another version
        Assert.False(FrogSignatures.Verify(signature, "json", "1.0.0", Integrity[..^1] + "1"));  // or other bytes
        (byte[] other, byte[] otherKey) = FrogSignatures.Generate();
        Assert.False(FrogSignatures.Verify(signature with { PublicKey = Convert.ToBase64String(otherKey) }, "json", "1.0.0", Integrity));
        Assert.False(FrogSignatures.Verify(signature with { PublicKey = Convert.ToBase64String(otherKey), KeyId = FrogSignatures.Fingerprint(otherKey) },
            "json", "1.0.0", Integrity));
        byte[] value = Convert.FromBase64String(signature.Value);
        value[10] ^= 1;
        Assert.False(FrogSignatures.Verify(signature with { Value = Convert.ToBase64String(value) }, "json", "1.0.0", Integrity));
        Assert.False(FrogSignatures.Verify(signature with { Algorithm = "rsa" }, "json", "1.0.0", Integrity));
        // A valid key and signature presented under another key id: the id frog pins must be the key's own (mutant M7).
        Assert.False(FrogSignatures.Verify(signature with { KeyId = "ed25519:" + new string('0', 40) }, "json", "1.0.0", Integrity));
        Assert.False(FrogSignatures.Verify(signature with { Value = "!!" }, "json", "1.0.0", Integrity));
        Assert.False(FrogSignatures.Verify(null, "json", "1.0.0", Integrity));
        Assert.Equal(signature, FrogSignatures.FromHeader(FrogSignatures.ToHeader(signature)));
        _ = other;
    }

    [Theory]
    [InlineData("")]
    [InlineData("keyid=a")]
    [InlineData("keyid=a, pub=b")]
    [InlineData("keyid=a, pub=b, sig=c, sig=d")]
    [InlineData("keyid=a, pub=b, sig=c, extra=d")]
    [InlineData("garbage")]
    public void MalformedSignatureHeadersAreRefused(string header) => Assert.Null(FrogSignatures.FromHeader(header));

    [Fact]
    public void PrivateKeysAreReadableByTheirOwnerOnly()
    {
        string path = Path.Combine(Path.GetTempPath(), "key-" + Guid.NewGuid().ToString("N"), "default.ed25519");
        (byte[] seed, _) = FrogSignatures.Generate();
        FrogSignatures.WritePrivateKey(path, seed);
        Assert.Equal(seed, FrogSignatures.ParsePrivateKey(File.ReadAllText(path)));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        Assert.Throws<FrogPackageException>(() => FrogSignatures.WritePrivateKey(path, seed)); // never overwritten
        Assert.Throws<FrogPackageException>(() => FrogSignatures.ParsePrivateKey("not a key"));
        Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
    }

    [Fact]
    public async Task OnceAPublisherHasAKeyOnlySignedPublishesWithTheirKeysPass()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 100);
        User alice = await registry.UserAsync("alice");
        User bob = await registry.UserAsync("bob");
        string token = await registry.TokenAsync(alice);
        (byte[] seed, byte[] publicKey) = FrogSignatures.Generate();
        (byte[] bobSeed, byte[] bobKey) = FrogSignatures.Generate();
        (byte[] strangerSeed, _) = FrogSignatures.Generate();
        using FrogHttpRegistry client = registry.Client();
        await client.RegisterKeyAsync(Convert.ToBase64String(publicKey), "laptop", token);
        await registry.Registry.AddKeyAsync(bob, Convert.ToBase64String(bobKey), null, null);

        byte[] archive = registry.Archive("greet");
        string integrity = FrogArchive.Integrity(archive);
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(token, archive)).StatusCode);                  // unsigned: a stolen token alone
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(token, archive,
            FrogSignatures.Sign(strangerSeed, "greet", "1.0.0", integrity))).StatusCode);                                   // an unregistered key
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(token, archive,
            FrogSignatures.Sign(bobSeed, "greet", "1.0.0", integrity))).StatusCode);                                        // someone else's key
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(token, archive,
            FrogSignatures.Sign(seed, "greet", "1.0.1", integrity))).StatusCode);                                           // for another version
        using HttpRequestMessage malformed = new(HttpMethod.Put, "v1/packages") { Content = new ByteArrayContent(archive) };
        malformed.Headers.Authorization = new("Bearer", token);
        malformed.Headers.TryAddWithoutValidation(FrogSignatures.Header, "keyid=x");
        Assert.Equal(HttpStatusCode.BadRequest, (await registry.Http.SendAsync(malformed)).StatusCode);

        FrogPublishedVersion published = await FrogPublisher.PublishSignedAsync(
            new FrogPublisher.FrogPackPreview("greet", "1.0.0", archive, integrity, [], []), client, token, seed);
        Assert.Equal(FrogSignatures.Fingerprint(publicKey), published.Signature!.KeyId);
        FrogPublishedVersion indexed = (await client.GetIndexAsync("greet"))!.Find("1.0.0")!;
        Assert.True(FrogSignatures.Verify(indexed.Signature, "greet", "1.0.0", indexed.Integrity));
        Assert.Contains("signature valid", await registry.Http.GetStringAsync("/packages/greet"));

        await registry.Store.RevokeKeyAsync(alice.Id, FrogSignatures.Fingerprint(publicKey));
        byte[] next = registry.Archive("greet", "1.1.0");
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token, next)).StatusCode); // no active key left: unsigned again
        Assert.Contains("revoked", await registry.Http.GetStringAsync("/packages/greet/1.0.0"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await registry.Http.PostAsync("api/v2/me/keys", null)).StatusCode);
        await Assert.ThrowsAsync<FrogPackageException>(() => client.RegisterKeyAsync("not a key", null, token));
        await Assert.ThrowsAsync<FrogPublishConflictException>(() => client.RegisterKeyAsync(Convert.ToBase64String(bobKey), null, token));
    }

    [Fact]
    public async Task FrogChecksSignaturesAndPinsTheSignerInTheLock()
    {
        string root = Path.Combine(Path.GetTempPath(), "frog-sign-" + Guid.NewGuid().ToString("N"));
        try
        {
            FrogFolderRegistry folder = new(Path.Combine(root, "registry")) { Clock = () => DateTimeOffset.UtcNow.AddDays(-2) };
            (byte[] alice, _) = FrogSignatures.Generate();
            (byte[] mallory, _) = FrogSignatures.Generate();
            await PublishAsync(folder, root, "lib", "1.0.0", alice);
            string project = Path.Combine(root, "app");
            Directory.CreateDirectory(project);
            File.WriteAllText(Path.Combine(project, $"{FletProjectManifest.DefaultFileName}"), "name app\nversion 0.1.0\ndependency lib ^1.0.0\n");
            File.WriteAllText(Path.Combine(project, "main.flet"), "print(1);\n");

            await InstallAsync(project, folder);
            FletLockedLibrary locked = FrogProject.Load(project).ReadLock()!.Find("lib")!;
            Assert.Matches("^ed25519:[0-9a-f]{40}$", locked.Signer);
            Assert.Contains("\"signer\": \"ed25519:", File.ReadAllText(Path.Combine(project, "frog.lock")));

            // A new version signed by another key: refused, then accepted when the user says so.
            await PublishAsync(folder, root, "lib", "1.1.0", mallory);
            FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() => InstallAsync(project, folder, update: true));
            Assert.Contains("signing key changed", refused.Message);
            Assert.Equal("1.0.0", FrogProject.Load(project).ReadLock()!.Find("lib")!.Version); // nothing changed
            await InstallAsync(project, folder, update: true, allowSignerChange: true);
            Assert.NotEqual(locked.Signer, FrogProject.Load(project).ReadLock()!.Find("lib")!.Signer);

            // Unsigned after signed: refused the same way.
            await PublishAsync(folder, root, "lib", "1.2.0", null);
            Assert.Contains("no longer signed", (await Assert.ThrowsAsync<FrogPackageException>(() => InstallAsync(project, folder, update: true))).Message);

            // A signature that does not verify (the index tampered with) is refused even with the flag.
            string indexPath = Path.Combine(root, "registry", "packages", "lib", "index.json");
            FrogPackageIndex original = FrogJson.ReadIndex(File.ReadAllBytes(indexPath));
            FrogPublishedVersion target = original.Find("1.1.0")!;
            byte[] value = Convert.FromBase64String(target.Signature!.Value);
            value[0] ^= 0xff;
            FrogPackageIndex tampered = original with
            {
                Versions = original.Versions.Select(version => version.Version == "1.1.0"
                    ? version with { Signature = version.Signature! with { Value = Convert.ToBase64String(value) } }
                    : version).ToArray()
            };
            File.WriteAllBytes(indexPath, FrogJson.Serialize(tampered));
            Directory.Delete(Path.Combine(project, ".frog"), recursive: true);
            File.Delete(Path.Combine(project, "frog.lock"));
            File.WriteAllText(Path.Combine(project, $"{FletProjectManifest.DefaultFileName}"), "name app\nversion 0.1.0\ndependency lib 1.1.0\n");
            Assert.Contains("is invalid", (await Assert.ThrowsAsync<FrogPackageException>(() =>
                InstallAsync(project, folder, allowSignerChange: true))).Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ALockWithAMalformedSignerIsRefused()
    {
        string good = """
            {"formatVersion": 1, "requires": {"lib": "^1.0.0"}, "packages": {"lib": {"version": "1.0.0",
             "integrity": "sha256:0000000000000000000000000000000000000000000000000000000000000000", "dependencies": {},
             "signer": "SIGNER"}}}
            """;
        Assert.NotNull(FletDependencyLock.Read(Encoding.UTF8.GetBytes(good.Replace("SIGNER", "ed25519:" + new string('a', 40))), out _));
        foreach (string bad in new[] { "ed25519:" + new string('A', 40), "rsa:" + new string('a', 44), "ed25519:short", "" })
            Assert.Null(FletDependencyLock.Read(Encoding.UTF8.GetBytes(good.Replace("SIGNER", bad)), out _));
    }

    private static async Task PublishAsync(FrogFolderRegistry registry, string root, string name, string version, byte[]? key)
    {
        string folder = Path.Combine(root, "src", name + version);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, $"{FletProjectManifest.DefaultFileName}"), $"name {name}\nversion {version}\nlicense MIT\n");
        File.WriteAllText(Path.Combine(folder, name + ".flet"), "export fun one(): Int { return 1; }\n");
        byte[] archive = FrogArchive.Pack(folder);
        FrogSignature? signature = key is null ? null : FrogSignatures.Sign(key, name, version, FrogArchive.Integrity(archive));
        await registry.PublishAsync(archive, null, signature);
    }

    private static Task<FrogInstallReport> InstallAsync(string project, IFrogRegistry registry, bool update = false, bool allowSignerChange = false) =>
        FrogInstaller.InstallAsync(new FrogInstallRequest
        {
            Project = FrogProject.Load(project),
            Registry = registry,
            Cache = new FrogCache(Path.Combine(project, "..", "cache")),
            Update = update ? [] : null,
            AllowSignerChange = allowSignerChange,
        });

    // ───────────────────────────── names ─────────────────────────────

    [Fact]
    public async Task ReservedNamesAndPrefixesNeedAnAdministratorsGrant()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 100);
        User alice = await registry.UserAsync("alice");
        string token = await registry.TokenAsync(alice);
        foreach (string name in new[] { "lilyframe", "lilyframe_auth", "frog_tools", "froglet_std", "frogpkg" })
            Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(token, registry.Archive(name))).StatusCode);
        // 'std' is the language's own owner: not a package name at all, so the archive itself is refused.
        Assert.Equal(HttpStatusCode.BadRequest, (await registry.PublishAsync(token, registry.Archive("std", docs: false))).StatusCode);
        await registry.Store.ReserveAsync("lilyframe_auth", alice.Id, "D21: official plugin");
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token, registry.Archive("lilyframe_auth"))).StatusCode);
        await registry.Store.ReserveAsync("brand", null, "trademark");
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(token, registry.Archive("brand"))).StatusCode);
        string admin = await registry.TokenAsync(await registry.UserAsync("root", admin: true));
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(admin, registry.Archive("froglet_std"))).StatusCode);
    }

    [Fact]
    public async Task APrefixReservationGivesAFamilyOfNamesToOnePublisher()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 100);
        User alice = await registry.UserAsync("alice");
        string aliceToken = await registry.TokenAsync(alice);
        User bob = await registry.UserAsync("bob");
        string bobToken = await registry.TokenAsync(bob);
        await registry.Store.ReserveAsync("frog_*", alice.Id, "the project's packages");
        await registry.Store.ReserveAsync("lilyframe*", alice.Id, "the project's packages");
        await registry.Store.ReserveAsync("acme*", alice.Id, "a brand of alice");
        await registry.Store.ReserveAsync("frog_bob*", bob.Id, "a narrower grant");

        // The holder takes names under its prefixes, built-in reserved ones included, and the bare name before a '*'.
        foreach (string name in new[] { "frog_gpu", "lilyframe", "lilyframe_webview", "acme", "acme_tools" })
            Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(aliceToken, registry.Archive(name))).StatusCode);
        // Anyone else is refused there, even outside the built-in prefixes, and an administrator too.
        HttpResponseMessage refused = await registry.PublishAsync(bobToken, registry.Archive("acme_rockets"));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("a brand of alice", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(bobToken, registry.Archive("frog_sound"))).StatusCode);
        string admin = await registry.TokenAsync(await registry.UserAsync("root", admin: true));
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(admin, registry.Archive("acme_admin"))).StatusCode);
        // The longest prefix wins, and a prefix holds only the names that start with it.
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(bobToken, registry.Archive("frog_bobcat"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(aliceToken, registry.Archive("frog_bobsled"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(bobToken, registry.Archive("ac"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(bobToken, registry.Archive("printer"))).StatusCode);
        // An exact reservation is not a prefix.
        await registry.Store.ReserveAsync("brand", null, "trademark");
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(bobToken, registry.Archive("brandy"))).StatusCode);
        // An exact reservation beats a prefix, even one with the same stem.
        await registry.Store.ReserveAsync("zeta*", alice.Id, "a family of alice");
        await registry.Store.ReserveAsync("zeta", bob.Id, "bob's own");
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(aliceToken, registry.Archive("zeta"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(bobToken, registry.Archive("zeta"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(aliceToken, registry.Archive("zeta_tools"))).StatusCode);
        // froglet_* was never granted: still the project's alone.
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(aliceToken, registry.Archive("froglet_std"))).StatusCode);
    }

    [Theory]
    [InlineData("frog_*", true)]
    [InlineData("lilyframe*", true)]
    [InlineData("frog_gpu", true)]
    [InlineData("a", true)]
    [InlineData("*", false)]
    [InlineData("", false)]
    [InlineData("frog*_", false)]
    [InlineData("_frog*", false)]
    [InlineData("1frog*", false)]
    [InlineData("Frog_*", false)]
    [InlineData("frog-*", false)]
    [InlineData("frog**", false)]
    public void TheAdministratorReservesANameOrAPrefixNeverEverything(string name, bool reservable) =>
        Assert.Equal(reservable, FrogpkgCli.IsReservableName(name));

    [Fact]
    public void AReservedNameOrPrefixHasAtMostSixtyFourCharacters()
    {
        Assert.True(FrogpkgCli.IsReservableName(new string('a', 64) + "*"));
        Assert.False(FrogpkgCli.IsReservableName(new string('a', 65)));
    }

    [Fact]
    public async Task OnlyOwnersPublishAndConfusableNamesAreRefusedToOthers()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 100);
        string alice = await registry.TokenAsync(await registry.UserAsync("alice"));
        string bob = await registry.TokenAsync(await registry.UserAsync("bob"));
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(alice, registry.Archive("parser"))).StatusCode);
        HttpResponseMessage takeover = await registry.PublishAsync(bob, registry.Archive("parser", "2.0.0"));
        Assert.Equal(HttpStatusCode.Forbidden, takeover.StatusCode);
        Assert.Contains("belongs to alice", await takeover.Content.ReadAsStringAsync());
        foreach (string squat in new[] { "parsre", "parserr", "parse", "pars3r", "parsar", "pa_rser" })
        {
            HttpResponseMessage response = await registry.PublishAsync(bob, registry.Archive(squat));
            if (FrogNames.AreConfusable(squat, "parser"))
                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(bob, registry.Archive("parsre"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(alice, registry.Archive("parsers"))).StatusCode); // alice's own family
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(bob, registry.Archive("printer"))).StatusCode);
    }
}
