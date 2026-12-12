using System.Text;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    /// <summary>
    /// <c>frog build --bytecode [file.flet] [-o file.fletbc]</c>: a module compiled to Froglet's bytecode file
    /// (FROGLET_SPEC.md §15.5), its sources and debug information kept, for a machine that runs bytecode: FletVm
    /// (Tools/FletVm), and FrogLight in development, which runs a page's logic from it with Tools/FletVm/PageLogic.flet
    /// and opens each new version in the same window (LilyFrame's docs/froglight.md, "Hot reload"). The default file
    /// is where the page's native library goes, named the same: <c>&lt;site&gt;/.lily/froglet/&lt;name&gt;.fletbc</c>
    /// in a project with a site folder, whose page and public files are written as <c>frog build</c> writes them, else
    /// <c>build/&lt;name&gt;.fletbc</c>.
    /// </summary>
    private async Task<int> BuildBytecode()
    {
        if (_args.Flag("lib") || _args.Flag("mod") || TargetPlatform() is not null)
            throw new CliUsageException("--bytecode writes a .fletbc, which every machine reads: no --lib, --mod or --target.");
        (string entry, FrogProject? project) = ResolveLibraryEntry();
        if (RefuseWebPage(entry) is { } refused)
            return refused;
        FletProjectManifest? manifest = project?.Manifest;
        string? site = manifest?.FullPathOf(manifest.SiteFolder);
        string name = Path.GetFileNameWithoutExtension(site is null ? entry : FletPage.ApplicationFile(entry) ?? entry);
        string output = Path.GetFullPath(_args.Value("output") ?? (site is not null
            ? Path.Combine(site, ".lily", "froglet", name + ".fletbc")
            : Path.Combine(project?.Directory ?? Path.GetDirectoryName(entry)!, "build", name + ".fletbc")));

        if (project is not null && NeedsInstall(project))
            await InstallBeforeRun(project);

        using HttpFletModule http = new(new FletEventLoop(), TextWriter.Null);
        FletHost host = CreateHost(TextWriter.Null, InstalledNativeLibraries(project), http, null, project?.Directory);
        FletCompilationResult compiled = FletCompilation.Create(await File.ReadAllTextAsync(entry, Encoding.UTF8), entry)
            .Compile(host);
        if (!compiled.IsSuccess)
        {
            int errors = PrintDiagnostics(compiled.Diagnostics);
            Fail(errors == 0 ? "Compilation failed" : $"Compilation failed: {FrogFormat.Count(errors, "error", "errors")}",
                null, ExplainHint(compiled.Diagnostics) ?? "frog check lists every problem without building anything.");
            return FailureExitCode;
        }

        byte[] bytes;
        try
        {
            bytes = FletBytecodeFile.Write(compiled.Module!, host, new FletBytecodeWriteOptions
            {
                Strip = _args.Flag("strip"),
                SourceRoot = project?.Directory ?? Path.GetDirectoryName(entry),
            });
        }
        catch (FletBytecodeFormatException error)
        {
            Fail("The module cannot be written as bytecode", error.Message,
                "frog explain " + error.Code + " says why; a module that calls native code runs natively (frog build --lib).");
            return FailureExitCode;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        // Written beside, then moved over the old one: a host watching the file never reads half of it.
        string partial = output + ".partial";
        await File.WriteAllBytesAsync(partial, bytes);
        File.Move(partial, output, overwrite: true);
        List<string> details = [$"{DisplayPath(output)}  {FrogFormat.Bytes(bytes.Length)}"];
        // A project with a site folder: the rest of the site as frog build writes it (its public files, the page, its
        // style sheets), so that the site runs with its logic as bytecode and no native library built.
        if (site is not null)
        {
            if (manifest!.FullPathOf(manifest.PublicFolder) is { } publicFolder)
                details.Add(CopyPublic(publicFolder, site));
            if (WritePage(entry, compiled, manifest, site) is { } pageNote)
                details.Add(pageNote);
        }
        Succeed("Built the bytecode", details);
        return 0;
    }
}
