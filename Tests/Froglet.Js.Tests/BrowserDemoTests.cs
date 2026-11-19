using System;
using System.Collections.Generic;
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
using Xunit.Abstractions;

namespace Froglet.Js.Tests;

public sealed class BrowserDemoTests
{
    private const string EXPECTED_OUTPUT = "Bonjour depuis Froglet !\n19 + 23 = 42\n";
    private readonly ITestOutputHelper _testOutput;

    public BrowserDemoTests(ITestOutputHelper testOutput)
    {
        _testOutput = testOutput;
    }

    [Fact]
    public async Task CheckedInDemo_GeneratesActualCompilerModuleAndRunsInNode()
    {
        string source = DemoGenerator.LoadDemoSource();
        string outputDirectory = CreateTemporaryDirectory();
        try
        {
            using StringWriter standardOutput = new();
            using StringWriter standardError = new();
            int exitCode = DemoGenerator.Generate(source, outputDirectory, standardOutput, standardError);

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
            int exitCode = DemoGenerator.Generate("while (true) { print(1); }", outputDirectory, standardOutput,
                standardError);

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
    public void AnyPreexistingDirectoryContent_IsRejected()
    {
        string outputDirectory = CreateTemporaryDirectory();
        string unrelatedPath = Path.Combine(outputDirectory, "notes.txt");
        const string sentinel = "leave this unrelated file alone";
        try
        {
            File.WriteAllText(unrelatedPath, sentinel);
            using StringWriter standardOutput = new();
            using StringWriter standardError = new();
            int exitCode = DemoGenerator.Generate(DemoGenerator.LoadDemoSource(), outputDirectory, standardOutput,
                standardError);

            Assert.NotEqual(0, exitCode);
            Assert.Contains("non-empty output directory", standardError.ToString());
            Assert.Equal(sentinel, File.ReadAllText(unrelatedPath));
            Assert.False(File.Exists(Path.Combine(outputDirectory, "demo.mjs")));
            Assert.Empty(standardOutput.ToString());
        }
        finally
        {
            Directory.Delete(outputDirectory, recursive: true);
        }
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("--force")]
    public void OptionsAreRejectedInsteadOfTreatedAsOutputPaths(string option)
    {
        using StringWriter standardOutput = new();
        using StringWriter standardError = new();
        int exitCode = DemoGenerator.Run([option], standardOutput, standardError);

        Assert.Equal(2, exitCode);
        Assert.Contains("options are not supported", standardError.ToString());
        Assert.Empty(standardOutput.ToString());
    }

    [Fact]
    public void OutputDirectoryArgumentIsRequired()
    {
        using StringWriter standardOutput = new();
        using StringWriter standardError = new();
        int exitCode = DemoGenerator.Run([], standardOutput, standardError);

        Assert.Equal(2, exitCode);
        Assert.Contains("Usage:", standardError.ToString());
        Assert.Empty(standardOutput.ToString());
    }

    [Fact]
    public void TargetCreatedImmediatelyBeforeOpen_IsNotOverwritten()
    {
        string outputDirectory = CreateTemporaryDirectory();
        string target = Path.Combine(outputDirectory, "demo.mjs");
        const string sentinel = "concurrent file wins";
        try
        {
            using StringWriter standardOutput = new();
            using StringWriter standardError = new();
            int exitCode = DemoGenerator.Generate(DemoGenerator.LoadDemoSource(), outputDirectory, standardOutput,
                standardError, beforeFileCreateForTesting: (path, fileNumber) =>
                {
                    Assert.Equal(1, fileNumber);
                    Assert.Equal(target, path);
                    File.WriteAllText(path, sentinel);
                });

            Assert.NotEqual(0, exitCode);
            Assert.Equal(sentinel, File.ReadAllText(target));
            Assert.Contains("Partial output may remain", standardError.ToString());
            Assert.Contains(target, standardError.ToString());
            Assert.Empty(standardOutput.ToString());
        }
        finally
        {
            Directory.Delete(outputDirectory, recursive: true);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void LaterWriteFailure_LeavesEarlierAndConcurrentFilesUntouched(int failingFileNumber)
    {
        string outputDirectory = CreateTemporaryDirectory();
        string concurrentPath = Path.Combine(outputDirectory, "concurrent.txt");
        const string sentinel = "concurrent writer content";
        string source = DemoGenerator.LoadDemoSource();
        try
        {
            using StringWriter standardOutput = new();
            using StringWriter standardError = new();
            int exitCode = DemoGenerator.Generate(source, outputDirectory, standardOutput, standardError,
                afterFileCreateForTesting: (path, fileNumber) =>
                {
                    if (fileNumber == failingFileNumber)
                    {
                        File.WriteAllText(concurrentPath, sentinel);
                        throw new IOException("injected file write failure");
                    }
                });

            Assert.NotEqual(0, exitCode);
            Assert.Equal(FletJsCompiler.Compile(source).JavaScript,
                File.ReadAllText(Path.Combine(outputDirectory, "demo.mjs")).ReplaceLineEndings("\n"));
            Assert.Equal(sentinel, File.ReadAllText(concurrentPath));
            Assert.Contains("Partial output may remain", standardError.ToString());
            Assert.Contains("no cleanup or rollback was attempted", standardError.ToString());

            string failedTarget = Path.Combine(outputDirectory, failingFileNumber switch
            {
                2 => "demo.html",
                3 => "adapter.js",
                _ => throw new ArgumentOutOfRangeException(nameof(failingFileNumber))
            });
            Assert.True(File.Exists(failedTarget));
            Assert.Empty(File.ReadAllText(failedTarget));
        }
        finally
        {
            Directory.Delete(outputDirectory, recursive: true);
        }
    }

    [Fact]
    public void SymbolicLinkCreatedBeforeOpen_IsNotFollowedOrFallsBackWithLog()
    {
        string parentDirectory = CreateTemporaryDirectory();
        string outputDirectory = Path.Combine(parentDirectory, "symlink-output");
        Directory.CreateDirectory(outputDirectory);
        string victimPath = Path.Combine(parentDirectory, "victim.txt");
        string linkPath = Path.Combine(outputDirectory, "demo.mjs");
        const string victimSentinel = "symbolic link target remains unchanged";
        const string regularSentinel = "regular target remains unchanged";
        bool symlinkCreated = false;
        string? symlinkCreationFailure = null;
        try
        {
            File.WriteAllText(victimPath, victimSentinel);
            using StringWriter standardOutput = new();
            using StringWriter standardError = new();
            int exitCode = DemoGenerator.Generate(DemoGenerator.LoadDemoSource(), outputDirectory, standardOutput,
                standardError, beforeFileCreateForTesting: (path, fileNumber) =>
                {
                    Assert.Equal(1, fileNumber);
                    Assert.Equal(linkPath, path);
                    symlinkCreated = TryCreateSymbolicLink(path, victimPath, _testOutput.WriteLine,
                        out symlinkCreationFailure);
                    if (!symlinkCreated)
                    {
                        throw new IOException("Symlink setup was unavailable in this environment.");
                    }
                });

            Assert.NotEqual(0, exitCode);
            Assert.Contains("Partial output may remain", standardError.ToString());
            Assert.Empty(standardOutput.ToString());
            Assert.Equal(victimSentinel, File.ReadAllText(victimPath));

            if (symlinkCreated)
            {
                Assert.NotNull(new FileInfo(linkPath).LinkTarget);
                _testOutput.WriteLine("SYMLINK COVERAGE: the real symlink target was tested.");
                return;
            }

            Assert.NotNull(symlinkCreationFailure);

            string fallbackDirectory = Path.Combine(parentDirectory, "regular-output");
            Directory.CreateDirectory(fallbackDirectory);
            string regularTarget = Path.Combine(fallbackDirectory, "demo.mjs");
            using StringWriter fallbackOutput = new();
            using StringWriter fallbackError = new();
            int fallbackExitCode = DemoGenerator.Generate(DemoGenerator.LoadDemoSource(), fallbackDirectory,
                fallbackOutput, fallbackError, beforeFileCreateForTesting: (path, fileNumber) =>
                {
                    Assert.Equal(1, fileNumber);
                    Assert.Equal(regularTarget, path);
                    File.WriteAllText(path, regularSentinel);
                });

            Assert.NotEqual(0, fallbackExitCode);
            Assert.Equal(regularSentinel, File.ReadAllText(regularTarget));
            Assert.Contains("Partial output may remain", fallbackError.ToString());
            Assert.Empty(fallbackOutput.ToString());
        }
        finally
        {
            Directory.Delete(parentDirectory, recursive: true);
        }
    }

    [Fact]
    public void SimulatedSymlinkPermissionFailure_LogsAndTestsRegularTargetFallback()
    {
        string outputDirectory = CreateTemporaryDirectory();
        string target = Path.Combine(outputDirectory, "demo.mjs");
        const string sentinel = "regular target remains unchanged";
        List<string> log = new();
        try
        {
            bool created = TryCreateSymbolicLink(target, target, log.Add, out string? failure,
                (_, _) => throw new UnauthorizedAccessException("simulated symlink permission restriction"));

            Assert.False(created);
            Assert.Contains("SYMLINK COVERAGE FALLBACK", string.Join(Environment.NewLine, log));
            Assert.Contains("Symlink behavior remains unverified", string.Join(Environment.NewLine, log));
            Assert.Contains("simulated symlink permission restriction", failure);

            using StringWriter standardOutput = new();
            using StringWriter standardError = new();
            int exitCode = DemoGenerator.Generate(DemoGenerator.LoadDemoSource(), outputDirectory, standardOutput,
                standardError, beforeFileCreateForTesting: (path, fileNumber) =>
                {
                    Assert.Equal(1, fileNumber);
                    Assert.Equal(target, path);
                    File.WriteAllText(path, sentinel);
                });

            Assert.NotEqual(0, exitCode);
            Assert.Equal(sentinel, File.ReadAllText(target));
            Assert.Contains("Partial output may remain", standardError.ToString());
            Assert.Empty(standardOutput.ToString());
        }
        finally
        {
            Directory.Delete(outputDirectory, recursive: true);
        }
    }

    private static bool TryCreateSymbolicLink(string linkPath, string targetPath, Action<string> log,
        out string? failure, Action<string, string>? createSymbolicLink = null)
    {
        try
        {
            if (createSymbolicLink is null)
            {
                File.CreateSymbolicLink(linkPath, targetPath);
            }
            else
            {
                createSymbolicLink(linkPath, targetPath);
            }
            failure = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           PlatformNotSupportedException)
        {
            failure = exception.Message;
            log($"SYMLINK COVERAGE FALLBACK: symlink creation was unavailable ({failure}); " +
                "testing a regular target with FileMode.CreateNew instead. Symlink behavior remains unverified.");
            return false;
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
