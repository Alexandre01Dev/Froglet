using System.Text;
using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Tests.SelfHost;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.Tests.Ccmel;

/// <summary>
/// CCMEL's language (Tools/FletSelfHost/Syntax/CcmelLanguage.flet, Tools/Ccmel/DECISIONS.md D12): what the self-hosted
/// compiler accepts beyond the C# compiler's Froglet. Each program of Ccmel/programs is compiled by the port with the
/// extensions on (CompileDriver.runCcmelCompileList, on the C# virtual machine), run, and must print its .out file.
/// </summary>
[Trait("Category", "Ccmel")]
public sealed class CcmelLanguageTests(ITestOutputHelper log)
{
    [Fact]
    public void EachProgramPrintsItsOutFile()
    {
        string root = FletSelfHostPaths.RepositoryRoot();
        List<string> files = Directory.EnumerateFiles(Path.Combine(root, "Tests", "Froglet.Tests", "Ccmel", "programs"), "*.flet")
            .OrderBy(file => file, StringComparer.Ordinal).ToList();
        Assert.NotEmpty(files);
        string directory = Directory.CreateTempSubdirectory("froglet-ccmel-language").FullName;
        try
        {
            FletHost host = FletSelfHostHostSurface.CreateHost(TextWriter.Null);
            string surfacePath = Path.Combine(directory, "host-surface.txt");
            File.WriteAllText(surfacePath, FletSelfHostHostSurface.Write(host), new UTF8Encoding(false));
            StringBuilder list = new();
            for (int index = 0; index < files.Count; index++)
                list.Append(files[index]).Append('\t').Append(Path.Combine(directory, $"compile-{index}.txt")).Append('\n');
            string listPath = Path.Combine(directory, "compile-list.txt");
            File.WriteAllText(listPath, list.ToString());

            long exitCode = FletSelfHostPaths.RunDriver(
                "runCcmelCompileList", [FletValue.FromString(listPath), FletValue.FromString(surfacePath)], out string output, "CompileDriver");
            Assert.True(exitCode == 0, $"runCcmelCompileList returned {exitCode}: {output}");

            List<string> failures = [];
            for (int index = 0; index < files.Count; index++)
            {
                string dump = File.ReadAllText(Path.Combine(directory, $"compile-{index}.txt"), Encoding.UTF8);
                BytecodeModule? module = FletSelfHostModuleDump.Read(dump);
                if (module is null)
                {
                    string diagnostics = dump[Math.Max(0, dump.IndexOf("diagnostics ", StringComparison.Ordinal))..];
                    failures.Add($"{files[index]}: no module\n{diagnostics}");
                    continue;
                }
                StringWriter printed = new();
                using FletVirtualMachine machine = new(module, FletSelfHostHostSurface.CreateHost(printed));
                FletExecutionResult execution = machine.Execute();
                string actual = printed.ToString().ReplaceLineEndings("\n");
                string expected = File.ReadAllText(Path.ChangeExtension(files[index], ".out"), Encoding.UTF8).ReplaceLineEndings("\n");
                if (execution.Error is not null)
                    failures.Add($"{files[index]}: {execution.Error}\n{actual}");
                else if (actual != expected)
                    failures.Add(FletSelfHostParityTests.FirstDifference(files[index], expected, actual));
            }
            log.WriteLine($"{files.Count} program(s), {failures.Count} failure(s).");
            Assert.True(failures.Count == 0, string.Join("\n", failures));
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }
}
