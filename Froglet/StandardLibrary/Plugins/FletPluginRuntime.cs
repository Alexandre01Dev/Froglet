using System.Runtime.CompilerServices;
using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Hosting;
using Froglet.Mods;
using Froglet.Runtime;
using Froglet.StandardLibrary.Store;

namespace Froglet.StandardLibrary.Plugins;

/// <summary>
/// One plugin a program loaded with std.plugins (Docs/froglet/plugins.md): its code on a machine of its own, and the
/// link that lets the host and the plugin call each other's objects.
/// </summary>
/// <remarks>
/// <para>
/// The plugin runs on its own <see cref="FletVirtualMachine"/>, with its own globals and objects. Nothing of the host is
/// reachable from it except what the host hands it: an object crosses as a <see cref="FletForeignObject"/> whose
/// methods run where the object lives, a list is copied, a number, a Bool, a String or null crosses as it is. A call
/// into the plugin runs under its fuel; a call back into the host runs on the host's stack while the host waits.
/// </para>
/// <para>
/// A reload is transactional: the new code is read, verified, checked against the host's interfaces and its top level
/// run before anything of the old version changes. If any step fails, the old version keeps running and the failure is
/// reported. Once swapped, every object of the old version is stale: a call on it fails with
/// <see cref="StaleCode"/> instead of running code that is gone.
/// </para>
/// </remarks>
internal sealed class FletPluginRuntime : IFletForeignInvoker
{
    /// <summary>The plugin cannot be read, is not Froglet bytecode, or fails the verifier.</summary>
    public const string LoadCode = "FLET3110";

    /// <summary>An interface the host and the plugin both declare does not have the same methods on both sides.</summary>
    public const string InterfaceCode = "FLET3111";

    /// <summary>A capability the plugin needs and was not given, or one its host does not hold itself.</summary>
    public const string CapabilityCode = "FLET3112";

    /// <summary>A call on an object of a plugin that was unloaded, or of a version replaced by a reload.</summary>
    public const string StaleCode = "FLET3113";

    /// <summary>A value that cannot cross between a host and its plugin, or a call std.plugins cannot make.</summary>
    public const string CrossingCode = "FLET3114";

    /// <summary>The plugin's main class cannot be found or made, or the engine asked for is not available.</summary>
    public const string MainCode = "FLET3115";

    private readonly FletVirtualMachine _host;
    private readonly FletHost _hostEnvironment;
    private readonly ConditionalWeakTable<FletObject, FletForeignObject> _proxiesInHost = new();
    private readonly ConditionalWeakTable<FletObject, FletForeignObject> _proxiesInPlugin = new();
    private readonly Dictionary<FletClass, FletClass> _proxyClasses = new(ReferenceEqualityComparer.Instance);
    private readonly List<FletValue> _unloadActions = [];
    private readonly List<FletValue> _reloadHooks = [];
    private (FletStoreReload Plan, FletVirtualMachine Old, FletVirtualMachine Fresh)? _pending;
    private FletValue? _main;

    private FletPluginRuntime(FletVirtualMachine host, FletHost hostEnvironment, FletPluginOptions options)
    {
        _host = host;
        _hostEnvironment = hostEnvironment;
        Options = options;
    }

    public FletPluginOptions Options { get; private set; }

    /// <summary>The plugin's machine, or null once unloaded.</summary>
    public FletVirtualMachine? Plugin { get; private set; }

    /// <summary>0 for the first version, one more at each reload and at the unload.</summary>
    public int Generation { get; private set; }

    /// <summary>The instructions the plugin ran since it was loaded, over every call.</summary>
    public long FuelSpent { get; private set; }

    public bool IsLoaded => Plugin is not null;

    /// <summary>What the last reload did with the plugin's state, one line a field (empty before any reload).</summary>
    public IReadOnlyList<string> LastReport { get; private set; } = [];

    /// <summary>Loads the plugin <paramref name="options"/> names for the program running on <paramref name="host"/>.</summary>
    public static FletPluginRuntime Load(FletVirtualMachine host, FletHost hostEnvironment, FletPluginOptions options)
    {
        FletPluginRuntime runtime = new(host, hostEnvironment, options);
        runtime.Plugin = runtime.Start(options);
        return runtime;
    }

    /// <summary>Replaces the plugin's code with the file <paramref name="options"/> names, or keeps the old one.</summary>
    public void Reload(FletPluginOptions options)
    {
        FletVirtualMachine? old = Plugin ?? throw new FletPluginException(StaleCode, $"the plugin '{Options.Path}' was unloaded.");
        FletVirtualMachine fresh = Start(options);
        try
        {
            LastReport = CarryState(old, fresh, options.Store);
        }
        catch
        {
            fresh.Dispose();
            throw;
        }
        Plugin = fresh;
        Options = options;
        Generation++;
        _main = null;
        old.Dispose();
    }

    /// <summary>Runs the actions the host registered for the unload, then lets the plugin's machine go.</summary>
    public void Unload()
    {
        if (Plugin is not { } plugin)
            return;
        Plugin = null;
        Generation++;
        _main = null;
        List<FletValue> actions = [.. _unloadActions];
        _unloadActions.Clear();
        IFletObjectRuntime host = _host;
        foreach (FletValue action in actions)
            host.CallFunction(action, []);
        plugin.Dispose();
    }

    /// <summary>Registers a function of the host to call when the plugin is unloaded.</summary>
    public void OnUnload(FletValue action) => _unloadActions.Add(action);

    /// <summary>Registers a function of the host to call during each reload, before the store policy decides.</summary>
    public void OnReload(FletValue action) => _reloadHooks.Add(action);

    /// <summary>The reload a migration hook is looking at; outside a hook, a refusal.</summary>
    private (FletStoreReload Plan, FletVirtualMachine Old, FletVirtualMachine Fresh) Pending =>
        _pending ?? throw new FletPluginException(FletStoreReload.RefusedCode,
            "a store change is read and written only inside the plugin's onReload hook, while the reload runs.");

    /// <summary>The old version's store fields, flat (name, type, value, …), their values as the host holds them.</summary>
    public FletValue PendingOld()
    {
        (FletStoreReload plan, FletVirtualMachine old, _) = Pending;
        List<FletValue> flat = [];
        foreach ((FletStoreField field, FletValue value) in plan.Old)
        {
            flat.Add(FletValue.FromString(field.Name));
            flat.Add(FletValue.FromString(field.Type));
            flat.Add(Carry(value, old, _host));
        }
        return ListIn(_host, flat);
    }

    /// <summary>The new version's store fields, flat (name, type, initial value, …).</summary>
    public FletValue PendingIncoming()
    {
        (FletStoreReload plan, _, FletVirtualMachine fresh) = Pending;
        List<FletValue> flat = [];
        foreach (FletStoreField field in plan.Incoming)
        {
            flat.Add(FletValue.FromString(field.Name));
            flat.Add(FletValue.FromString(field.Type));
            flat.Add(Carry(fresh.ReadGlobalFor(field.Slot), fresh, _host));
        }
        return ListIn(_host, flat);
    }

    /// <summary>The conflicts the policy will decide, as text: <c>removed bonus (Int)</c>, <c>retyped hp (String -> Int)</c>.</summary>
    public FletValue PendingConflicts()
    {
        (FletStoreReload plan, _, FletVirtualMachine fresh) = Pending;
        return ListIn(_host, plan.Conflicts((value, from, to) => FletStoreReload.CarryData(value, from, to, fresh))
            .Select(FletValue.FromString).ToList());
    }

    /// <summary>A migration hook writes <paramref name="value"/> of the host into the new version's field.</summary>
    public void PendingSet(string name, FletValue value)
    {
        (FletStoreReload plan, _, FletVirtualMachine fresh) = Pending;
        FletValue carried = FletStoreReload.CarryData(value, "Any", "Any", fresh) ?? throw new FletPluginException(
            FletStoreReload.RefusedCode,
            $"the store field '{name}' is given data a reload can carry: numbers, Bools, Strings, null, lists, maps, " +
            "records and enums of these, not an object of a class or a function.");
        Run(() => plan.Set(name, carried));
    }

    /// <summary>A migration hook lets the conflict on <paramref name="name"/> through.</summary>
    public void PendingAccept(string name) => Pending.Plan.Accept(name);

    private static FletValue ListIn(FletVirtualMachine machine, List<FletValue> items)
    {
        IFletObjectRuntime runtime = machine;
        FletValue list = runtime.CreateDefaultList(FletListForm.General);
        foreach (FletValue item in items)
            list.AsList().Add(item);
        return list;
    }

    private static void Run(System.Action action)
    {
        try
        {
            action();
        }
        catch (FletStoreException failure)
        {
            throw new FletPluginException(failure.Code, failure.Message);
        }
    }

    /// <summary>The plugin's main object, made once per version, as the host sees it.</summary>
    public FletValue Main()
    {
        if (_main is { } made)
            return made;
        FletVirtualMachine plugin = Alive();
        FletClass main = FindMain(plugin.LoadedModule, Options.Main);
        _main = Construct(main, []);
        return _main.Value;
    }

    /// <summary>A new object of the plugin's exported class <paramref name="className"/>, as the host sees it.</summary>
    public FletValue Create(string className, IReadOnlyList<FletValue> arguments)
    {
        FletVirtualMachine plugin = Alive();
        FletClass? found = plugin.LoadedModule.Classes.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, className, StringComparison.Ordinal) ||
            candidate.Name.EndsWith("." + className, StringComparison.Ordinal));
        if (found is null || found.IsInterface || found.IsAbstract)
        {
            throw new FletPluginException(MainCode,
                $"the plugin '{Options.Path}' has no class '{className}' that can be made (its classes: " +
                $"{string.Join(", ", ConcreteClasses(plugin.LoadedModule).Select(candidate => candidate.Name))}).");
        }
        return Construct(found, arguments);
    }

    /// <summary>Calls the plugin's top-level function <paramref name="name"/>: the dynamic way, by its name.</summary>
    public FletValue Call(string name, IReadOnlyList<FletValue> arguments)
    {
        FletVirtualMachine plugin = Alive();
        int id = -1;
        for (int index = 0; index < plugin.LoadedModule.Functions.Count; index++)
        {
            if (string.Equals(plugin.LoadedModule.Functions[index].Name, name, StringComparison.Ordinal))
            {
                id = index;
                break;
            }
        }
        if (id < 0)
            throw new FletPluginException(MainCode, $"the plugin '{Options.Path}' has no function '{name}'.");
        FletValue[] carried = arguments.Select(value => Carry(value, _host, plugin)).ToArray();
        return Carry(RunInPlugin(plugin, id, carried, name), plugin, _host);
    }

    /// <summary>Whether a value the host holds is an object of this plugin's current version.</summary>
    public bool IsCurrent(FletForeignObject proxy) =>
        Plugin is { } plugin && ReferenceEquals(proxy.Target.Owner, plugin) && proxy.Generation == Generation;

    FletRuntimeError? IFletForeignInvoker.Invoke(
        FletVirtualMachine caller,
        FletForeignObject receiver,
        string methodName,
        ReadOnlySpan<FletValue> arguments,
        out FletValue result)
    {
        result = FletValue.Null;
        try
        {
            if (receiver.Target.Owner is not FletVirtualMachine owner)
                throw new FletPluginException(CrossingCode, "the object belongs to no machine std.plugins knows.");
            bool intoPlugin = !ReferenceEquals(owner, _host);
            if (intoPlugin && (!ReferenceEquals(owner, Plugin) || receiver.Generation != Generation))
            {
                throw new FletPluginException(StaleCode,
                    Plugin is null
                        ? $"'{receiver.ClassDefinition.Name}.{methodName}': the plugin '{Options.Path}' was unloaded."
                        : $"'{receiver.ClassDefinition.Name}.{methodName}': this object was made by a version of the " +
                          $"plugin '{Options.Path}' that was reloaded since; ask the plugin for a new one.");
            }
            FletMethod? method = receiver.Target.ClassDefinition.FindMethod(methodName);
            if (method is null || method.IsAbstract || method.FunctionId < 0)
            {
                throw new FletPluginException(CrossingCode,
                    $"'{receiver.ClassDefinition.Name}' has no method '{methodName}' on the other side.");
            }
            FletValue[] carried = new FletValue[arguments.Length + 1];
            carried[0] = FletValue.FromObject(receiver.Target);
            for (int index = 0; index < arguments.Length; index++)
                carried[index + 1] = Carry(arguments[index], caller, owner);
            string what = $"{receiver.ClassDefinition.Name}.{methodName}";
            FletValue answer = intoPlugin
                ? RunInPlugin(owner, method.FunctionId, carried, what)
                : RunInHost(method.FunctionId, carried, what);
            result = Carry(answer, owner, caller);
            return null;
        }
        catch (FletPluginException failure)
        {
            return new FletRuntimeError(failure.Code, failure.Message, string.Empty, default, default);
        }
    }

    private FletVirtualMachine Alive() =>
        Plugin ?? throw new FletPluginException(StaleCode, $"the plugin '{Options.Path}' was unloaded.");

    // ── Loading ──────────────────────────────────────────────────────────────────────────────────────────────────────

    private FletVirtualMachine Start(FletPluginOptions options)
    {
        if (options.Engine is not ("auto" or "vm"))
        {
            throw new FletPluginException(MainCode,
                $"the engine '{options.Engine}' is not available to plugins yet: use 'vm' or 'auto' (both run the " +
                "plugin on a virtual machine of its own).");
        }
        FletRuntimeGrants grants = GrantsFor(options);
        string path = _hostEnvironment.Grants.FullPath(options.Path);
        if (_hostEnvironment.Grants.CheckRead(path) is { } refused)
            throw new FletPluginException(FletRuntimeGrants.RefusedCode, $"loading the plugin '{options.Path}': {refused}");
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new FletPluginException(LoadCode, $"cannot read the plugin '{options.Path}': {exception.Message}");
        }

        FletHost environment = _hostEnvironment.CreatePluginHost(grants);
        BytecodeModule module;
        try
        {
            module = FletBytecodeFile.Read(bytes, environment);
        }
        catch (FletBytecodeFormatException exception)
        {
            throw new FletPluginException(LoadCode, $"the plugin '{options.Path}' is not usable bytecode: {exception.Reason}");
        }

        IReadOnlyList<FletVerificationError> errors =
            FletBytecodeVerifier.Verify(module, environment, allowedModules: null, CapabilityKinds(options.Caps));
        if (errors.Count > 0)
        {
            FletVerificationError first = errors[0];
            string code = first.Code == FletBytecodeVerifier.ImportCode ? CapabilityCode : LoadCode;
            throw new FletPluginException(code,
                $"the plugin '{options.Path}' was refused: " + string.Join("; ", errors.Take(5).Select(error => error.Message)));
        }

        CheckSharedInterfaces(module, options.Path);
        FindMain(module, options.Main);

        FletVirtualMachine plugin = new(module, environment);
        FletExecutionResult top = plugin.Execute(new FletExecutionOptions { InstructionBudget = Budget(options) });
        FuelSpent += top.ExecutedInstructionCount;
        if (!top.IsSuccess)
        {
            plugin.Dispose();
            throw Failed(top.Error!, $"the top level of the plugin '{options.Path}'", options);
        }
        return plugin;
    }

    private static long Budget(FletPluginOptions options) => options.Fuel < 0 ? long.MaxValue : options.Fuel;

    /// <summary>
    /// The grants a plugin runs with: those its <c>caps</c> list, each of which the host must hold itself, so that a
    /// plugin never reaches further than the program that loaded it.
    /// </summary>
    private FletRuntimeGrants GrantsFor(FletPluginOptions options)
    {
        FletRuntimeGrants host = _hostEnvironment.Grants;
        List<string>? net = null;
        List<string> write = [];
        List<string> read = [];
        List<string>? env = null;
        foreach (string cap in options.Caps)
        {
            int colon = cap.IndexOf(':');
            string kind = colon < 0 ? cap : cap[..colon];
            string? word = colon < 0 ? null : cap[(colon + 1)..];
            string? refusal;
            switch (kind)
            {
            case "net":
                net ??= [];
                if (word is null)
                    refusal = host.IsUnrestricted || host.Net is { Count: 0 } ? null : "the host is not granted every endpoint";
                else
                {
                    int portColon = word.LastIndexOf(':');
                    bool hasPort = portColon > 0 && int.TryParse(word[(portColon + 1)..], out _);
                    refusal = host.CheckNet(hasPort ? word[..portColon] : word,
                        hasPort ? int.Parse(word[(portColon + 1)..]) : null);
                    net.Add(word);
                }
                break;
            case "fs":
                refusal = host.CheckWrite(host.FullPath(word ?? "."));
                write.Add(word ?? ".");
                break;
            case "fs-read":
                refusal = host.CheckRead(host.FullPath(word ?? "."));
                read.Add(word ?? ".");
                break;
            case "env":
                env ??= [];
                refusal = word is null
                    ? (host.IsUnrestricted || host.Env is { Count: 0 } ? null : "the host is not granted every variable")
                    : host.CheckEnv(word.TrimEnd('*'));
                if (word is not null)
                    env.Add(word);
                break;
            case "process":
                refusal = host.IsUnrestricted ? null : "the host itself runs under its project's grants";
                break;
            case "plugin":
                refusal = null;
                break;
            default:
                throw new FletPluginException(CapabilityCode,
                    $"'{cap}' is not a capability a plugin can be given: net, fs, fs-read, env, process or plugin, " +
                    "with an endpoint, a folder or a variable after a colon (\"net:api.example.com:443\").");
            }
            if (refusal is not null)
            {
                throw new FletPluginException(CapabilityCode,
                    $"the plugin '{options.Path}' cannot be given '{cap}', which its host does not hold: {refusal}");
            }
        }
        if (net is null && write.Count == 0 && read.Count == 0 && env is null)
            return FletRuntimeGrants.None;
        try
        {
            return FletRuntimeGrants.Create(host.BaseDirectory ?? Directory.GetCurrentDirectory(), net, write, read, env,
                holder: $"the plugin '{options.Path}'");
        }
        catch (ArgumentException exception)
        {
            throw new FletPluginException(CapabilityCode, $"the plugin '{options.Path}': {exception.Message}");
        }
    }

    /// <summary>The capability names a plugin's <c>caps</c> let its code reach, as host modules declare them.</summary>
    private static IReadOnlyCollection<string> CapabilityKinds(IReadOnlyList<string> caps)
    {
        HashSet<string> kinds = new(StringComparer.Ordinal);
        foreach (string cap in caps)
        {
            int colon = cap.IndexOf(':');
            string kind = colon < 0 ? cap : cap[..colon];
            kinds.Add(kind);
            if (kind == FletRuntimeGrants.FsRead)
                kinds.Add("fs");
            if (kind == "net")
                kinds.Add("http");
            if (kind == "plugin")
                kinds.Add("fs");
        }
        return kinds;
    }

    /// <summary>
    /// Every interface the host and the plugin both declare, by name, must have the same methods on both sides (name,
    /// number of parameters, return type): the contract they share, compiled twice, must be one contract. A plugin built
    /// against an older version of a shared interface is refused here, before any of its code runs.
    /// </summary>
    private void CheckSharedInterfaces(BytecodeModule plugin, string path)
    {
        Dictionary<string, FletClass> hostInterfaces = _host.LoadedModule.Classes
            .Where(candidate => candidate.IsInterface)
            .GroupBy(candidate => candidate.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        List<string> problems = [];
        foreach (FletClass theirs in plugin.Classes.Where(candidate => candidate.IsInterface))
        {
            if (!hostInterfaces.TryGetValue(theirs.Name, out FletClass? ours))
                continue;
            foreach (FletMethod method in ours.Methods)
            {
                FletMethod? match = theirs.FindMethod(method.Name);
                if (match is null)
                    problems.Add($"{ours.Name}.{method.Name} is missing in the plugin's version");
                else if (match.ParameterCount != method.ParameterCount || !SameType(match.ReturnTypeName, method.ReturnTypeName))
                    problems.Add($"{ours.Name}.{method.Name} has another signature in the plugin's version");
            }
            foreach (FletMethod method in theirs.Methods)
            {
                if (ours.FindMethod(method.Name) is null)
                    problems.Add($"{ours.Name}.{method.Name} exists only in the plugin's version");
            }
        }
        if (problems.Count > 0)
        {
            throw new FletPluginException(InterfaceCode,
                $"the plugin '{path}' was built against another version of the interfaces it shares with its host: " +
                string.Join("; ", problems.Take(8)) + ". Rebuild it against the host's version.");
        }
    }

    private static bool SameType(string? left, string? right) =>
        string.Equals(left ?? FletTypeFacts.Any, right ?? FletTypeFacts.Any, StringComparison.Ordinal);

    private static IEnumerable<FletClass> ConcreteClasses(BytecodeModule module) =>
        module.Classes.Where(candidate => !candidate.IsInterface && !candidate.IsAbstract && candidate.IsExported);

    /// <summary>
    /// The plugin's main class: the one <c>main</c> names, or else its one exported class that implements an interface
    /// its host also declares.
    /// </summary>
    private FletClass FindMain(BytecodeModule module, string mainName)
    {
        if (mainName.Length > 0)
        {
            return module.Classes.FirstOrDefault(candidate => !candidate.IsInterface && !candidate.IsAbstract &&
                       (candidate.Name == mainName || candidate.Name.EndsWith("." + mainName, StringComparison.Ordinal)))
                   ?? throw new FletPluginException(MainCode,
                       $"the plugin '{Options.Path}' has no class '{mainName}' to start (its classes: " +
                       $"{string.Join(", ", ConcreteClasses(module).Select(candidate => candidate.Name))}).");
        }
        HashSet<string> shared = new(_host.LoadedModule.Classes.Where(candidate => candidate.IsInterface)
            .Select(candidate => candidate.Name), StringComparer.Ordinal);
        FletClass[] candidates = ConcreteClasses(module)
            .Where(candidate => candidate.AssignableTypeNames.Any(shared.Contains) || candidate.InterfaceNames.Any(shared.Contains))
            .ToArray();
        return candidates.Length switch
        {
            1 => candidates[0],
            0 => throw new FletPluginException(MainCode,
                $"the plugin '{Options.Path}' exports no class that implements an interface its host declares; name its " +
                "main class with main: \"ClassName\"."),
            _ => throw new FletPluginException(MainCode,
                $"the plugin '{Options.Path}' has several classes its host could start " +
                $"({string.Join(", ", candidates.Select(candidate => candidate.Name))}); name one with main: \"ClassName\".")
        };
    }

    private FletValue Construct(FletClass definition, IReadOnlyList<FletValue> arguments)
    {
        FletVirtualMachine plugin = Alive();
        FletObject made = plugin.NewObjectFor(definition);
        FletConstructor? constructor = definition.Constructors.FirstOrDefault(candidate =>
            candidate.Name is null && candidate.Parameters.Count == arguments.Count);
        if (constructor is null && (definition.Constructors.Count > 0 || arguments.Count > 0))
        {
            throw new FletPluginException(MainCode,
                $"the plugin's class '{definition.Name}' has no constructor that takes {arguments.Count} argument(s).");
        }
        FletValue value = FletValue.FromObject(made);
        if (constructor is not null)
        {
            FletValue[] carried = new FletValue[arguments.Count + 1];
            carried[0] = value;
            for (int index = 0; index < arguments.Count; index++)
                carried[index + 1] = Carry(arguments[index], _host, plugin);
            FletValue answer = RunInPlugin(plugin, constructor.FunctionId, carried, definition.Name);
            if (answer.Kind == FletValueKind.Object)
                value = answer;
        }
        return Carry(value, plugin, _host);
    }

    // ── Calls ────────────────────────────────────────────────────────────────────────────────────────────────────────

    private FletValue RunInPlugin(FletVirtualMachine plugin, int functionId, FletValue[] arguments, string what)
    {
        FletExecutionResult outcome = plugin.RunFunctionFor(functionId, arguments, Budget(Options));
        FuelSpent += outcome.ExecutedInstructionCount;
        if (!outcome.IsSuccess)
            throw Failed(outcome.Error!, $"'{what}' in the plugin '{Options.Path}'", Options);
        return outcome.Value;
    }

    private FletValue RunInHost(int functionId, FletValue[] arguments, string what)
    {
        FletExecutionResult outcome = _host.RunFunctionFor(functionId, arguments, long.MaxValue);
        if (!outcome.IsSuccess)
            throw new FletPluginException(outcome.Error!.Code, $"'{what}', called by the plugin '{Options.Path}': {outcome.Error.Message}");
        return outcome.Value;
    }

    private static FletPluginException Failed(FletRuntimeError error, string where, FletPluginOptions options) =>
        error.Code == "FLET5001"
            ? new FletPluginException("FLET5001", $"{where} ran out of fuel ({options.Fuel} instructions per call).")
            : new FletPluginException(error.Code, $"{where} failed: {error.Message}");

    // ── Values crossing ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A value of <paramref name="from"/> as <paramref name="to"/> holds it.</summary>
    private FletValue Carry(FletValue value, FletVirtualMachine from, FletVirtualMachine to)
    {
        switch (value.Kind)
        {
        case FletValueKind.Null:
        case FletValueKind.Bool:
        case FletValueKind.Integer:
        case FletValueKind.Float:
        case FletValueKind.String:
        case FletValueKind.Error:
        case FletValueKind.Length:
        case FletValueKind.LengthUnit:
            return value;
        case FletValueKind.List:
        {
            IFletObjectRuntime target = to;
            FletValue copy = target.CreateDefaultList(FletListForm.General);
            FletList list = copy.AsList();
            foreach (FletValue item in value.AsList())
                list.Add(Carry(item, from, to));
            return copy;
        }
        case FletValueKind.Object:
            return FletValue.FromObject(Proxy(value.AsObject(), to));
        default:
            throw new FletPluginException(CrossingCode,
                $"a value of kind {value.Kind} cannot cross between a plugin and its host yet: numbers, Bools, Strings, " +
                "null, errors, lists of these and objects (through the interfaces they implement) can.");
        }
    }

    private FletObject Proxy(FletObject value, FletVirtualMachine to)
    {
        if (value is FletForeignObject foreign)
        {
            if (ReferenceEquals(foreign.Target.Owner, to))
                return foreign.Target;
            value = foreign.Target;
        }
        if (ReferenceEquals(value.Owner, to))
            return value;
        bool intoHost = ReferenceEquals(to, _host);
        ConditionalWeakTable<FletObject, FletForeignObject> table = intoHost ? _proxiesInHost : _proxiesInPlugin;
        if (table.TryGetValue(value, out FletForeignObject? known) && (!intoHost || known.Generation == Generation))
            return known;
        if (!_proxyClasses.TryGetValue(value.ClassDefinition, out FletClass? proxyClass))
        {
            proxyClass = FletForeignObject.ProxyClassOf(value.ClassDefinition);
            _proxyClasses[value.ClassDefinition] = proxyClass;
        }
        FletForeignObject made = new(to, proxyClass, this, value, Generation, to.NextIdentityFor());
        table.AddOrUpdate(value, made);
        Registry.Add(made, this);
        return made;
    }

    /// <summary>Which runtime a proxy belongs to, so that <c>plugins.of(instance)</c> finds the plugin of an object.</summary>
    internal static ConditionalWeakTable<FletForeignObject, FletPluginRuntime> Registry { get; } = new();

    // ── Reload ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The state the new version starts with. A plugin that declares store fields (<c>store var</c>, either version)
    /// goes through std.store: its fields carried, its hooks run, its policy held (Docs/froglet/store.md). One that
    /// declares none keeps the older rule, <see cref="KeepScalarGlobals"/>.
    /// </summary>
    private List<string> CarryState(FletVirtualMachine old, FletVirtualMachine fresh, FletStorePolicy policy)
    {
        IReadOnlyList<FletStoreField> before = FletStoreReload.FieldsOf(old.LoadedModule, old.ReadGlobalFor);
        FletStoreReload plan = new(
            before.Select(field => (field, old.ReadGlobalFor(field.Slot))).ToList(),
            FletStoreReload.FieldsOf(fresh.LoadedModule, fresh.ReadGlobalFor),
            policy);
        if (!plan.UsesStore)
            return KeepScalarGlobals(old, fresh);
        _pending = (plan, old, fresh);
        try
        {
            IFletObjectRuntime host = _host;
            foreach (FletValue hook in _reloadHooks.ToArray())
                host.CallFunction(hook, []);
            Run(() => plan.Apply((value, from, to) => FletStoreReload.CarryData(value, from, to, fresh), fresh.WriteGlobalFor));
            return plan.Report;
        }
        finally
        {
            _pending = null;
        }
    }

    /// <summary>
    /// The state a developer reached survives an edit: each global of the new code whose name the old code had, holding
    /// a Bool, an Int, a Float or a String of the same kind in both, takes the old value (Embed.flet's rule). Anything else
    /// starts over from its initialiser.
    /// </summary>
    private static List<string> KeepScalarGlobals(FletVirtualMachine old, FletVirtualMachine fresh)
    {
        List<string> report = [];
        Dictionary<string, int> before = new(StringComparer.Ordinal);
        for (int slot = 0; slot < old.LoadedModule.GlobalNames.Count; slot++)
            before.TryAdd(old.LoadedModule.GlobalNames[slot], slot);
        for (int slot = 0; slot < fresh.LoadedModule.GlobalNames.Count; slot++)
        {
            if (!before.TryGetValue(fresh.LoadedModule.GlobalNames[slot], out int oldSlot))
                continue;
            FletValue kept = old.ReadGlobalFor(oldSlot);
            FletValue now = fresh.ReadGlobalFor(slot);
            if (kept.Kind == now.Kind && kept.Kind is FletValueKind.Bool or FletValueKind.Integer or FletValueKind.Float
                    or FletValueKind.String)
            {
                fresh.WriteGlobalFor(slot, kept);
                report.Add("kept " + fresh.LoadedModule.GlobalNames[slot]);
            }
        }
        return report;
    }
}

/// <summary>How a plugin is loaded: its file, its engine, its fuel per call, its capabilities, its main class.</summary>
internal sealed record FletPluginOptions(string Path, string Engine, long Fuel, IReadOnlyList<string> Caps, string Main)
{
    /// <summary>What a reload does with removed and retyped store fields (std.store).</summary>
    public FletStorePolicy Store { get; init; } = FletStorePolicy.Default;
}

/// <summary>A refusal of std.plugins, reported to the program as a Froglet error with <see cref="Code"/>.</summary>
internal sealed class FletPluginException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
