using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.Interop.Java;

/// <summary>
/// Java as a language Froglet imports from (Docs/froglet/java.md, "Java from Froglet"): <c>import java
/// "java.lang.Math" as math</c> in a file headed <c>target jvm</c> and <c>interop java</c>, of a project whose
/// project.pad says <c>interop java</c>. The import is a generated module of <c>extern "java:…"</c> functions, one per
/// static method whose types cross (Int, Float, Bool, String), which Tools/FletJvm compiles to <c>invokestatic</c>.
/// The methods come from <c>java/&lt;class&gt;.fleti</c> when the project has one (what <c>frog java stubs</c>
/// writes, editable), else from the JDK's <c>javap</c>, run once per class and JDK and kept in the temp folder.
/// </summary>
public sealed partial class FletJavaLanguage : IFletForeignLanguage
{
    public static FletJavaLanguage Instance { get; } = new();

    private FletJavaLanguage()
    {
    }

    public string Name => "java";

    /// <summary>The bridge: nothing to include yet, a Java method being an extern of the program's own classes.</summary>
    public string BridgeModuleName => "froglet.java";

    /// <summary>
    /// The library the project's <c>interop java</c> line stands for in a native build that embeds a JVM (JNI), when
    /// that lands; the jvm target calls Java directly.
    /// </summary>
    public string NativeLibrary => "jvm";

    public string? RequiredTarget => FletPlatforms.Jvm;

    public IFletGeneratedModuleProvider Bridge { get; } = new BridgeProvider();

    public string? CheckModuleName(string module) =>
        ClassNamePattern().IsMatch(module)
            ? null
            : $"'{module}' is not a Java class name: a dotted name such as \"java.lang.Math\" or \"com.acme.Tools$Inner\".";

    public IFletGeneratedModuleProvider Module(string module) => new ModuleProvider(module);

    /// <summary>The interface file that types <paramref name="javaClass"/>, relative to the project.</summary>
    public static string InterfacePath(string javaClass) => $"java/{javaClass}.fleti";

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_$]*)*$")]
    private static partial Regex ClassNamePattern();

    private sealed class BridgeProvider : IFletGeneratedModuleProvider
    {
        private const string Source = "// froglet.java: Java's methods are externs of the program's own classes; nothing to include yet.\n" +
                                      "export fun javaInterop(): Bool { return true; }\n";

        public string ModuleName => "froglet.java";

        public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) => new([], "froglet.java:1");

        public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
            FletGeneratedModuleResult.Success(Source, "<generated:froglet.java>");
    }

    private sealed class ModuleProvider(string javaClass) : IFletGeneratedModuleProvider
    {
        public string ModuleName => "java." + javaClass;

        public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context)
        {
            string? path = InterfaceFile(context);
            string content = path is not null && File.Exists(path) ? Hash(File.ReadAllText(path)) : "javap:" + FletJavaStubs.JdkKey();
            return new FletGeneratedModuleInputs([InterfacePath(javaClass)], $"java:{javaClass}:{FletJavaStubs.Version}:{content}");
        }

        public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context)
        {
            string? path = InterfaceFile(context);
            string members;
            if (path is not null && File.Exists(path))
                members = File.ReadAllText(path, Encoding.UTF8);
            else if (FletJavaStubs.Members(javaClass, out string? problem) is { } found)
                members = found;
            else
            {
                return FletGeneratedModuleResult.Failure([new FletProviderDiagnostic("FLET1876",
                    $"Froglet cannot type the Java class '{javaClass}': {problem} Write {InterfacePath(javaClass)} " +
                    $"('frog java stubs {javaClass}' writes it from a JDK), or install a JDK and set JAVA_HOME.",
                    new TextSpan(0, 0))]);
            }
            return FletGeneratedModuleResult.Success(FletJavaStubs.ModuleSource(javaClass, members), $"<generated:java.{javaClass}>");
        }

        private string? InterfaceFile(FletGeneratedModuleContext context) =>
            context.RootDirectory is { } root ? Path.Combine(root, InterfacePath(javaClass)) : null;
    }

    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
}
