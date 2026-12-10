using System.Security.Cryptography;
using System.Text;

using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.GeneratorIntegration;
using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

public sealed class GeneratedNativeBindingTests
{
    [Fact]
    public void GeneratedModule_ExposesTypedDocumentedDescriptorsAndInterface()
    {
        FletHost host = GeneratedNativeModuleFactory.CreateHost();

        Assert.True(host.TryGetModuleInfo("generated.math", out FletModuleInfo? module));
        Assert.Equal(new Version(1, 2, 3), module!.Version);
        Assert.Equal("generated.math.fleti", module.InterfaceFileName);
        NativeFunctionDescriptor clamp = Assert.Single(
            host.GetFunctionsForModule("generated.math"),
            function => function.Name == "clamp");
        Assert.True(clamp.RealTimeSafe);
        Assert.False(clamp.MayAllocate);
        Assert.Equal("Float64", clamp.ReturnTypeName);
        Assert.Equal("Clamps a value between two limits.", clamp.Summary);
        Assert.Equal("Value to clamp.", clamp.Parameters[0].Description);
        NativeFunctionDescriptor constructor = Assert.Single(
            host.GetFunctionsForModule("generated.math"),
            function => function.DeclaringTypeName == "GeneratedCounter");
        Assert.Equal("GeneratedCounter", constructor.DeclaringTypeName);
        NativeTypeDescriptor nativeType = Assert.Single(
            host.GetTypesForModule("generated.math"),
            type => type.Name == "GeneratedCounter");
        Assert.Equal("GeneratedCounter", nativeType.Name);
        Assert.False(nativeType.IsObjectBacked);
        NativeTypeDescriptor objectType = Assert.Single(
            host.GetTypesForModule("generated.math"),
            type => type.Name == "ManagedCounter");
        Assert.True(objectType.IsObjectBacked);
        NativeMemberDescriptor property = Assert.Single(
            host.GetMembersForModule("generated.math"),
            member => member.TypeName == "GeneratedCounter" && member.Name == "value");
        Assert.True(property.IsWritable);
        NativeEventDescriptor nativeEvent = Assert.Single(host.GetEventsForModule("generated.math"));
        Assert.Equal("generated.math.tick", nativeEvent.Name);
        Assert.True(nativeEvent.IsRealTime);

        string interfaceSource = FletLibraryInterfaceGenerator.Generate(host, "generated.math");
        Assert.Contains(
            "native fun clamp(value: Float64, minimum: Float64, maximum: Float64): Float64;",
            interfaceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "native fun addOffset(value: Int32, offset?: Int32): Int32;",
            interfaceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "native fun echo(text?: String?): String?;",
            interfaceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "native fun addRef(ref value: Int32, amount: Int32): Void;",
            interfaceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "native fun accumulateRefs(ref first: Int32, ref second: Int32): Void;",
            interfaceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "native fun echoCounter(counter: ManagedCounter): ManagedCounter;",
            interfaceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "native fun replaceCounter(ref counter: ManagedCounter): Void;",
            interfaceSource,
            StringComparison.Ordinal);
        Assert.Contains("native type GeneratedCounter {", interfaceSource, StringComparison.Ordinal);
        Assert.Contains("native init(initialValue: Int32);", interfaceSource, StringComparison.Ordinal);
        Assert.Contains("native fun add(amount: Int32): Int32;", interfaceSource, StringComparison.Ordinal);
        Assert.Contains("native fun addTo(ref value: Int32): Void;", interfaceSource, StringComparison.Ordinal);
        Assert.Contains("native property value: Int32;", interfaceSource, StringComparison.Ordinal);
        Assert.Contains("native type ManagedCounter {", interfaceSource, StringComparison.Ordinal);
        Assert.Contains(
            "native fun accumulate(ref first: Int32, ref second: Int32): Void;",
            interfaceSource,
            StringComparison.Ordinal);
        Assert.Contains("native event generated.math.tick(step: Int32);", interfaceSource, StringComparison.Ordinal);
    }

    [Fact]
    public void GeneratedModule_WritesDeterministicMsBuildInterfaceWithoutModelDrift()
    {
        FletHost host = GeneratedNativeModuleFactory.CreateHost();
        string expected = FletLibraryInterfaceGenerator.Generate(host, "generated.math");
        string interfacePath = Path.Combine(
            FindRepositoryRoot(),
            "Tests",
            "Froglet.GeneratorIntegration",
            "obj",
            "Froglet",
            "interfaces",
            "generated.math.fleti");

        byte[] bytes = File.ReadAllBytes(interfacePath);
        Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        string actual = Encoding.UTF8.GetString(bytes);
        // The snapshot takes the line endings of the checkout (CRLF on Windows under core.autocrlf); the generated
        // file's own bytes are pinned below (no '\r', and its SHA-256).
        string snapshot = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            "Tests",
            "Froglet.GeneratorIntegration",
            "Snapshots",
            "generated.math.fleti")).ReplaceLineEndings("\n");
        Assert.Equal(expected, actual);
        Assert.Equal(snapshot, actual);
        Assert.DoesNotContain('\r', actual);
        Assert.Equal(
            "EB2BE8E17211A7240E39EF13BB4C80EF7ED8924228000A662E1D0959CABDEC2B",
            Convert.ToHexString(SHA256.HashData(bytes)));
    }

    [Fact]
    public void GeneratedModule_ExecutesWithVmAndTypedIlParity()
    {
        FletHost vmHost = GeneratedNativeModuleFactory.CreateHost();
        string source = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            "Examples",
            "Froglet",
            "generated_native_attributes.flet"));
        FletCompilationResult vmCompilation = FletCompilation.Create(source, "generated-native.flet").Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, FormatDiagnostics(vmCompilation));
        using FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.InvokeEvent("generated.math.tick", [FletValue.FromInteger(3)]).IsSuccess);

        FletHost ilHost = GeneratedNativeModuleFactory.CreateHost();
        FletCompilationResult ilSource = FletCompilation.Create(source, "generated-native.flet").Compile(ilHost);
        Assert.True(ilSource.IsSuccess, FormatDiagnostics(ilSource));
        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(ilSource.Module!, ilHost).CompileModule();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        using FletIlCompiledModule il = ilCompilation.Module!;
        il.Initialize();
        il.InvokeEventValues("generated.math.tick", FletValue.FromInteger(3));

        foreach (string name in new[]
                 {
                     "clamped", "defaultOffset", "explicitOffset", "missing", "present", "emptyText", "text",
                     "scalarTotal", "rememberedValue", "nativeRefValue", "nativeAliasedRefValue",
                     "nativeFirstRefValue", "nativeSecondRefValue", "nativeLocalAliasedRefValue",
                     "nativeFieldAliasedRefValue", "nativeIndexAliasedRefValue", "counterValue",
                     "nativeMemberRefValue", "nativePropertyAliasedRefValue",
                     "managedAddedValue", "managedPropertyValue", "managedNullableValue", "managedObjectRefValue",
                     "managedAliasedRefValue", "tickValue"
                 })
        {
            Assert.True(vm.TryGetGlobal(name, out FletValue vmValue));
            Assert.True(il.TryGetExportedValue(name, out FletValue ilValue));
            Assert.True(
                vmValue.Equals(ilValue),
                $"Export '{name}' differs: VM={vmValue.ToDisplayString()}, IL={ilValue.ToDisplayString()}.");
        }
        Assert.True(vm.TryGetGlobal("nativeAliasedRefValue", out FletValue aliased));
        Assert.Equal(FletValue.FromInteger(22), aliased);
        Assert.True(vm.TryGetGlobal("nativeFirstRefValue", out FletValue first));
        Assert.Equal(FletValue.FromInteger(11), first);
        Assert.True(vm.TryGetGlobal("nativeSecondRefValue", out FletValue second));
        Assert.Equal(FletValue.FromInteger(31), second);
        Assert.True(vm.TryGetGlobal("nativeLocalAliasedRefValue", out FletValue localAlias));
        Assert.Equal(FletValue.FromInteger(10), localAlias);
        Assert.True(vm.TryGetGlobal("nativeFieldAliasedRefValue", out FletValue fieldAlias));
        Assert.Equal(FletValue.FromInteger(6), fieldAlias);
        Assert.True(vm.TryGetGlobal("nativeIndexAliasedRefValue", out FletValue indexAlias));
        Assert.Equal(FletValue.FromInteger(8), indexAlias);
        Assert.True(vm.TryGetGlobal("nativePropertyAliasedRefValue", out FletValue nativePropertyAlias));
        Assert.Equal(FletValue.FromInteger(46), nativePropertyAlias);
        Assert.True(vm.TryGetGlobal("managedPropertyValue", out FletValue managedProperty));
        Assert.Equal(FletValue.FromInteger(9), managedProperty);
        Assert.True(vm.TryGetGlobal("managedObjectRefValue", out FletValue managedObjectRef));
        Assert.Equal(FletValue.FromInteger(3), managedObjectRef);
        Assert.True(vm.TryGetGlobal("managedAliasedRefValue", out FletValue managedAlias));
        Assert.Equal(FletValue.FromInteger(20), managedAlias);
    }

    [Fact]
    public void GeneratedModule_ReferenceParametersRequireModifierAndInvariantType()
    {
        const string source = """
            include generated.math;

            Int32 missingModifier = 1;
            addRef(missingModifier, 1);
            Float64 wrongType = 1.0;
            addRef(ref wrongType, 1);
            """;

        FletCompilationResult compilation = FletCompilation.Create(source, "native-ref-errors.flet")
            .Compile(GeneratedNativeModuleFactory.CreateHost());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1233");
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1230");
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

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
}
