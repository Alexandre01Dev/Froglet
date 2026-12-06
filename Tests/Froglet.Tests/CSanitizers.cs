using System.Collections.Concurrent;

namespace Froglet.Tests;

/// <summary>
/// The sanitizer flags the native tests build with, where the C compiler can link and run them.
/// </summary>
/// <remarks>
/// <para>
/// clang and Linux's gcc ship ASan, UBSan and TSan; the MinGW gcc of a Windows machine ships none of them, and
/// asking it for <c>-fsanitize=address</c> fails every native test at the link (<c>cannot find -lasan</c>). So each
/// set of flags is tried once per compiler on an empty program, built and run, and a compiler that cannot gives no
/// flags: the tests then build without sanitizers, say so once on the test host's error stream, and still check
/// what they check on their own (the tiers agree, the runtime's own count of live cells is zero).
/// </para>
/// <para>
/// <c>FROGLET_TEST_SANITIZERS</c> overrides the probe: <c>1</c> (or <c>on</c>, <c>true</c>) always passes the
/// flags, so a machine that should have the sanitizers fails loudly instead of quietly running without them;
/// <c>0</c> (or <c>off</c>, <c>false</c>) never passes them. Unset, or any other value, probes.
/// </para>
/// </remarks>
internal static class CSanitizers
{
    /// <summary>The environment variable that forces the sanitizers on or off.</summary>
    internal const string Variable = "FROGLET_TEST_SANITIZERS";

    /// <summary>ASan and UBSan, the set most native tests build with.</summary>
    internal static readonly string[] AddressAndUndefined = ["-fsanitize=address,undefined"];

    private static readonly ConcurrentDictionary<string, Lazy<bool>> Probes = new(StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, bool> Noted = new(StringComparer.Ordinal);

    /// <summary>
    /// <paramref name="flags"/> when <paramref name="compiler"/> links and runs a program with them (or the
    /// override says so), and no flags otherwise.
    /// </summary>
    internal static string[] For(string compiler, params string[] flags) =>
        Available(compiler, flags) ? flags : [];

    /// <summary>Whether the native tests build with <paramref name="flags"/> under <paramref name="compiler"/>.</summary>
    internal static bool Available(string compiler, params string[] flags)
    {
        string key = compiler + "\0" + string.Join(' ', flags);
        bool? forced = Forced();
        bool available = forced ?? Probes.GetOrAdd(key, _ => new Lazy<bool>(() => Probe(compiler, flags))).Value;
        if (!available && Noted.TryAdd(key, true))
        {
            string why = forced is null
                ? $"'{compiler}' cannot link and run a program with them"
                : $"{Variable} turns them off";
            Console.Error.WriteLine(
                $"Froglet.Tests: native tests build without {string.Join(' ', flags)}: {why} " +
                $"(set {Variable}=1 to require them).");
        }

        return available;
    }

    private static bool? Forced() =>
        Environment.GetEnvironmentVariable(Variable)?.Trim().ToLowerInvariant() switch
        {
            "1" or "on" or "true" => true,
            "0" or "off" or "false" => false,
            _ => null,
        };

    private static bool Probe(string compiler, string[] flags)
    {
        string work = Directory.CreateTempSubdirectory("froglet-sanitizers").FullName;
        try
        {
            string source = Path.Combine(work, "probe.c");
            string binary = Path.Combine(work, "probe");
            File.WriteAllText(source, "int main(void) { return 0; }\n");
            TimeSpan deadline = TimeSpan.FromSeconds(60);
            if (BoundedProcess.Run(compiler, [.. flags, source, "-o", binary], work, deadline).ExitCode != 0)
                return false;
            return BoundedProcess.Run(binary, [], work, deadline).ExitCode == 0;
        }
        catch (Exception exception) when (
            exception is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temporary directory is not a test failure.
            }
        }
    }
}
