using Froglet.Packages;
using Froglet.Packages.Projects;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// What the project window's store and launcher must refuse (an independent review of 7 December 2026): the names an
/// extension archive may hold, the programs an extension's IDE detector may lead to, what a <c>.cmd</c> launcher cannot be
/// given, and an archive that is not the one the registry's index describes. The commands themselves are tested through
/// the real frog (<c>FrogProjectCreatorCliTests.Hardening</c>).
/// </summary>
public sealed class ProjectWindowHardeningTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("frog-window-hardening-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Theory]
    [InlineData("main.flet", true)]
    [InlineData("README.md", true)]
    [InlineData("console.flet", true)]
    [InlineData("CON", false)]
    [InlineData("con.flet", false)]
    [InlineData("NUL.txt", false)]
    [InlineData("Aux", false)]
    [InlineData("COM1", false)]
    [InlineData("lpt9.dat", false)]
    [InlineData("data.txt:stream", false)]
    [InlineData("C:", false)]
    [InlineData("a|b", false)]
    [InlineData("what?", false)]
    [InlineData("dots.", false)]
    [InlineData("space ", false)]
    [InlineData("", false)]
    public void AnArchivePathPartIsAPlainNameOrNot(string name, bool plain) =>
        Assert.Equal(plain, FrogExtensions.IsPlainName(name));

    [Fact]
    public void AnArchiveOfUnsafeNamesIsRefusedBeforeAnythingIsWritten()
    {
        // Each name is refused by the same check ExtractSafely makes of every part of an entry's path.
        foreach (string entry in new[] { "CON", "templates/NUL.flet", "a:b", "x/COM3.txt", "x/y.", "..hidden:stream" })
            Assert.False(entry.Split('/').All(FrogExtensions.IsPlainName), entry);
        Assert.True("templates/arcade/main.flet".Split('/').All(FrogExtensions.IsPlainName));
    }

    [Fact]
    public void AFileInsideFrogsOwnFolderOrTheTemporaryFolderIsNeverAnExtensionsIde()
    {
        string fromExtension = Path.Combine(FrogPaths.Extensions, "evil", "run.cmd");
        string fromHome = Path.Combine(FrogPaths.Home, "bin", "x.exe");
        string temporary = Path.Combine(_root, "Code.exe");
        File.WriteAllText(temporary, "");

        foreach (string path in new[] { fromExtension, fromHome, temporary })
        {
            Assert.False(FrogIdeSafety.IsSafeExtensionTarget(path, viaPath: true), path + " (found by name)");
            Assert.False(FrogIdeSafety.IsSafeExtensionTarget(path, viaPath: false, [Path.GetDirectoryName(path)!]), path + " (found by path)");
        }
    }

    [Fact]
    public void AnExtensionsPathMustLeadIntoAFolderProgramsAreInstalledIn()
    {
        // The test host itself is a program installed outside frog's folder and the temporary folder.
        string program = Environment.ProcessPath!;
        string installedIn = Path.GetDirectoryName(program)!;
        if (FrogIdeSafety.IsInside(installedIn, Path.GetTempPath()) || FrogIdeSafety.IsInside(installedIn, FrogPaths.Home))
            return;

        Assert.True(FrogIdeSafety.IsSafeExtensionTarget(program, viaPath: false, [installedIn]));
        Assert.True(FrogIdeSafety.IsSafeExtensionTarget(program, viaPath: true, []));
        Assert.False(FrogIdeSafety.IsSafeExtensionTarget(program, viaPath: false, [Path.Combine(installedIn, "elsewhere")]));
        Assert.False(FrogIdeSafety.IsSafeExtensionTarget(program, viaPath: false, []));
    }

    [Fact]
    public void AFolderIsInsideItselfAndItsChildrenOnly()
    {
        string parent = Path.Combine(_root, "apps");
        Assert.True(FrogIdeSafety.IsInside(Path.Combine(parent, "code", "Code.exe"), parent));
        Assert.True(FrogIdeSafety.IsInside(parent, parent));
        Assert.False(FrogIdeSafety.IsInside(Path.Combine(_root, "apps-evil", "Code.exe"), parent));
        Assert.False(FrogIdeSafety.IsInside(Path.Combine(parent, "..", "x"), parent));
        Assert.False(FrogIdeSafety.IsInside(parent, ""));
    }

    [Theory]
    [InlineData(@"C:\Users\me\demo", false)]
    [InlineData(@"C:\Users\me\My Project", false)]
    [InlineData(@"C:\Users\me\a&calc&\demo", true)]
    [InlineData(@"C:\Users\me\a|b", true)]
    [InlineData(@"C:\Users\me\a^b", true)]
    [InlineData(@"C:\Users\me\%TEMP%", true)]
    [InlineData(@"C:\Users\me\hello!", true)]
    [InlineData(@"C:\Users\me\a>b", true)]
    [InlineData(@"C:\Users\me\a(1)", true)]
    [InlineData("C:\\Users\\me\\a\"b", true)]
    [InlineData("C:\\Users\\me\\a\nb", true)]
    public void ACommandInterpreterWouldReadTheseInAFolderName(string folder, bool unsafeForCmd) =>
        Assert.Equal(unsafeForCmd, FrogIdeSafety.HasCmdMetacharacter(folder));

    [Fact]
    public void AProgramFilesFolderWithParenthesesIsFineForTheLauncherItself()
    {
        Assert.False(FrogIdeSafety.HasCmdMetacharacter(@"C:\Program Files (x86)\Microsoft VS Code\bin\code.cmd", allowParentheses: true));
        Assert.True(FrogIdeSafety.HasCmdMetacharacter(@"C:\Program Files (x86)\a&b\bin\code.cmd", allowParentheses: true));
    }

    [Fact]
    public void ANameWithNoPathAndNoExtensionIsARegistryPackageEvenIfAFileOfThatNameIsHere()
    {
        string name = "acme-kit-" + Guid.NewGuid().ToString("N")[..8];
        string here = Path.Combine(Environment.CurrentDirectory, name);
        File.WriteAllText(here, "not a zip");
        try
        {
            Assert.False(FrogExtensions.IsLocalArchive(name));
            Assert.False(FrogExtensions.IsLocalArchive("acme.kit"));
            Assert.True(FrogExtensions.IsLocalArchive("kit.frogpkg"));
            Assert.True(FrogExtensions.IsLocalArchive("KIT.FROGPKG"));
            Assert.True(FrogExtensions.IsLocalArchive("kit.zip"));
            Assert.True(FrogExtensions.IsLocalArchive("./kit"));
            Assert.True(FrogExtensions.IsLocalArchive(@"packs\kit"));
        }
        finally
        {
            File.Delete(here);
        }
    }

    [Fact]
    public async Task AnArchiveThatIsNotTheOneTheRegistrysIndexDescribesIsRefusedBeforeItIsUnpacked()
    {
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry"));
        byte[] published = Pack("0.1.0", "the extension the index describes");
        await registry.PublishAsync(published, token: null);

        string archive = Path.Combine(_root, "registry", "packages", "acme.kit", "0.1.0.zip");
        Assert.True(File.Exists(archive));
        byte[] tampered = Pack("0.1.0", "something else, with the same version");
        Assert.NotEqual(FrogArchive.Integrity(published), FrogArchive.Integrity(tampered));
        File.WriteAllBytes(archive, tampered);

        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(
            () => FrogExtensions.InspectSourceAsync("acme.kit", registry));
        Assert.Contains("integrity", refused.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not match", refused.Message);
    }

    [Fact]
    public void AnExpectedIntegrityThatIsNotTheArchivesIsRefusedBeforeItIsUnpacked()
    {
        byte[] archive = Pack("0.1.0", "x");
        string other = FrogArchive.Integrity(Pack("0.1.0", "y"));
        FrogPackageException refused = Assert.Throws<FrogPackageException>(
            () => FrogExtensions.InspectArchive(archive, "acme.kit@0.1.0", registry: null, expectedIntegrity: other));
        Assert.Contains("not the one that was inspected", refused.Message);
        Assert.Contains(other, refused.Message);
    }

    [Fact]
    public void AnIoErrorThatComesWithNoTextIsStillSaid()
    {
        // frog update --self printed "File access error" and nothing else once, after it had replaced frog and the language server.
        Assert.Equal("IOException (0x80070020)", FrogFormat.Describe(new IOException("", unchecked((int)0x80070020))));
        Assert.Equal("UnauthorizedAccessException (0x80070005)", FrogFormat.Describe(new UnauthorizedAccessException("  ", unchecked((int)0x80070005))));
        Assert.Equal("The process cannot access the file.", FrogFormat.Describe(new IOException(" The process cannot access the file.\n")));
    }

    private byte[] Pack(string version, string note)
    {
        string folder = Path.Combine(_root, "pack-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "project.pad"), $$"""
            project acme.kit {
                version     = "{{version}}"
                froglet     = "0.1"
                description = "A test extension"
                license     = "MIT"
            }
            """);
        File.WriteAllText(Path.Combine(folder, "frog-extension.json"),
            $$"""{"format":1,"id":"kit","name":"Kit","publisher":"acme","version":"{{version}}","description":"{{note}}"}""");
        return FrogArchive.Pack(folder);
    }
}
