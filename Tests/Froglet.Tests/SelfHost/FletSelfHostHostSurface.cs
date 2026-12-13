using System.Collections;
using System.Runtime.CompilerServices;
using System.Reflection;
using System.Text;
using Froglet.Fory;
using Froglet.Hosting;
using Froglet.StandardLibrary;

namespace Froglet.Tests.SelfHost;

/// <summary>
/// The host both compilers compile against in the bytecode parity tests, and its native surface written as text for
/// the Froglet port (Tools/FletSelfHost/Hosting/FletHost.flet reads it).
/// </summary>
/// <remarks>
/// The bytecode compiler asks its host for the signatures of native functions, members and events, for the native
/// types and their supertypes, for module information and for feature manifests, and it emits each native function's
/// id, which the host assigns in registration order. The host's modules are C# classes; the port does not reimplement
/// them, it reads the tables the C# host built. The file holds only what the compiler reads.
/// </remarks>
internal static class FletSelfHostHostSurface
{
    /// <summary>The host of <c>frog run</c> (Tools/FrogCli/Cli.cs CreateHost), without installed packages.</summary>
    public static FletHost CreateHost(TextWriter output) =>
        new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            // No request is served in a compilation, so the event loop is never drained and nothing is disposed.
            .AddModule(new Froglet.StandardLibrary.Http.HttpFletModule(new FletEventLoop(), output))
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .AddModule(new Froglet.StandardLibrary.Trace.StandardTraceModule())
            .AddModule(new Froglet.StandardLibrary.Process.StandardProcessModule())
            .AddForyModules()
            .AllowNativeLibraries()
            .Build();

    /// <summary>
    /// One line per entry, fields separated by tabs. Text is escaped (<c>\\</c>, <c>\t</c>, <c>\n</c>) and null is
    /// <c>\N</c>. Lists are fields of their own, preceded by their count.
    /// </summary>
    public static string Write(FletHost host)
    {
        StringBuilder text = new();
        text.Append("target\t").Append(host.BuildTarget).Append('\n');
        text.Append("platform\t").Append(Escape(host.Platform)).Append('\n');
        text.Append("nativeLibraries\t").Append(host.NativeLibraries is null ? '0' : '1').Append('\n');

        NativeFunctionDescriptor[] functions = Field<NativeFunctionDescriptor[]>(host, "_functionsById");
        foreach (NativeFunctionDescriptor function in functions)
        {
            List<string> fields =
            [
                "function", Int(function.Id), function.ModuleName, function.Name, function.QualifiedName,
                Int(function.MinimumArguments), Int(function.MaximumArguments), Bool(function.RealTimeSafe),
                Bool(function.MayAllocate), Nullable(function.DeclaringTypeName), Bool(function.IsGlobalValue),
                function.StandardFunction.ToString()
            ];
            FletNativeFunctionInterface? contract = function.Interface;
            if (contract is null)
            {
                fields.Add("0");
            }
            else
            {
                fields.Add("1");
                fields.Add(contract.ReturnTypeName);
                fields.Add(Bool(contract.IsVariadic));
                AddList(fields, contract.TypeParameters);
                AddParameters(fields, contract.Parameters);
            }
            Line(text, fields);
        }

        // The name table: every key under which a function resolves, in the dictionary's order.
        foreach (KeyValuePair<string, NativeFunctionDescriptor> entry in
                 Field<IReadOnlyDictionary<string, NativeFunctionDescriptor>>(host, "_functionsByName"))
        {
            Line(text, ["functionName", entry.Key, Int(entry.Value.Id)]);
        }

        // Members get an index in the order of the (type, name) table; the by-name lists refer to it.
        Dictionary<NativeMemberDescriptor, int> memberIndex = new(ReferenceEqualityComparer.Instance);
        foreach (DictionaryEntry entry in (IDictionary)Field<object>(host, "_membersByType"))
        {
            NativeMemberDescriptor member = (NativeMemberDescriptor)entry.Value!;
            ITuple key = (ITuple)entry.Key;
            int index = memberIndex.Count;
            memberIndex.Add(member, index);
            List<string> fields =
            [
                "member", Int(index), (string)key[0]!, (string)key[1]!, member.ModuleName, member.TypeName,
                member.Name, member.Kind.ToString(), Int(member.MinimumArguments), Int(member.MaximumArguments),
                Bool(member.RealTimeSafe), Bool(member.MayAllocate), Bool(member.IsWritable)
            ];
            FletNativeMemberInterface? contract = member.Interface;
            if (contract is null)
            {
                fields.Add("0");
            }
            else
            {
                fields.Add("1");
                fields.Add(contract.ReturnTypeName);
                fields.Add(Bool(contract.IsVariadic));
                AddParameters(fields, contract.Parameters);
            }
            Line(text, fields);
        }
        foreach (KeyValuePair<string, NativeMemberDescriptor[]> entry in
                 Field<IReadOnlyDictionary<string, NativeMemberDescriptor[]>>(host, "_membersByName"))
        {
            List<string> fields = ["memberName", entry.Key, Int(entry.Value.Length)];
            fields.AddRange(entry.Value.Select(member => Int(memberIndex[member])));
            Line(text, fields);
        }

        foreach (KeyValuePair<string, NativeTypeDescriptor> entry in
                 Field<IReadOnlyDictionary<string, NativeTypeDescriptor>>(host, "_nativeTypes"))
        {
            List<string> fields = ["type", entry.Key, entry.Value.ModuleName, entry.Value.Name];
            AddList(fields, entry.Value.Supertypes);
            Line(text, fields);
        }

        foreach (KeyValuePair<string, NativeEventDescriptor> entry in
                 Field<IReadOnlyDictionary<string, NativeEventDescriptor>>(host, "_eventsByName"))
        {
            NativeEventDescriptor descriptor = entry.Value;
            List<string> fields =
            [
                "event", entry.Key, descriptor.ModuleName, descriptor.Name, Bool(descriptor.IsRealTime),
                Bool(descriptor.MayAllocate)
            ];
            AddParameters(fields, descriptor.Parameters);
            Line(text, fields);
        }

        foreach (KeyValuePair<string, FletModuleInfo> entry in
                 Field<IReadOnlyDictionary<string, FletModuleInfo>>(host, "_modules"))
        {
            FletModuleInfo module = entry.Value;
            List<string> fields = ["module", entry.Key, module.Name, Nullable(module.Capability), Nullable(module.Platforms)];
            // AvailableOn, expanded by the host (FletPlatforms), as its mask of platforms.
            fields.Add(Int(module.AvailableOn.Mask));
            Line(text, fields);
        }

        // The older paths of renamed bundled modules (http for std.http), with the module each names.
        foreach (KeyValuePair<string, string> entry in host.ModuleAliases)
            Line(text, ["moduleAlias", entry.Key, entry.Value]);

        foreach (KeyValuePair<string, FletFeatureManifest> entry in
                 Field<IReadOnlyDictionary<string, FletFeatureManifest>>(host, "_features"))
        {
            FletFeatureManifest feature = entry.Value;
            List<string> fields = ["feature", entry.Key, feature.Name, Int((int)feature.Permissions)];
            AddList(fields, feature.RequiredModules);
            AddList(fields, feature.IncompatibleFeatures);
            Line(text, fields);
        }

        // Providers that depend on the caller's project still require C#. A bundled static module can
        // travel as source, without exposing a provider callback to the compiler under test.
        Line(text, ["sourceModuleProviders", Int(host.SourceModuleProviders.Count)]);
        Line(text, ["generatedModuleProviders", Int(host.GeneratedModuleProviders.Count)]);
        // These sealed providers ship their sources or derive them from their own target alone.
        // Never run a project provider against an invented directory or manifest.
        FletGeneratedModuleContext standalone = new(null, null, null);
        foreach (string name in host.GeneratedModuleProviders.Keys.Order(StringComparer.Ordinal))
        {
            Line(text, ["generatedModule", name]);
            IFletGeneratedModuleProvider provider = host.GeneratedModuleProviders[name];
            if (provider is StandardLibrary.Actors.StandardActorsModule
                or StandardLibrary.Mathematics.StandardMathModule
                or StandardLibrary.Memory.StandardMemoryModule
                or StandardLibrary.Parallel.StandardParallelModule
                or StandardLibrary.Permissions.StandardPermissionsModule
                or StandardLibrary.Platform.StandardPlatformModule
                or StandardLibrary.Projects.StandardProjectModule
                or StandardLibrary.Store.StandardStoreModule
                or StandardLibrary.Streams.StandardStreamsModule
                or StandardLibrary.Sync.StandardSyncModule
                or StandardLibrary.SystemInfo.StandardSystemModule
                or StandardLibrary.Unbound.StandardUnboundModule
                or StandardLibrary.Workers.StandardWorkersModule)
            {
                string source = provider.Generate(standalone).Source
                    ?? throw new InvalidOperationException($"Bundled source for {name} was unavailable.");
                Line(text, ["generatedSource", name, .. source.Split('\n')]);
            }
        }
        if (host.TryGetModuleInfo(StandardLibrary.Dom.DomApi.ModuleName, out _))
        {
            Line(text, ["generatedSource", StandardLibrary.Ui.StandardUiSource.ModuleName,
                .. StandardLibrary.Ui.StandardUiSource.Source.Split('\n')]);
        }
        // The modules Froglet ships (FletBundledCatalog.Shipped), with their package and its platforms: an import of
        // one the host does not provide is FLET1725 (SourceModuleGraph.NotProvidedHere), not a missing file.
        IReadOnlyDictionary<string, Froglet.ProjectSystem.Bundled.FletBundledPackage> byModule =
            (IReadOnlyDictionary<string, Froglet.ProjectSystem.Bundled.FletBundledPackage>)typeof(
                    Froglet.ProjectSystem.Bundled.FletBundledCatalog)
                .GetField("_byModule", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(Froglet.ProjectSystem.Bundled.FletBundledCatalog.Shipped)!;
        foreach (string module in byModule.Keys.Order(StringComparer.Ordinal))
        {
            Froglet.ProjectSystem.Bundled.FletBundledPackage package = byModule[module];
            List<string> fields = ["bundledModule", module, package.Name];
            AddList(fields, package.Platforms);
            Line(text, fields);
        }
        return text.ToString();
    }

    /// <summary>How many entries each table of <paramref name="host"/> holds, as Driver.flet's hostSurfaceSummary writes it.</summary>
    public static string Summary(FletHost host)
    {
        int memberNames = Field<IReadOnlyDictionary<string, NativeMemberDescriptor[]>>(host, "_membersByName")
            .Sum(entry => entry.Value.Length);
        return $"target {host.BuildTarget}\nplatform {host.Platform}\n" +
               $"nativeLibraries {(host.NativeLibraries is null ? "false" : "true")}\n" +
               $"functions {Field<NativeFunctionDescriptor[]>(host, "_functionsById").Length}\n" +
               $"functionNames {Field<IReadOnlyDictionary<string, NativeFunctionDescriptor>>(host, "_functionsByName").Count}\n" +
               $"members {((IDictionary)Field<object>(host, "_membersByType")).Count}\nmemberNames {memberNames}\n" +
               $"types {Field<IReadOnlyDictionary<string, NativeTypeDescriptor>>(host, "_nativeTypes").Count}\n" +
               $"events {Field<IReadOnlyDictionary<string, NativeEventDescriptor>>(host, "_eventsByName").Count}\n" +
               $"modules {Field<IReadOnlyDictionary<string, FletModuleInfo>>(host, "_modules").Count}\n" +
               $"moduleAliases {host.ModuleAliases.Count}\n" +
               $"features {Field<IReadOnlyDictionary<string, FletFeatureManifest>>(host, "_features").Count}\n" +
               $"sourceModuleProviders {host.SourceModuleProviders.Count}\n" +
               $"generatedModuleProviders {host.GeneratedModuleProviders.Count}\n";
    }

    private static void AddParameters(List<string> fields, IReadOnlyList<FletNativeParameterInfo> parameters)
    {
        fields.Add(Int(parameters.Count));
        foreach (FletNativeParameterInfo parameter in parameters)
        {
            fields.Add(parameter.Name);
            fields.Add(parameter.TypeName);
            fields.Add(Bool(parameter.IsOptional));
            fields.Add(Bool(parameter.IsReference));
        }
    }

    private static void AddList(List<string> fields, IReadOnlyList<string> values)
    {
        fields.Add(Int(values.Count));
        fields.AddRange(values);
    }

    private static void Line(StringBuilder text, List<string> fields)
    {
        for (int index = 0; index < fields.Count; index++)
        {
            if (index > 0)
                text.Append('\t');
            text.Append(ReferenceEquals(fields[index], NullField) ? NullField : Escape(fields[index]));
        }
        text.Append('\n');
    }

    private static readonly string NullField = "\\N";

    private static string Nullable(string? value) => value ?? NullField;

    private static string Int(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Bool(bool value) => value ? "1" : "0";

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal);

    private static T Field<T>(FletHost host, string name) =>
        (T)typeof(FletHost).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
}
