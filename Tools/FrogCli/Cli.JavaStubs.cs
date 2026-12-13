using Froglet.Interop.Java;
using Froglet.Packages;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    /// <summary>
    /// <c>frog java stubs &lt;class&gt; [-o file] [--force]</c>: writes <c>java/&lt;class&gt;.fleti</c> of the project (or the
    /// folder): the static methods of the Java class whose types cross, read by the JDK's javap, one extern member a
    /// line, which <c>import java "&lt;class&gt;"</c> then uses instead of asking javap at each build.
    /// </summary>
    private int JavaCommand()
    {
        string? action = _args.Positionals.FirstOrDefault();
        if (action != "stubs")
            throw new CliUsageException("frog java stubs <class> [-o java/<class>.fleti] [--force]");
        string javaClass = _args.Positionals.Skip(1).FirstOrDefault()
                           ?? throw new CliUsageException("frog java stubs needs a class: frog java stubs java.lang.Math");
        if (FletJavaLanguage.Instance.CheckModuleName(javaClass) is { } problem)
            throw new CliUsageException(problem);

        string root = FrogProject.FindRoot(Environment.CurrentDirectory) ?? Environment.CurrentDirectory;
        string output = Path.GetFullPath(_args.Value("output") ?? Path.Combine(root, FletJavaLanguage.InterfacePath(javaClass)));
        if (File.Exists(output) && !_args.Flag("force"))
            throw new FrogPackageException($"'{DisplayPath(output)}' exists: --force writes over it.");
        if (FletJavaStubs.Javap(javaClass, null, out string? missing) is not { } listing)
            throw new FrogPackageException($"javap could not read '{javaClass}': {missing}");

        string members = FletJavaStubs.FromJavap(listing);
        int count = members.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output,
            $"// {javaClass}: the static methods `import java \"{javaClass}\"` gives, written by frog java stubs from javap.\n" +
            "// One extern member a line (Docs/froglet/java.md): edit, delete or add lines; 'as' names the Java method and its descriptor.\n" +
            members);
        _out.Line($"Wrote {DisplayPath(output)}: {count} methods");
        return 0;
    }
}
