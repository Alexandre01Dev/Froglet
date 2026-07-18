using System.Text.Json;

using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.InterfaceModel;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

public sealed class NativeInterfaceTests
{
    [Fact]
    public void Host_ExposesDocumentedNativeInterfaces()
    {
        FletHost host = CreateHost();

        NativeFunctionDescriptor function = Assert.Single(host.GetFunctionsForModule("documented"));
        Assert.Equal("Creates a widget with the requested X coordinate.", function.Summary);
        Assert.Equal("Widget", function.ReturnTypeName);
        Assert.Equal("createWidget(x: Number): Widget", function.Signature);
        FletNativeParameterInfo parameter = Assert.Single(function.Parameters);
        Assert.Equal("Initial X coordinate.", parameter.Description);

        NativeEventDescriptor nativeEvent = Assert.Single(host.GetEventsForModule("documented"));
        Assert.Equal("documented.changed", nativeEvent.Name);
        Assert.True(nativeEvent.IsRealTime);
        Assert.False(nativeEvent.MayAllocate);
        Assert.Equal("documented host", nativeEvent.Emitter);
    }

    [Fact]
    public void CompileAndExecute_UsesNativeInterfaceTypes()
    {
        const string source = """
            import documented.createWidget;

            Widget widget = createWidget(42);
            Int result = widget.x;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "native-interface.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(42), result);
    }

    [Fact]
    public void Compile_ReportsNativeParameterTypeMismatches()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("import documented.createWidget; createWidget(\"wrong\");", "native-type-error.flet")
            .Compile(CreateHost());

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1216", diagnostic.Code);
        Assert.Contains("native parameter 'x'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InterfaceGenerator_EmitsNavigableDocumentedDeclarations()
    {
        FletHost host = CreateHost();

        Assert.True(host.TryGetModuleInfo("documented", out FletModuleInfo? module));
        Assert.Equal("documented.fleti", module?.InterfaceFileName);
        string source = FletLibraryInterfaceGenerator.Generate(host, "documented");

        Assert.Contains("module documented;", source, StringComparison.Ordinal);
        Assert.Contains("/// Creates a widget with the requested X coordinate.", source, StringComparison.Ordinal);
        Assert.Contains("/// @param x Initial X coordinate.", source, StringComparison.Ordinal);
        Assert.Contains("native fun createWidget(x: Number): Widget;", source, StringComparison.Ordinal);
        Assert.Contains("native event documented.changed(widget: Widget);", source, StringComparison.Ordinal);
        Assert.Contains("/// Real-time: yes. Allocation during delivery: none.", source, StringComparison.Ordinal);
        Assert.Contains("/// Emitter: documented host.", source, StringComparison.Ordinal);
        Assert.Contains("native type Widget {", source, StringComparison.Ordinal);
        Assert.Contains("native property x: Int;", source, StringComparison.Ordinal);
    }

    [Fact]
    public void InterfaceGenerator_UsesCanonicalModelAndRenderer()
    {
        FletHost host = CreateHost();

        FletLibraryInterfaceModel model = FletLibraryInterfaceGenerator.CreateModel(host, "documented");
        string rendered = FletLibraryInterfaceRenderer.Render(model);
        string serialized = JsonSerializer.Serialize(model);
        FletLibraryInterfaceModel? roundTrip = JsonSerializer.Deserialize<FletLibraryInterfaceModel>(serialized);

        Assert.Equal(FletLibraryInterfaceGenerator.Generate(host, "documented"), rendered);
        Assert.NotNull(roundTrip);
        Assert.Equal(rendered, FletLibraryInterfaceRenderer.Render(roundTrip));
        Assert.Equal("documented", model.ModuleName);
        Assert.Equal("1.0.0", model.LibraryVersion);
        Assert.Equal("V1", model.ApiVersion);
        FletInterfaceFunctionModel function = Assert.Single(model.Functions);
        Assert.Equal("createWidget", function.Name);
        Assert.Equal("Widget", function.ReturnTypeName);
        FletInterfaceEventModel nativeEvent = Assert.Single(model.Events);
        Assert.Equal("documented.changed", nativeEvent.Name);
        FletInterfaceTypeModel type = Assert.Single(model.Types);
        Assert.Equal("Widget", type.Name);
        Assert.Equal(FletInterfaceMemberKind.Property, Assert.Single(type.Members).Kind);
    }

    [Fact]
    public void InterfaceRenderer_IsDeterministicAcrossInputOrderingAndLineEndings()
    {
        FletInterfaceParameterModel parameter = new("value", "Int", description: "Input value.");
        FletInterfaceFunctionModel alpha = new(
            "alpha",
            "First line.\r\nSecond line.",
            "Int",
            [parameter],
            realTimeSafe: true,
            mayAllocate: false);
        FletInterfaceFunctionModel beta = new("beta", "Beta.", "Void");
        FletInterfaceMemberModel read = new(
            "read",
            "Reads the value.",
            "Int",
            FletInterfaceMemberKind.Method);
        FletInterfaceMemberModel value = new(
            "value",
            "Gets the value.",
            "Int",
            FletInterfaceMemberKind.Property,
            isWritable: true);
        FletInterfaceTypeModel type = new("Sample", [value, read]);
        FletInterfaceEventModel first = new("sample.first", "First event.");
        FletInterfaceEventModel second = new("sample.second", "Second event.");
        FletLibraryInterfaceModel unsorted = new(
            "sample",
            "1.0.0",
            "V1",
            [beta, alpha],
            [second, first],
            [type]);
        FletLibraryInterfaceModel sorted = new(
            "sample",
            "1.0.0",
            "V1",
            [alpha, beta],
            [first, second],
            [new FletInterfaceTypeModel("Sample", [read, value])]);

        string actual = FletLibraryInterfaceRenderer.Render(unsorted);

        Assert.Equal(FletLibraryInterfaceRenderer.Render(sorted), actual);
        Assert.DoesNotContain('\r', actual);
        Assert.Contains("/// First line.\n/// Second line.", actual, StringComparison.Ordinal);
        Assert.True(actual.IndexOf("native fun alpha", StringComparison.Ordinal) <
            actual.IndexOf("native fun beta", StringComparison.Ordinal));
        Assert.True(actual.IndexOf("native fun read", StringComparison.Ordinal) <
            actual.IndexOf("native property value", StringComparison.Ordinal));
    }

    [Fact]
    public void InterfaceGenerator_PreservesFallbackSignaturesInCanonicalModel()
    {
        FletHost host = new FletHostBuilder().AddModule(new FallbackModule()).Build();

        string source = FletLibraryInterfaceGenerator.Generate(host, "fallback");

        Assert.Contains(
            "native fun invoke(argument1: Any, arguments?: Any...): Any;",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "native fun call(argument1?: Any, argument2?: Any): Any;",
            source,
            StringComparison.Ordinal);
        Assert.Contains("native property value: Any;", source, StringComparison.Ordinal);
        Assert.Equal(3, source.Split("/// No documentation provided.").Length - 1);
    }

    [Fact]
    public void ManualBuilder_UsesCanonicalNativeTypeConstructorMemberAndEventModel()
    {
        FletHost host = new FletHostBuilder().AddModule(new ManualTypeModule()).Build();

        FletLibraryInterfaceModel model = FletLibraryInterfaceGenerator.CreateModel(host, "manual.types");
        string source = FletLibraryInterfaceRenderer.Render(model);

        FletInterfaceTypeModel type = Assert.Single(model.Types);
        Assert.Equal("ManualThing", type.Name);
        Assert.Equal("A manually registered handle-backed type.", type.Summary);
        Assert.Single(type.Constructors);
        Assert.Equal(2, type.Members.Count);
        Assert.Single(model.Events);
        Assert.Empty(model.Functions);
        Assert.Contains("native init(value: Int);", source, StringComparison.Ordinal);
        Assert.Contains("native fun increment(amount: Int): Int;", source, StringComparison.Ordinal);
        Assert.Contains("native property value: Int;", source, StringComparison.Ordinal);
        Assert.Contains("native event manual.types.changed(value: Int);", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ManualBuilder_ReferenceParameterUsesCanonicalModelWithVmAndIlParity()
    {
        const string source = """
            include manual.refs;

            Int value = 10;
            incrementRef(ref value);
            export Int result = value;
            Int alias = 3;
            aliasRefs(ref alias, ref alias);
            export Int aliasResult = alias;
            """;
        FletHost vmHost = new FletHostBuilder().AddModule(new ManualRefModule()).Build();
        string interfaceSource = FletLibraryInterfaceGenerator.Generate(vmHost, "manual.refs");
        Assert.Contains("native fun incrementRef(ref value: Int): Void;", interfaceSource, StringComparison.Ordinal);
        Assert.Contains(
            "native fun aliasRefs(ref first: Int, ref second: Int): Void;",
            interfaceSource,
            StringComparison.Ordinal);

        FletCompilationResult vmCompilation = FletCompilation.Create(source, "manual-ref.flet").Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, FormatDiagnostics(vmCompilation));
        using FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("result", out FletValue vmResult));
        Assert.True(vm.TryGetGlobal("aliasResult", out FletValue vmAlias));

        FletHost ilHost = new FletHostBuilder().AddModule(new ManualRefModule()).Build();
        FletCompilationResult ilSource = FletCompilation.Create(source, "manual-ref.flet").Compile(ilHost);
        Assert.True(ilSource.IsSuccess, FormatDiagnostics(ilSource));
        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(ilSource.Module!, ilHost).CompileModule();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        using FletIlCompiledModule il = ilCompilation.Module!;
        il.Initialize();
        Assert.True(il.TryGetExportedValue("result", out FletValue ilResult));
        Assert.True(il.TryGetExportedValue("aliasResult", out FletValue ilAlias));
        Assert.Equal(FletValue.FromInteger(15), vmResult);
        Assert.Equal(vmResult, ilResult);
        Assert.Equal(FletValue.FromInteger(33), vmAlias);
        Assert.Equal(vmAlias, ilAlias);
    }

    [Fact]
    public void ManualBuilder_ObjectBackedTypeUsesHostScopedRegistryWithVmAndIlParity()
    {
        const string source = """
            include manual.objects;

            ManualObject value = ManualObject(4);
            value.value = 8;
            ManualObject same = echoObject(value);
            export Bool sameIdentity = same == value;
            export Int result = same.add(2);
            """;
        FletHost vmHost = new FletHostBuilder().AddModule(new ManualObjectModule()).Build();
        NativeTypeDescriptor descriptor = Assert.Single(vmHost.GetTypesForModule("manual.objects"));
        Assert.True(descriptor.IsObjectBacked);
        string interfaceSource = FletLibraryInterfaceGenerator.Generate(vmHost, "manual.objects");
        Assert.Contains("native type ManualObject {", interfaceSource, StringComparison.Ordinal);
        FletCompilationResult vmCompilation = FletCompilation.Create(source, "manual-object.flet").Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, FormatDiagnostics(vmCompilation));
        using FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("sameIdentity", out FletValue vmIdentity));
        Assert.True(vm.TryGetGlobal("result", out FletValue vmResult));

        FletHost ilHost = new FletHostBuilder().AddModule(new ManualObjectModule()).Build();
        FletCompilationResult ilSource = FletCompilation.Create(source, "manual-object.flet").Compile(ilHost);
        Assert.True(ilSource.IsSuccess, FormatDiagnostics(ilSource));
        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(ilSource.Module!, ilHost).CompileModule();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        using FletIlCompiledModule il = ilCompilation.Module!;
        il.Initialize();
        Assert.True(il.TryGetExportedValue("sameIdentity", out FletValue ilIdentity));
        Assert.True(il.TryGetExportedValue("result", out FletValue ilResult));
        Assert.Equal(FletValue.True, vmIdentity);
        Assert.Equal(vmIdentity, ilIdentity);
        Assert.Equal(FletValue.FromInteger(10), vmResult);
        Assert.Equal(vmResult, ilResult);
    }

    [Fact]
    public void CanonicalTypeModel_RejectsConstructorOverloads()
    {
        FletInterfaceConstructorModel first = new("First constructor.");
        FletInterfaceConstructorModel second = new("Second constructor.");

        Assert.Throws<ArgumentException>(() => new FletInterfaceTypeModel(
            "Invalid",
            constructors: [first, second]));
    }

    [Fact]
    public void NativeEventInterface_RejectsOptionalAndDuplicateParameters()
    {
        Assert.Throws<ArgumentException>(() => new FletNativeEventInterface(
            "Invalid optional event.",
            [new FletNativeParameterInfo("value", FletTypeFacts.Int, IsOptional: true)]));
        Assert.Throws<ArgumentException>(() => new FletNativeEventInterface(
            "Invalid duplicate event.",
            [
                new FletNativeParameterInfo("value", FletTypeFacts.Int),
                new FletNativeParameterInfo("value", FletTypeFacts.Int)
            ]));
    }

    [Fact]
    public void CanonicalInterfaces_RejectInvalidReferenceShapes()
    {
        Assert.Throws<ArgumentException>(() => new FletInterfaceParameterModel(
            "value",
            FletTypeFacts.Int,
            isOptional: true,
            isReference: true));
        FletInterfaceFunctionModel aliases = new(
            "aliases",
            "Valid aliases.",
            FletTypeFacts.Void,
            [
                new FletInterfaceParameterModel("first", FletTypeFacts.Int, isReference: true),
                new FletInterfaceParameterModel("second", FletTypeFacts.Int, isReference: true)
            ]);
        Assert.Equal(2, aliases.Parameters.Count(parameter => parameter.IsReference));
        Assert.Throws<ArgumentException>(() => new FletInterfaceEventModel(
            "invalid.changed",
            "Invalid event ref.",
            [new FletInterfaceParameterModel("value", FletTypeFacts.Int, isReference: true)]));
    }

    private static FletHost CreateHost() => new FletHostBuilder()
        .AddModule(new DocumentedModule())
        .Build();

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private sealed class DocumentedModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new(
            "documented",
            new Version(1, 0, 0),
            FletApiVersion.V1,
            "documented.fleti");

        public void Register(FletModuleBuilder module)
        {
            module.NativeEvent(
                "documented.changed",
                new FletNativeEventInterface(
                    "Runs after a documented widget changes.",
                    [new FletNativeParameterInfo("widget", "Widget", Description: "Changed widget.")],
                    isRealTime: true,
                    mayAllocate: false,
                    emitter: "documented host"));
            module.NativeFunction(
                "createWidget",
                1,
                1,
                CreateWidget,
                realTimeSafe: false,
                mayAllocate: true,
                functionInterface: new FletNativeFunctionInterface(
                    "Creates a widget with the requested X coordinate.",
                    "Widget",
                    [new FletNativeParameterInfo("x", FletTypeFacts.Number, false, "Initial X coordinate.")]));
            module.NativeProperty(
                "Widget",
                "x",
                GetX,
                true,
                false,
                new FletNativeMemberInterface("Returns the Widget X coordinate.", FletTypeFacts.Int));
        }

        private static FletCallResult CreateWidget(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromNativeObject("Widget", (long)arguments[0].AsFloat()));

        private static FletCallResult GetX(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromInteger(arguments[0].AsNativeHandle()));
    }

    private sealed class FallbackModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("fallback", new Version(1, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction("invoke", 1, int.MaxValue, ReturnNull);
            module.NativeMethod("Dynamic", "call", 0, 2, ReturnNull);
            module.NativeProperty("Dynamic", "value", ReturnNull);
        }

        private static FletCallResult ReturnNull(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.Null);
    }

    private sealed class ManualTypeModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("manual.types", new Version(1, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeType("ManualThing", "A manually registered handle-backed type.");
            module.NativeConstructor(
                "ManualThing",
                1,
                1,
                ReturnNativeThing,
                constructorInterface: new FletNativeFunctionInterface(
                    "Constructs a manual value.",
                    "ManualThing",
                    [new FletNativeParameterInfo("value", FletTypeFacts.Int)]));
            module.NativeMethod(
                "ManualThing",
                "increment",
                1,
                1,
                ReturnFirstValue,
                memberInterface: new FletNativeMemberInterface(
                    "Returns an incremented value.",
                    FletTypeFacts.Int,
                    [new FletNativeParameterInfo("amount", FletTypeFacts.Int)]));
            module.NativeProperty(
                "ManualThing",
                "value",
                ReturnFirstValue,
                memberInterface: new FletNativeMemberInterface("Gets a value.", FletTypeFacts.Int),
                setter: ReturnNull);
            module.NativeEvent(
                "manual.types.changed",
                new FletNativeEventInterface(
                    "Reports a changed value.",
                    [new FletNativeParameterInfo("value", FletTypeFacts.Int)]));
        }

        private static FletCallResult ReturnNativeThing(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromNativeObject("ManualThing", arguments[0].AsInteger() + 1));

        private static FletCallResult ReturnFirstValue(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(arguments[^1]);

        private static FletCallResult ReturnNull(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.Null);
    }

    private sealed class ManualRefModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("manual.refs", new Version(1, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction(
                "incrementRef",
                1,
                1,
                IncrementRef,
                functionInterface: new FletNativeFunctionInterface(
                    "Increments a referenced value.",
                    FletTypeFacts.Void,
                    [new FletNativeParameterInfo("value", FletTypeFacts.Int, IsReference: true)]));
            module.NativeFunction(
                "aliasRefs",
                2,
                2,
                AliasRefs,
                functionInterface: new FletNativeFunctionInterface(
                    "Mutates aliased references.",
                    FletTypeFacts.Void,
                    [
                        new FletNativeParameterInfo("first", FletTypeFacts.Int, IsReference: true),
                        new FletNativeParameterInfo("second", FletTypeFacts.Int, IsReference: true)
                    ]));
        }

        private static FletCallResult IncrementRef(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments)
        {
            FletReferenceCell cell = arguments[0].AsReferenceCell();
            cell.Value = FletValue.FromInteger(cell.Value.AsInteger() + 5);
            return FletCallResult.Success(FletValue.Null);
        }

        private static FletCallResult AliasRefs(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments)
        {
            FletReferenceCell first = arguments[0].AsReferenceCell();
            FletReferenceCell second = arguments[1].AsReferenceCell();
            if (!ReferenceEquals(first, second))
                return FletCallResult.Failure("TEST0001", "Aliased ref arguments did not share one cell.");
            first.Value = FletValue.FromInteger(first.Value.AsInteger() * 11);
            return FletCallResult.Success(FletValue.Null);
        }
    }

    private sealed class ManualObjectModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("manual.objects", new Version(1, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeObjectType<ManualObject>("ManualObject", "A directly registered CLR object.");
            module.NativeConstructor(
                "ManualObject",
                1,
                1,
                Create,
                constructorInterface: new FletNativeFunctionInterface(
                    "Creates an object.",
                    "ManualObject",
                    [new FletNativeParameterInfo("value", FletTypeFacts.Int)]));
            module.NativeMethod(
                "ManualObject",
                "add",
                1,
                1,
                Add,
                memberInterface: new FletNativeMemberInterface(
                    "Adds to the object.",
                    FletTypeFacts.Int,
                    [new FletNativeParameterInfo("amount", FletTypeFacts.Int)]));
            module.NativeProperty(
                "ManualObject",
                "value",
                GetValue,
                memberInterface: new FletNativeMemberInterface("Gets the value.", FletTypeFacts.Int),
                setter: SetValue);
            module.NativeFunction(
                "echoObject",
                1,
                1,
                Echo,
                functionInterface: new FletNativeFunctionInterface(
                    "Returns the same object.",
                    "ManualObject",
                    [new FletNativeParameterInfo("value", "ManualObject")]));
        }

        private static FletCallResult Create(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(context.RegisterNativeObject(
                "ManualObject",
                new ManualObject(arguments[0].AsInteger())));

        private static FletCallResult Add(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments)
        {
            ManualObject value = context.ResolveNativeObject<ManualObject>("ManualObject", arguments[0]);
            value.Value += arguments[1].AsInteger();
            return FletCallResult.Success(FletValue.FromInteger(value.Value));
        }

        private static FletCallResult GetValue(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments)
        {
            ManualObject value = context.ResolveNativeObject<ManualObject>("ManualObject", arguments[0]);
            return FletCallResult.Success(FletValue.FromInteger(value.Value));
        }

        private static FletCallResult SetValue(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments)
        {
            ManualObject value = context.ResolveNativeObject<ManualObject>("ManualObject", arguments[0]);
            value.Value = arguments[1].AsInteger();
            return FletCallResult.Success(FletValue.Null);
        }

        private static FletCallResult Echo(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments)
        {
            ManualObject value = context.ResolveNativeObject<ManualObject>("ManualObject", arguments[0]);
            return FletCallResult.Success(context.RegisterNativeObject("ManualObject", value));
        }

        private sealed class ManualObject(long value)
        {
            public long Value { get; set; } = value;
        }
    }
}
