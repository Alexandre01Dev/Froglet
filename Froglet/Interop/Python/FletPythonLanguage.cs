using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.Interop.Python;

/// <summary>
/// Python as a language Froglet imports from (Docs/froglet/python.md, "Python from Froglet"): CPython embedded through
/// its stable C ABI by the bridge <c>froglet.python</c>, and one generated module for each <c>import python "m"</c>,
/// typed by <c>python/m.fleti</c> when the project has one.
/// </summary>
public sealed partial class FletPythonLanguage : IFletForeignLanguage
{
    public static FletPythonLanguage Instance { get; } = new();

    private FletPythonLanguage()
    {
    }

    public string Name => "python";

    public string BridgeModuleName => "froglet.python";

    public string NativeLibrary => "python3";

    public IFletGeneratedModuleProvider Bridge { get; } = new BridgeProvider();

    public string? CheckModuleName(string module) =>
        ModuleNamePattern().IsMatch(module)
            ? null
            : $"'{module}' is not a Python module name: dotted identifiers, such as \"numpy\" or \"os.path\".";

    public IFletGeneratedModuleProvider Module(string module) => new ModuleProvider(module);

    /// <summary>The interface file that types <paramref name="module"/>, relative to the project.</summary>
    public static string InterfacePath(string module) => $"python/{module}.fleti";

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$")]
    private static partial Regex ModuleNamePattern();

    private sealed class BridgeProvider : IFletGeneratedModuleProvider
    {
        private static readonly Lazy<string> Source = new(() =>
        {
            using Stream stream = typeof(FletPythonLanguage).Assembly
                .GetManifestResourceStream("Froglet.Interop.Python.python.flet")
                ?? throw new InvalidOperationException("The froglet.python bridge is not embedded in Froglet.");
            using StreamReader reader = new(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        });

        public string ModuleName => "froglet.python";

        public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) =>
            new([], "froglet.python:" + Hash(Source.Value));

        public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
            FletGeneratedModuleResult.Success(Source.Value, "<generated:froglet.python>");
    }

    private sealed class ModuleProvider(string module) : IFletGeneratedModuleProvider
    {
        public string ModuleName => "python." + module;

        public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context)
        {
            string? path = InterfaceFile(context);
            string content = path is not null && File.Exists(path) ? Hash(File.ReadAllText(path)) : "none";
            return new FletGeneratedModuleInputs([InterfacePath(module)], $"python:{module}:{FletPythonWrapper.Version}:{content}");
        }

        public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context)
        {
            string? path = InterfaceFile(context);
            FletPythonInterface? declared = null;
            if (path is not null && File.Exists(path))
            {
                declared = FletPythonInterface.Read(SourceText.From(File.ReadAllText(path, Encoding.UTF8), path), module);
                if (declared.Diagnostics.Count > 0)
                    return FletGeneratedModuleResult.Failure(declared.Diagnostics);
            }
            return FletGeneratedModuleResult.Success(
                FletPythonWrapper.Write(module, declared),
                $"<generated:python.{module}>");
        }

        private string? InterfaceFile(FletGeneratedModuleContext context) =>
            context.RootDirectory is { } root ? Path.Combine(root, "python", module + ".fleti") : null;
    }

    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
}
