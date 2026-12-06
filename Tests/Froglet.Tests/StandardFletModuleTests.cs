using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.InterfaceModel;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class StandardFletModuleTests
{
    [Fact]
    public void PhysicalInterface_ExactlyMatchesTheLiveStandardDescriptor()
    {
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null)).Build();
        Assert.True(host.TryGetModuleInfo("std", out FletModuleInfo? info));
        Assert.NotNull(info);
        FletLibraryInterfaceModel model = FletLibraryInterfaceGenerator.CreateModel(host, info.Name);

        Assert.Equal(info.Name, model.ModuleName);
        Assert.Equal(info.Version.ToString(), model.LibraryVersion);
        Assert.Equal(info.ApiVersion.ToString(), model.ApiVersion);
        Assert.Equal("std.fleti", info.InterfaceFileName);

        NativeFunctionDescriptor[] functions = host.GetFunctionsForModule(info.Name).ToArray();
        NativeMemberDescriptor[] members = host.GetMembersForModule(info.Name).ToArray();
        NativeTypeDescriptor[] types = host.GetTypesForModule(info.Name).ToArray();
        NativeEventDescriptor[] events = host.GetEventsForModule(info.Name).ToArray();
        Assert.Equal(functions.Count(function => !function.IsConstructor), model.Functions.Count);
        Assert.Equal(types.Length, model.Types.Count);
        Assert.Equal(events.Length, model.Events.Count);
        Assert.Equal(members.Length, model.Types.Sum(type => type.Members.Count));
        Assert.Equal(functions.Count(function => function.IsConstructor),
            model.Types.Sum(type => type.Constructors.Count));

        foreach (NativeFunctionDescriptor function in functions.Where(function => !function.IsConstructor))
        {
            Assert.NotNull(function.Interface);
            FletInterfaceFunctionModel actual = Assert.Single(model.Functions, item => item.Name == function.Name);
            Assert.Equal(function.Summary, actual.Summary);
            Assert.Equal(function.ReturnTypeName, actual.ReturnTypeName);
            Assert.Equal(function.Interface.IsVariadic, actual.IsVariadic);
            Assert.Equal(function.RealTimeSafe, actual.RealTimeSafe);
            Assert.Equal(function.MayAllocate, actual.MayAllocate);
            AssertParameters(function.Parameters, actual.Parameters, actual.IsVariadic,
                function.MinimumArguments, function.MaximumArguments);
        }

        foreach (NativeTypeDescriptor type in types)
        {
            FletInterfaceTypeModel actual = Assert.Single(model.Types, item => item.Name == type.Name);
            Assert.Equal(type.Summary, actual.Summary);
            NativeMemberDescriptor[] typeMembers = members.Where(member => member.TypeName == type.Name).ToArray();
            Assert.Equal(typeMembers.Length, actual.Members.Count);
            foreach (NativeMemberDescriptor member in typeMembers)
            {
                Assert.NotNull(member.Interface);
                FletInterfaceMemberModel item = Assert.Single(actual.Members, candidate => candidate.Name == member.Name);
                Assert.Equal(member.Summary, item.Summary);
                Assert.Equal(member.ReturnTypeName, item.ReturnTypeName);
                Assert.Equal(member.Kind == NativeMemberKind.Property
                    ? FletInterfaceMemberKind.Property : FletInterfaceMemberKind.Method, item.Kind);
                Assert.Equal(member.IsWritable, item.IsWritable);
                Assert.Equal(member.Interface.IsVariadic, item.IsVariadic);
                Assert.Equal(member.RealTimeSafe, item.RealTimeSafe);
                Assert.Equal(member.MayAllocate, item.MayAllocate);
                AssertParameters(member.Parameters, item.Parameters, item.IsVariadic,
                    member.MinimumArguments, member.MaximumArguments);
            }

            NativeFunctionDescriptor[] constructors = functions
                .Where(function => function.DeclaringTypeName == type.Name).ToArray();
            Assert.Equal(constructors.Length, actual.Constructors.Count);
            foreach (NativeFunctionDescriptor constructor in constructors)
            {
                Assert.NotNull(constructor.Interface);
                FletInterfaceConstructorModel item = Assert.Single(actual.Constructors);
                // The constructor grammar has no variadic or explicit return slot.
                Assert.False(constructor.Interface.IsVariadic);
                Assert.Equal(type.Name, constructor.ReturnTypeName);
                Assert.Equal(constructor.Summary, item.Summary);
                Assert.Equal(constructor.RealTimeSafe, item.RealTimeSafe);
                Assert.Equal(constructor.MayAllocate, item.MayAllocate);
                AssertParameters(constructor.Parameters, item.Parameters, false,
                    constructor.MinimumArguments, constructor.MaximumArguments);
            }
        }

        foreach (NativeEventDescriptor nativeEvent in events)
        {
            FletInterfaceEventModel actual = Assert.Single(model.Events, item => item.Name == nativeEvent.Name);
            Assert.Equal(nativeEvent.Summary, actual.Summary);
            Assert.Equal(nativeEvent.IsRealTime, actual.IsRealTime);
            Assert.Equal(nativeEvent.MayAllocate, actual.MayAllocate);
            Assert.Equal(nativeEvent.Emitter, actual.Emitter);
            AssertParameters(nativeEvent.Parameters, actual.Parameters, false,
                nativeEvent.Parameters.Count, nativeEvent.Parameters.Count);
        }

        // InterfaceModel has a renderer but no .fleti parser. Exact renderer equality is stronger
        // than a partial parser comparison and catches extras, omissions, flags and documentation.
        // Optional markers carry arity, not explicit default values: neither native descriptor nor
        // InterfaceModel represents default values. See the language-server reader coverage too.
        string physical = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Bundled", "std.core", "interfaces", "std.fleti"));
        Assert.Equal(FletLibraryInterfaceRenderer.Render(model), NormalizeLineEndings(physical));
    }

    private static void AssertParameters(
        IReadOnlyList<FletNativeParameterInfo> expected,
        IReadOnlyList<FletInterfaceParameterModel> actual,
        bool isVariadic,
        int minimumArguments,
        int maximumArguments)
    {
        Assert.Equal(expected.Count, actual.Count);
        Assert.Equal(minimumArguments, actual.Count(parameter => !parameter.IsOptional));
        Assert.Equal(maximumArguments, isVariadic ? int.MaxValue : actual.Count);
        for (int index = 0; index < expected.Count; index++)
        {
            Assert.Equal(expected[index].Name, actual[index].Name);
            Assert.Equal(expected[index].TypeName, actual[index].TypeName);
            Assert.Equal(expected[index].IsOptional, actual[index].IsOptional);
            Assert.Equal(expected[index].IsReference, actual[index].IsReference);
            Assert.Equal(expected[index].Description, actual[index].Description);
        }
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Unable to locate the Froglet repository root.");
    }

    private static string NormalizeLineEndings(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    [Fact]
    public void Str_ExposesItsDisplaySignatureAndRuntimeSafetyMetadata()
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();

        NativeFunctionDescriptor function = Assert.Single(
            host.GetFunctionsForModule("std"), candidate => candidate.Name == "str");

        Assert.Equal("str(value: Any): String", function.Signature);
        Assert.False(function.RealTimeSafe);
        Assert.True(function.MayAllocate);

        FletCompilationResult compilation = FletCompilation.Create("var rendered = str(42);").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("rendered", out FletValue rendered));
        Assert.Equal(FletValue.FromString("42"), rendered);
    }
}
