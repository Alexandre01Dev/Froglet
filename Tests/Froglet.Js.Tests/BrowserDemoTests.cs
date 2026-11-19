using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Js;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using FrogletJsDemo;
using Xunit;

namespace Froglet.Js.Tests;

public sealed class BrowserDemoTests
{
    private const string EXPECTED_OUTPUT = "Bonjour depuis Froglet !\n19 + 23 = 42\n";

    [Fact]
    public async Task CheckedInDemo_GeneratesActualCompilerModuleAndRunsInNode()
    {
        string source = DemoGenerator.LoadDemoSource();
        string outputDirectory = CreateTemporaryDirectory();
        try
        {
            using StringWriter standardOutput = new();
            using StringWriter standardError = new();
            int exitCode = DemoGenerator.Generate(source, outputDirectory, force: false, standardOutput, standardError);

            Assert.Equal(0, exitCode);
            Assert.Empty(standardError.ToString());
            Assert.Contains(Path.Combine(outputDirectory, "demo.mjs"), standardOutput.ToString());
            Assert.Contains(Path.Combine(outputDirectory, "demo.html"), standardOutput.ToString());
            Assert.Contains(Path.Combine(outputDirectory, "adapter.js"), standardOutput.ToString());

            FletJsCompilationResult compilation = FletJsCompiler.Compile(source);
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
            string generatedModule = File.ReadAllText(Path.Combine(outputDirectory, "demo.mjs"))
                .ReplaceLineEndings("\n");
            Assert.Equal(compilation.JavaScript, generatedModule);

            string html = File.ReadAllText(Path.Combine(outputDirectory, "demo.html"));
            Assert.Contains("<button id=\"run-demo\" type=\"button\">", html);
            Assert.Contains("<pre id=\"output\" aria-live=\"polite\">", html);
            Assert.Contains("<script type=\"module\" src=\"./adapter.js\"></script>", html);

            string adapter = File.ReadAllText(Path.Combine(outputDirectory, "adapter.js"));
            Assert.Contains("import { run } from \"./demo.mjs\";", adapter);
            Assert.Contains("run((chunk) =>", adapter);
            Assert.Contains("output.textContent += chunk", adapter);
            Assert.DoesNotContain("innerHTML", adapter);

            Assert.Equal(EXPECTED_OUTPUT, RunVm(source));
            NodeRun node = await RunGeneratedModuleInNode(Path.Combine(outputDirectory, "demo.mjs"));
            Assert.Equal(0, node.ExitCode);
            Assert.Empty(node.Error);
            Assert.Equal(EXPECTED_OUTPUT, node.Output);
        }
        finally
        {
            Directory.Delete(outputDirectory, recursive: true);
        }
    }

    [Fact]
    public void UnsupportedFroglet_FailsBeforeCreatingOutputDirectory()
    {
        string parent = CreateTemporaryDirectory();
        string outputDirectory = Path.Combine(parent, "not-created", "demo");
        try
        {
            using StringWriter standardOutput = new();
            using StringWriter standardError = new();
            int exitCode = DemoGenerator.Generate("while (true) { print(1); }", outputDirectory, force: false,
                standardOutput, standardError);

            Assert.NotEqual(0, exitCode);
            Assert.Contains("FLETJS002", standardError.ToString());
            Assert.Contains("no output files were written", standardError.ToString());
            Assert.Empty(standardOutput.ToString());
            Assert.False(Directory.Exists(outputDirectory));
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [Fact]
    public void ExistingTargets_ArePreservedUnlessForceIsExplicit()
    {
        string outputDirectory = CreateTemporaryDirectory();
        string[] names = ["demo.html", "demo.mjs", "adapter.js"];
        string[] sentinels = ["hostile html sentinel", "hostile module sentinel", "hostile adapter sentinel"];
        try
        {
            for (int i = 0; i < names.Length; i++)
            {
                File.WriteAllText(Path.Combine(outputDirectory, names[i]), sentinels[i]);
            }

            string source = DemoGenerator.LoadDemoSource();
            using StringWriter standardOutput = new();
            using StringWriter standardError = new();
            int refused = DemoGenerator.Generate(source, outputDirectory, force: false, standardOutput, standardError);

            Assert.NotEqual(0, refused);
            for (int i = 0; i < names.Length; i++)
            {
                Assert.Equal(sentinels[i], File.ReadAllText(Path.Combine(outputDirectory, names[i])));
                Assert.Contains(Path.Combine(outputDirectory, names[i]), standardError.ToString());
            }
            Assert.Empty(standardOutput.ToString());

            using StringWriter forceOutput = new();
            using StringWriter forceError = new();
            int replaced = DemoGenerator.Generate(source, outputDirectory, force: true, forceOutput, forceError);
            Assert.Equal(0, replaced);
            Assert.Empty(forceError.ToString());
            Assert.Equal(FletJsCompiler.Compile(source).JavaScript,
                File.ReadAllText(Path.Combine(outputDirectory, "demo.mjs")).ReplaceLineEndings("\n"));
            Assert.DoesNotContain("hostile", File.ReadAllText(Path.Combine(outputDirectory, "demo.html")));
            Assert.DoesNotContain("hostile", File.ReadAllText(Path.Combine(outputDirectory, "adapter.js")));
        }
        finally
        {
            Directory.Delete(outputDirectory, recursive: true);
        }
    }

    private static string RunVm(string source)
    {
        using StringWriter output = new() { NewLine = "\n" };
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
        FletCompilationResult artifact = FletCompilation.Create(source).Compile(host);
        Assert.True(artifact.IsSuccess, string.Join(Environment.NewLine, artifact.Diagnostics));
        using FletVirtualMachine vm = new(artifact.Module!, host);
        FletExecutionResult execution = vm.Execute();
        Assert.Null(execution.Error);
        return output.ToString();
    }

    private static async Task<NodeRun> RunGeneratedModuleInNode(string modulePath)
    {
        const string harness = """
            import { pathToFileURL } from "node:url";
            const { run } = await import(pathToFileURL(process.env.FROGLET_DEMO_MODULE).href);
            run((chunk) => process.stdout.write(chunk));
            """;
        ProcessStartInfo start = new("node")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false
        };
        start.ArgumentList.Add("--input-type=module");
        start.ArgumentList.Add("-");
        start.Environment["FROGLET_DEMO_MODULE"] = modulePath;
        start.Environment.Remove("NODE_OPTIONS");

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Node.js.");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException(
                "The browser demo integration test requires Node.js on PATH.", exception);
        }

        using (process)
        using (CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15)))
        {
            Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.StandardInput.WriteAsync(harness.AsMemory(), timeout.Token);
                process.StandardInput.Close();
                await process.WaitForExitAsync(timeout.Token);
                return new(await stdout, await stderr, process.ExitCode);
            }
            catch (OperationCanceledException exception)
            {
                throw new TimeoutException("Node did not finish the browser demo test within 15 seconds.", exception);
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
        }
    }

    private static string CreateTemporaryDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"froglet-js-demo-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed record NodeRun(string Output, string Error, int ExitCode);
}
