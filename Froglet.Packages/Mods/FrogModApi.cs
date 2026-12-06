using System.Text.Json;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.InterfaceModel;
using Froglet.Runtime;

namespace Froglet.Packages.Mods;

/// <summary>
/// What a game shows mod authors of its API: the interfaces of the native modules it gives mods, without their
/// implementations (<c>game-api.json</c>, written by <see cref="Export"/>). A mod project names the file
/// (<c>mod api game-api.json</c>) and <c>frog build --mod</c> compiles against <see cref="StubModules"/>: the same
/// functions, types and events, each failing with FLET6028 if called outside the game.
/// </summary>
public sealed class FrogModApi
{
    public const int CurrentFormat = 1;

    /// <summary>FLET6028: a game API function called where only its description exists.</summary>
    public const string StubCode = "FLET6028";

    public FrogModApi(string game, string version, IReadOnlyList<FletLibraryInterfaceModel> modules)
    {
        Game = game;
        Version = version;
        Modules = modules;
    }

    public string Game { get; }

    /// <summary>The version of the game's API: what mods name in their <c>gameApi</c> range.</summary>
    public string Version { get; }

    public IReadOnlyList<FletLibraryInterfaceModel> Modules { get; }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        MaxDepth = 16
    };

    /// <summary>The description of <paramref name="modules"/> as <paramref name="host"/> registers them.</summary>
    public static byte[] Export(FletHost host, string game, string version, IEnumerable<string> modules)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!Froglet.ProjectSystem.FletPackageMetadata.IsValidName(game))
            throw new ArgumentException($"'{game}' is not a game name (lowercase letters, digits, '_').", nameof(game));
        if (!FletSemanticVersion.TryParse(version, out _))
            throw new ArgumentException($"'{version}' is not a version (1.4.0).", nameof(version));
        FletLibraryInterfaceModel[] models = modules.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(module => FletLibraryInterfaceGenerator.CreateModel(host, module)).ToArray();
        return JsonSerializer.SerializeToUtf8Bytes(new Document(CurrentFormat, game, version, models), Json);
    }

    public static FrogModApi Read(byte[] bytes)
    {
        Document? document;
        try
        {
            document = JsonSerializer.Deserialize<Document>(bytes, Json);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or NotSupportedException)
        {
            throw new FrogModException(StubCode, "the game API description cannot be read: " + exception.Message);
        }
        if (document is null || document.Format != CurrentFormat || document.Modules is null)
            throw new FrogModException(StubCode, $"the game API description is not format {CurrentFormat}.");
        return new FrogModApi(document.Game, document.Version, document.Modules);
    }

    /// <summary>Modules with the API's names and signatures whose functions fail if called (FLET6028).</summary>
    public IReadOnlyList<IFletModule> StubModules() => Modules.Select(model => (IFletModule)new StubModule(model, Game)).ToArray();

    private sealed record Document(int Format, string Game, string Version, IReadOnlyList<FletLibraryInterfaceModel> Modules);

    private sealed class StubModule(FletLibraryInterfaceModel model, string game) : IFletModule
    {
        public FletModuleInfo Info { get; } = new(
            model.ModuleName,
            System.Version.TryParse(model.LibraryVersion, out Version? parsed) ? parsed : new Version(1, 0, 0),
            FletApiVersion.V1);

        private FletNativeFunction Stub(string name) =>
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Failure(
                StubCode, $"'{model.ModuleName}.{name}' runs in {game} only: this is its description, for building mods.");

        public void Register(FletModuleBuilder module)
        {
            foreach (FletInterfaceTypeModel type in model.Types)
            {
                module.NativeType(type.Name, type.Summary);
                foreach (FletInterfaceConstructorModel constructor in type.Constructors)
                {
                    (int minimum, int maximum) = Arity(constructor.Parameters, isVariadic: false);
                    module.NativeConstructor(type.Name, minimum, maximum, Stub(type.Name), constructor.RealTimeSafe,
                        constructor.MayAllocate,
                        new FletNativeFunctionInterface(constructor.Summary, type.Name, Parameters(constructor.Parameters)));
                }
                foreach (FletInterfaceMemberModel member in type.Members)
                {
                    FletNativeMemberInterface memberInterface = new(
                        member.Summary, member.ReturnTypeName, Parameters(member.Parameters), member.IsVariadic);
                    if (member.Kind == FletInterfaceMemberKind.Property)
                    {
                        module.NativeProperty(type.Name, member.Name, Stub(type.Name + "." + member.Name),
                            member.RealTimeSafe, member.MayAllocate, memberInterface,
                            member.IsWritable ? Stub(type.Name + "." + member.Name) : null);
                    }
                    else
                    {
                        (int minimum, int maximum) = Arity(member.Parameters, member.IsVariadic);
                        module.NativeMethod(type.Name, member.Name, minimum, maximum, Stub(type.Name + "." + member.Name),
                            member.RealTimeSafe, member.MayAllocate, memberInterface);
                    }
                }
            }
            foreach (FletInterfaceFunctionModel function in model.Functions)
            {
                (int minimum, int maximum) = Arity(function.Parameters, function.IsVariadic);
                module.NativeFunction(function.Name, minimum, maximum, Stub(function.Name), function.RealTimeSafe,
                    function.MayAllocate,
                    new FletNativeFunctionInterface(function.Summary, function.ReturnTypeName,
                        Parameters(function.Parameters), function.IsVariadic, function.TypeParameters));
            }
            foreach (FletInterfaceEventModel nativeEvent in model.Events)
            {
                module.NativeEvent(nativeEvent.Name, new FletNativeEventInterface(
                    nativeEvent.Summary, Parameters(nativeEvent.Parameters), nativeEvent.IsRealTime,
                    nativeEvent.MayAllocate, nativeEvent.Emitter));
            }
        }

        private static FletNativeParameterInfo[] Parameters(IReadOnlyList<FletInterfaceParameterModel> parameters) =>
            parameters.Select(parameter => new FletNativeParameterInfo(
                parameter.Name, parameter.TypeName, parameter.IsOptional, parameter.Description, parameter.IsReference)).ToArray();

        private static (int Minimum, int Maximum) Arity(IReadOnlyList<FletInterfaceParameterModel> parameters, bool isVariadic)
        {
            int minimum = parameters.Count(parameter => !parameter.IsOptional);
            return (minimum, isVariadic ? int.MaxValue : parameters.Count);
        }
    }
}
