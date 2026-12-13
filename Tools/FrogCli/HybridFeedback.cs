using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Packages;

namespace Froglet.Cli;

/// <summary>Carry only the IDs of measured native functions across identical hybrid runs.</summary>
internal sealed class HybridFeedback
{
    private string? _file;
    private readonly HashSet<int> _eligible = [];
    public string Tag { get; } = Guid.NewGuid().ToString("N");
    public bool Enabled => _file is not null;

    public FletCHybridPlan Apply(FletCHybridPlan plan, BytecodeModule module, FletHost host, string? entry,
        string jitDirectory, string? compiler)
    {
        try
        {
            using IncrementalHash key = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            key.AppendData(FletBytecodeFile.Write(module, host, new FletBytecodeWriteOptions()));
            void Add(string? text) => key.AppendData(Encoding.UTF8.GetBytes("\0" + text));
            Add(entry);
            Add(compiler);
            Add(RuntimeInformation.RuntimeIdentifier);
            Add(typeof(HybridFeedback).Module.ModuleVersionId.ToString());
            Add(typeof(FletCCompiler).Module.ModuleVersionId.ToString());
            foreach (string name in new[] { "OBSERVE", "TRIAL", "MIN_NS", "MARGIN" })
                Add(Environment.GetEnvironmentVariable("FROGLET_HYBRID_" + name));
            foreach (string file in new[] { "fletvm_jit.c", "fletvm_jit_stencils.h" })
                Add(File.GetLastWriteTimeUtc(Path.Combine(jitDirectory, file)).Ticks.ToString(CultureInfo.InvariantCulture));
            string directory = Directory.CreateDirectory(Path.Combine(FrogPaths.Cache, "hybrid", "decisions")).FullName;
            _file = Path.Combine(directory, Convert.ToHexStringLower(key.GetHashAndReset()) + ".txt");
            foreach (FletCHybridFunction function in plan.Functions)
                if (function.Scalar && function.Loop)
                    _eligible.Add(function.Id);
            HashSet<int> native = [];
            if (File.Exists(_file))
            {
                foreach (string line in File.ReadLines(_file))
                    if (int.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && _eligible.Remove(id))
                        native.Add(id);
            }
            return plan with { StayNativeIds = native };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _file = null;
            return plan;
        }
    }

    public string Finish(string error, int exitCode)
    {
        List<string> added = [];
        string clean = Regex.Replace(error, @"#frog-native-" + Tag + @":([0-9]{1,10})\r?\n", match =>
        {
            string value = match.Groups[1].Value;
            if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && _eligible.Remove(id))
                added.Add(value);
            return "";
        }, RegexOptions.NonBacktracking);
        if (exitCode == 0 && added.Count > 0 && _file is not null)
        {
            try { File.AppendAllLines(_file, added); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another process may be writing this optional cache. Keep the program's own exit status.
            }
        }
        return clean;
    }
}
