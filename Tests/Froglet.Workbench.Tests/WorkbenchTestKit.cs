using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Text;

namespace Froglet.Workbench.Tests;

/// <summary>The dialogue language as frog finds it (languages/dialogue beside the tool), and hosts that include it.</summary>
internal static class WorkbenchTestKit
{
    public static string LanguagesFolder => Path.Combine(AppContext.BaseDirectory, "languages");

    public static string DialogueFolder => Path.Combine(LanguagesFolder, "dialogue");

    public static WorkbenchLanguageEntry DialogueEntry =>
        WorkbenchCatalog.Find([LanguagesFolder]).Single(entry => entry.Id == "dialogue");

    public static LanguageDeclaration Dialogue => WorkbenchCatalog.Load(DialogueEntry);

    public static string CorpusPath(string name) => Path.Combine(DialogueFolder, "corpus", name);

    public static LoweredDocument LowerCorpus(string name)
    {
        string path = CorpusPath(name);
        return WorkbenchEngine.Lower(Dialogue, SourceText.From(File.ReadAllText(path), path));
    }

    public static LoweredDocument Lower(string text, string path = "scratch.dlg") =>
        WorkbenchEngine.Lower(Dialogue, SourceText.From(text, Path.Combine(Path.GetTempPath(), path)));

    /// <summary>A declaration read from text, in a folder of its own (for the refusals).</summary>
    public static LanguageDeclaration Read(string fgram, params (string Path, string Text)[] files)
    {
        string folder = Path.Combine(Path.GetTempPath(), "froglet-workbench-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        foreach ((string path, string text) in files)
        {
            string full = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }
        return FgramReader.Read(fgram, Path.Combine(folder, "test.fgram"), folder, [".test"]);
    }

    public static FletHost Host(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddSourceModuleProvider(new WorkbenchSourceModuleProvider(WorkbenchCatalog.Find([LanguagesFolder])))
        .Build();

    /// <summary>Compiles a .flet file that includes .dlg files, and runs it when it compiles.</summary>
    public static (FletCompilationResult Compilation, string Output) CompileAndRun(string entryPath)
    {
        StringWriter output = new();
        FletHost host = Host(output);
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entryPath), entryPath).Compile(host);
        if (!compilation.IsSuccess)
            return (compilation, "");
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();
        if (!execution.IsSuccess)
            throw new InvalidOperationException(execution.Error?.ToString());
        return (compilation, output.ToString());
    }

    public static string Format(FletCompilationResult compilation) =>
        string.Join("\n", compilation.Diagnostics.Select(diagnostic =>
            $"{diagnostic.Code} {Path.GetFileName(diagnostic.FilePath)}:{diagnostic.Position.Line}:{diagnostic.Position.Column} {diagnostic.Message}"));

    /// <summary>A project folder of its own with these files.</summary>
    public static string Project(params (string Path, string Text)[] files)
    {
        string folder = Path.Combine(Path.GetTempPath(), "froglet-workbench-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        foreach ((string path, string text) in files)
            File.WriteAllText(Path.Combine(folder, path), text);
        return folder;
    }
}
