using Froglet.Bytecode;
using Froglet.Bytecode.Linking;
using Froglet.Bytecode.Serialization;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// The installed packages that ship bytecode instead of sources (FROGLET_SPEC.md §15.5.4): a program compiled
/// against their headers gets their bytecode linked in, one package after the other, before any backend sees it, so
/// the VM, the typed IL, the native and the web builds all run the package's own code.
/// </summary>
internal static class FletPrecompiledPackages
{
    public static FletCompilationResult Link(FletCompilationResult compiled, FletInstalledPackageSet installed, FletHost host)
    {
        if (!compiled.IsSuccess || compiled.Module is not { } module)
            return compiled;
        List<Diagnostic> errors = [];
        foreach (FletInstalledPackage package in installed.Packages)
        {
            string file = Path.Combine(package.RootDirectory, FletPackageBuild.BytecodeFileName(package.Name));
            if (!File.Exists(file))
                continue;
            Dictionary<string, string> headerModules = FletPackageBuild.Modules(package.SourceDirectory, package.Name);
            Dictionary<int, string> headerSources = [];
            for (int index = 0; index < module.Sources.Count; index++)
            {
                if (headerModules.TryGetValue(Path.GetFullPath(module.Sources[index].FilePath), out string? name))
                    headerSources[index] = name;
            }
            if (headerSources.Count == 0)
                continue; // The program does not import the package.

            BytecodeModule packageModule;
            FletPackageExports? exports;
            try
            {
                byte[] bytes = File.ReadAllBytes(file);
                exports = FletBytecodeFile.ReadPackageExports(bytes);
                packageModule = FletBytecodeFile.Read(bytes, host);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FletBytecodeFormatException)
            {
                errors.Add(Error(file, $"The bytecode of package '{package.Name}' cannot be read: {exception.Message}"));
                continue;
            }
            if (exports is null || exports.Package != package.Name)
            {
                errors.Add(Error(file, $"'{file}' is not the bytecode of package '{package.Name}': it has no exports of that package."));
                continue;
            }

            BytecodeModule? linked = FletBytecodeLinker.Link(module, packageModule, exports, headerSources, out IReadOnlyList<string> problems);
            if (linked is null)
            {
                errors.AddRange(problems.Select(problem => Error(file, $"Package '{package.Name}' cannot be linked: {problem}")));
                continue;
            }
            module = linked;
        }
        if (errors.Count > 0)
            return new FletCompilationResult(null, [.. compiled.Diagnostics, .. errors], compiled.Features, compiled.ExtensionMetadata, compiled.AppliedSuppressions, compiled.ValidationPolicy);
        return ReferenceEquals(module, compiled.Module)
            ? compiled
            : new FletCompilationResult(module, compiled.Diagnostics, compiled.Features, compiled.ExtensionMetadata, compiled.AppliedSuppressions, compiled.ValidationPolicy);
    }

    private static Diagnostic Error(string path, string message) =>
        new("FLET1755", message, path, new TextSpan(0, 0), new TextPosition(1, 1));
}
