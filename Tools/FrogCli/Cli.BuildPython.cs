using System.Text;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Python;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    /// <summary>
    /// <c>frog build --python [file.flet] [--python-package name] [--wheel-version x.y.z] [-o dir]</c>: a module's
    /// exports as a typed Python package run by the embedded FletVm (Docs/froglet/python.md). Writes
    /// <c>&lt;dir&gt;/&lt;package&gt;/</c> (<c>__init__.py</c>, <c>__init__.pyi</c>, <c>py.typed</c> and the bytecode a
    /// running program reloads when it changes) and the wheel <c>&lt;dir&gt;/dist/&lt;package&gt;-&lt;version&gt;-py3-none-any.whl</c>.
    /// </summary>
    private async Task<int> BuildPython()
    {
        if (_args.Flag("lib") || _args.Flag("mod") || _args.Flag("bytecode") || _args.Flag("java") || TargetPlatform() is not null)
            throw new CliUsageException("--python writes a Python package: no --lib, --mod, --bytecode, --java or --target.");
        (string entry, FrogProject? project) = ResolveLibraryEntry();
        string moduleName = Path.GetFileNameWithoutExtension(entry);
        string package = _args.Value("python-package") ?? FletPythonLibrary.DefaultPackage(moduleName);
        if (!FletPythonLibrary.IsValidPackage(package))
            throw new CliUsageException($"--python-package '{package}' is not a Python package name: one identifier, " +
                "letters, digits and '_', not a keyword nor 'froglet'.");
        string version = _args.Value("wheel-version") ?? ProjectVersion(project) ?? "0.1.0";
        if (!FletPythonLibrary.IsValidVersion(version))
            throw new CliUsageException($"--wheel-version '{version}' is not a release version: numbers and dots, e.g. 1.2.0.");
        string output = Path.GetFullPath(_args.Value("output")
            ?? Path.Combine(project?.Directory ?? Path.GetDirectoryName(entry)!, "build", "python"));

        if (project is not null && NeedsInstall(project))
            await InstallBeforeRun(project);

        using HttpFletModule http = new(new FletEventLoop(), TextWriter.Null);
        FletHost host = CreateHost(TextWriter.Null, InstalledNativeLibraries(project), http, null, project?.Directory);
        FletPythonApi? api = FletPythonLibrary.Compile(await File.ReadAllTextAsync(entry, Encoding.UTF8), entry, host,
            out FletCompilationResult compiled);
        if (api is null)
        {
            int errors = PrintDiagnostics(compiled.Diagnostics);
            Fail(errors == 0 ? "Compilation failed" : $"Compilation failed: {FrogFormat.Count(errors, "error", "errors")}",
                null, ExplainHint(compiled.Diagnostics) ?? "frog check lists every problem without building anything.");
            return FailureExitCode;
        }
        if (api.Classes.Any(type => type.Name == FletPythonLibrary.ModuleAccessor))
            throw new CliUsageException($"An exported class is named '{FletPythonLibrary.ModuleAccessor}', the name the package keeps " +
                "for its engine handle: rename it.");
        foreach (FletCFallbackReason warning in api.Warnings)
            Warn(Wrap(warning.ToString(), Math.Clamp(_out.Width - 12, 40, 100)).Replace("\n", "\n    "));
        if (api.Functions.Count == 0 && api.Classes.Count == 0)
        {
            Fail($"'{Path.GetFileName(entry)}' exports nothing Python can call",
                "A Python package needs at least one 'export fun' or an exported class whose types cross (Docs/froglet/python.md).", null);
            return FailureExitCode;
        }

        byte[] bytecode;
        try
        {
            bytecode = FletBytecodeFile.Write(api.Module, host, new FletBytecodeWriteOptions
            {
                SourceRoot = project?.Directory ?? Path.GetDirectoryName(entry),
            });
        }
        catch (FletBytecodeFormatException error)
        {
            Fail("The module cannot be written as bytecode", error.Message,
                "frog explain " + error.Code + " says why: the embedded engine runs the module's bytecode.");
            return FailureExitCode;
        }

        FletPythonWriter writer = new(api, package, moduleName, Path.GetFileName(entry));
        List<string> details = [];
        Dictionary<string, byte[]> wheelFiles = new(StringComparer.Ordinal);
        foreach ((string path, string text) in writer.Write())
        {
            byte[] bytes = new UTF8Encoding(false).GetBytes(text);
            wheelFiles[path] = bytes;
            string file = Path.Combine(output, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllBytesAsync(file, bytes);
            if (file.EndsWith(".py", StringComparison.Ordinal))
                details.Add(DisplayPath(file));
        }
        wheelFiles[$"{package}/{writer.ResourceName}"] = bytecode;
        string resource = Path.Combine(output, package, writer.ResourceName);
        // Written beside, then moved over the old one: a program watching the file never reads half of it.
        string partial = resource + ".partial";
        await File.WriteAllBytesAsync(partial, bytecode);
        File.Move(partial, resource, overwrite: true);
        details.Add($"{DisplayPath(resource)}  {FrogFormat.Bytes(bytecode.Length)}");

        string distribution = package.Replace('_', '-');
        byte[] wheel = FletPythonWheel.Write(distribution, version, api.ModuleDocumentation, wheelFiles,
            [FletPythonWheel.RuntimeRequirement]);
        string wheelPath = Path.Combine(output, "dist", FletPythonWheel.FileName(distribution, version));
        Directory.CreateDirectory(Path.GetDirectoryName(wheelPath)!);
        await File.WriteAllBytesAsync(wheelPath, wheel);
        details.Add($"{DisplayPath(wheelPath)}  {FrogFormat.Bytes(wheel.Length)}");
        details.Add(_out.Dim($"{FrogFormat.Count(api.Functions.Count, "function", "functions")}, " +
            $"{FrogFormat.Count(api.Classes.Count, "class", "classes")} in the package {package}; needs {FletPythonWheel.RuntimeRequirement}"));
        Succeed("Built the Python package", details);
        return 0;
    }

    private static string? ProjectVersion(FrogProject? project)
    {
        string? text = project?.Package.Version?.ToString();
        if (text is null)
            return null;
        int cut = text.IndexOfAny(['-', '+']);
        return cut < 0 ? text : text[..cut];
    }
}
