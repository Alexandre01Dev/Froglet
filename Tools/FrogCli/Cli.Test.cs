using System.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── test ─────────────────────────────

    /// <summary>
    /// <c>frog test [file_test.flet | folder]… [--max-instructions n]</c>: runs the project's test files
    /// (<see cref="FrogTestRunner"/> says what a test is) and reports each test as it finishes.
    /// </summary>
    private async Task<int> Test()
    {
        long budget = FrogTestOptions.DefaultInstructionBudget;
        if (_args.Value("max-instructions") is { } text && (!long.TryParse(text, out budget) || budget <= 0))
            throw new CliUsageException("--max-instructions needs a positive integer.");

        List<string> files = [];
        if (_args.Positionals.Count > 0)
        {
            foreach (string argument in _args.Positionals)
            {
                string path = Path.GetFullPath(argument);
                if (Directory.Exists(path))
                    files.AddRange(FrogTestRunner.Discover(path));
                else
                    files.Add(ExistingFletFile(argument));
            }
            files = files.Distinct(StringComparer.Ordinal).ToList();
        }
        else
        {
            FrogProject project = CurrentProject("test",
                "Run a test file directly (frog test greeting_test.flet), or create a project: frog new hello");
            files = FrogTestRunner.Discover(project.Directory).ToList();
        }

        if (files.Count == 0)
        {
            _out.Line("No tests found.");
            _out.Line(_out.Dim($"  A test file ends in {FrogTestRunner.FileSuffix}; in it, each function named test… is a test."));
            return 0;
        }

        await InstallForFiles(files);
        Stopwatch clock = Stopwatch.StartNew();
        int passed = 0;
        int failed = 0;
        int brokenFiles = 0;
        // A failure's details are followed by a blank line, written only when something else comes after.
        bool gapPending = false;
        foreach (string file in files)
        {
            if (_out.Interactive)
            {
                if (file != files[0])
                    _out.Line();
                _out.Line("  " + _out.Bold(RelativePath(file)));
            }
            gapPending = false;

            FrogCapturedOutput output = new();
            using HttpFletModule http = new(new FletEventLoop(), output) { PortOverride = 0 };
            FrogProject? testedProject = ProjectOf(file);
            FletHost host = CreateHost(output, InstalledNativeLibraries(testedProject), http,
                projectRoot: ProjectRootOf(file), grants: GrantsOf(testedProject));
            FrogTestFileResult result = FrogTestRunner.RunFile(file, host, output, new FrogTestOptions
            {
                InstructionBudget = budget,
                Attach = http.AttachRuntime,
                Finished = Report
            });
            http.StopAll();

            if (!result.Compiled)
            {
                brokenFiles++;
                failed++;
                Gap();
                _out.Line(_out.Interactive
                    ? "    " + _out.Red("✗ ") + "does not compile"
                    : $"FAIL  {RelativePath(file)} does not compile");
                Console.Out.Flush();
                PrintDiagnostics(result.Diagnostics);
                gapPending = true;
            }
            foreach (string skipped in result.Skipped)
            {
                Gap();
                Warn($"{skipped} takes parameters: a test takes none, so it was not run.");
            }
        }

        string elapsed = $"{FrogFormat.Count(files.Count, "file", "files")} · {FrogFormat.Duration(clock.Elapsed)}";
        if (failed > 0)
        {
            int total = passed + failed;
            Fail(brokenFiles > 0 && passed + failed == brokenFiles
                    ? $"{FrogFormat.Count(brokenFiles, "test file does", "test files do")} not compile"
                    : $"{failed} of {FrogFormat.Count(total, "test", "tests")} failed",
                null, null);
            return FailureExitCode;
        }
        Succeed(FrogFormat.Count(passed, "test", "tests") + " passed", [_out.Dim(elapsed)]);
        return 0;

        void Gap()
        {
            if (gapPending)
                _out.Line();
            gapPending = false;
        }

        void Report(FrogTestCase test)
        {
            Gap();
            string name = test.Name ?? "(top-level code)";
            string time = _out.Dim(FrogFormat.Duration(test.Elapsed));
            if (test.Passed)
            {
                passed++;
                _out.Line(_out.Interactive
                    ? $"    {_out.Green("✓")} {name}  {time}"
                    : $"ok    {RelativePath(test.File)} › {name} ({FrogFormat.Duration(test.Elapsed)})");
                return;
            }

            failed++;
            _out.Line(_out.Interactive
                ? $"    {_out.Red("✗")} {_out.Bold(name)}  {time}"
                : $"FAIL  {RelativePath(test.File)} › {name}");
            Console.Out.Flush();
            PrintRuntimeError(test.Error!, "      ");
            if (test.Output.Length > 0)
            {
                _out.Error("      " + _out.Dim("printed:"));
                foreach (string line in test.Output.TrimEnd('\n', '\r').Split('\n'))
                    _out.Error("        " + _out.Dim(line.TrimEnd('\r')));
            }
            gapPending = true;
        }
    }
}
