using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Tiering;

/// <summary>What tiered loading knows about one function.</summary>
/// <param name="Name">The function's name.</param>
/// <param name="Tier">Where it runs now.</param>
/// <param name="CallCount">The calls counted so far (direct calls from bytecode and from the host).</param>
/// <param name="IsCandidate">Whether it may leave the virtual machine at all.</param>
/// <param name="Reason">Why it stays on the virtual machine, or why its compilation was refused; else null.</param>
public sealed record FletTierState(string Name, FletTier Tier, long CallCount, bool IsCandidate, string? Reason);

/// <summary>
/// Froglet code loaded while a program runs — a mod, for example — that starts at once on the virtual machine and
/// moves its hot functions to compiled code in the background, one function at a time, at a call boundary
/// (Docs/froglet/tiered-loading.md).
/// </summary>
/// <remarks>
/// <para>
/// Every function starts on the virtual machine. Each direct call of a function that may move (see
/// <see cref="FletTierEligibility"/>) is counted; the call that reaches <see cref="FletTieringOptions.CallThreshold"/>
/// queues its compilation, and the virtual machine keeps running it meanwhile. When the compiled code is ready it is
/// published in the function's slot, and the next call — from bytecode or from <see cref="InvokeFunction"/> — runs it.
/// A frame already running on the virtual machine finishes there: there is no on-stack replacement.
/// </para>
/// <para>
/// Disposing the module unloads it: the virtual machine is disposed, compiled IL is dropped so its collectible
/// assembly can be collected, and native libraries are freed (dlclose / FreeLibrary).
/// </para>
/// <para>
/// The module is used from one thread, as its virtual machine is; only compilations run elsewhere.
/// </para>
/// </remarks>
public sealed class FletTieredModule : IDisposable
{
    private readonly BytecodeModule _module;
    private readonly FletHost _host;
    private readonly FletTieringOptions _options;
    private readonly FletTier _target;
    private readonly IFletTierCompiler? _compiler;
    private readonly Slot?[] _slots;
    private readonly Dictionary<string, int> _functionIds = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly List<Task> _compilations = [];
    private bool _isDisposed;

    public FletTieredModule(BytecodeModule module, FletHost host, FletTieringOptions? options = null)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _options = options ?? new FletTieringOptions();
        _options.Validate();
        _target = _options.Compiler is { } given
            ? given.Tier
            : _options.Target switch
            {
                FletTierTarget.Il => FletTier.Il,
                FletTierTarget.Native => FletTier.Native,
                FletTierTarget.None => FletTier.VirtualMachine,
                _ => FletIlTier.IsAvailable ? FletTier.Il : FletTier.Native
            };
        if (_target is not (FletTier.Il or FletTier.Native or FletTier.VirtualMachine))
            throw new ArgumentException($"A tier compiler must compile for IL or native code, not {_target}.", nameof(options));
        _compiler = _target == FletTier.VirtualMachine ? null : _options.Compiler ?? FletTierCompilers.Bootstrap(_target);

        IReadOnlyList<FletTierCandidate> candidates = FletTierEligibility.Analyze(module);
        _slots = new Slot?[candidates.Count];
        HashSet<string> ambiguous = new(StringComparer.Ordinal);
        foreach (FletTierCandidate candidate in candidates)
        {
            if (!_functionIds.TryAdd(candidate.Name, candidate.FunctionId))
                ambiguous.Add(candidate.Name);
            _slots[candidate.FunctionId] = new Slot(candidate, Allows(candidate));
        }
        foreach (string name in ambiguous)
            _functionIds.Remove(name);

        VirtualMachine = new FletVirtualMachine(module, host);
        VirtualMachine.AttachCallRedirect(new Redirect(this));
    }

    /// <summary>The virtual machine the module runs on: tier 0.</summary>
    public FletVirtualMachine VirtualMachine { get; }

    /// <summary>The tier hot functions move to (<see cref="FletTier.VirtualMachine"/> when none).</summary>
    public FletTier Target => _target;

    /// <summary>Runs the module's top-level code on the virtual machine.</summary>
    public FletExecutionResult Initialize(FletExecutionOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        return VirtualMachine.Execute(options);
    }

    /// <summary>
    /// Calls a function of the module by name, as <see cref="FletVirtualMachine.InvokeFunction(string, ReadOnlySpan{FletValue}, FletExecutionOptions?)"/>
    /// does, through its compiled code once it has moved.
    /// </summary>
    public FletExecutionResult InvokeFunction(
        string functionName, ReadOnlySpan<FletValue> arguments, FletExecutionOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);
        // A host's call has no instruction to resume after, so the virtual machine never offers it to the redirect:
        // it is offered here, with the same checks the virtual machine makes, and the whole budget of an execution.
        if (VirtualMachine.IsInitialized && VirtualMachine.Debugger is null &&
            _functionIds.TryGetValue(functionName, out int functionId) &&
            _slots[functionId] is { Watched: true } slot &&
            arguments.Length == slot.Candidate.Parameters.Count &&
            TryInvoke(slot, arguments, (options ?? FletExecutionOptions.Default).InstructionBudget,
                out FletValue result, out long spent))
        {
            return FletExecutionResult.Success(result, spent);
        }
        return VirtualMachine.InvokeFunction(functionName, arguments, options);
    }

    /// <summary>Where <paramref name="functionName"/> runs now, or null when the module has no such function.</summary>
    public FletTierState? Describe(string functionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);
        return _functionIds.TryGetValue(functionName, out int functionId) ? Describe(_slots[functionId]!) : null;
    }

    /// <summary>Every function of the module, by id.</summary>
    public IReadOnlyList<FletTierState> Functions => [.. _slots.Select(slot => Describe(slot!))];

    /// <summary>Waits for the compilations queued so far, so a test or a tool sees their outcome.</summary>
    public void WaitForCompilations(TimeSpan timeout)
    {
        Task[] pending;
        lock (_gate)
            pending = [.. _compilations];
        if (!Task.WaitAll(pending, timeout))
            throw new TimeoutException("The tiered compilations did not finish in time.");
    }

    /// <summary>
    /// Unloads the module: waits for its compilations, disposes the virtual machine, drops compiled IL (its
    /// collectible assembly goes at the next collections) and frees native libraries.
    /// </summary>
    public void Dispose()
    {
        Task[] pending;
        lock (_gate)
        {
            if (_isDisposed)
                return;
            _isDisposed = true;
            pending = [.. _compilations];
            _compilations.Clear();
        }
        // A compilation that finishes now sees the module disposed and drops its own code (Publish).
        try
        {
            Task.WaitAll(pending);
        }
        catch (AggregateException)
        {
            // A compilation that failed has nothing to unload.
        }

        VirtualMachine.Dispose();
        foreach (Slot? slot in _slots)
        {
            if (slot is null)
                continue;
            FletTierCode? code = Interlocked.Exchange(ref slot.Code, null);
            code?.Dispose();
        }
    }

    private static FletTierState Describe(Slot slot)
    {
        FletTierCode? code = Volatile.Read(ref slot.Code);
        return new FletTierState(slot.Candidate.Name, code?.Tier ?? FletTier.VirtualMachine,
            Interlocked.Read(ref slot.Calls), slot.Watched, slot.Failure ?? (slot.Watched ? null : slot.Candidate.Reason));
    }

    private bool Allows(FletTierCandidate candidate) => _target switch
    {
        FletTier.Il => candidate.AllowsIl,
        FletTier.Native => candidate.AllowsNative,
        _ => false
    };

    private bool TryInvoke(
        Slot slot, ReadOnlySpan<FletValue> arguments, long instructionsLeft, out FletValue result, out long spent)
    {
        result = FletValue.Null;
        spent = 0;
        if (Volatile.Read(ref slot.Code) is { } code)
            return code.TryInvoke(arguments, instructionsLeft, out result, out spent);

        long calls = Interlocked.Increment(ref slot.Calls);
        if (calls >= _options.CallThreshold &&
            Interlocked.CompareExchange(ref slot.State, Slot.Queued, Slot.Counting) == Slot.Counting)
        {
            Queue(slot);
        }
        return false;
    }

    private void Queue(Slot slot)
    {
        if (!_options.CompileInBackground)
        {
            Compile(slot);
            return;
        }
        lock (_gate)
        {
            if (_isDisposed)
                return;
            _compilations.Add(Task.Run(() => Compile(slot)));
        }
    }

    private void Compile(Slot slot)
    {
        string? failure;
        FletTierCode? code;
        try
        {
            // Compile (whichever compiler the process holds), then load (tiered loading's own, whatever made it).
            FletTierArtifact? artifact = _compiler!.TryCompile(new FletTierRequest(_module, _host, slot.Candidate),
                out failure);
            code = artifact switch
            {
                null => null,
                FletIlTierArtifact il when _target == FletTier.Il => FletIlTier.TryLoad(il, slot.Candidate, out failure),
                FletNativeTierArtifact native when _target == FletTier.Native => FletNativeTier.TryLoad(native,
                    slot.Candidate, _options.CCompiler,
                    _options.NativeCacheDirectory ?? FletNativeTier.DefaultCacheDirectory(), out failure),
                _ => Mismatch(artifact, out failure)
            };
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            code = null;
            failure = $"The {_target} compilation failed: {exception.Message}";
        }

        if (code is null)
        {
            slot.Failure = failure;
            Volatile.Write(ref slot.State, Slot.Refused);
            return;
        }
        lock (_gate)
        {
            if (_isDisposed)
            {
                code.Dispose();
                return;
            }
            // The swap: the next call of the function, on the virtual machine's thread, reads the slot and runs this.
            Volatile.Write(ref slot.Code, code);
            Volatile.Write(ref slot.State, Slot.Published);
        }
    }

    private FletTierCode? Mismatch(FletTierArtifact artifact, out string? failure)
    {
        failure = $"The tier compiler made a {artifact.GetType().Name} for the {_target} tier.";
        return null;
    }

    /// <summary>The compiled code of a function, for tests that check what unloading frees.</summary>
    internal FletTierCode? GetCode(string functionName) =>
        _functionIds.TryGetValue(functionName, out int id) ? Volatile.Read(ref _slots[id]!.Code) : null;

    private sealed class Slot(FletTierCandidate candidate, bool watched)
    {
        public const int Counting = 0;
        public const int Queued = 1;
        public const int Published = 2;
        public const int Refused = 3;

        public FletTierCandidate Candidate { get; } = candidate;
        public bool Watched { get; } = watched;
        public FletTierCode? Code;
        public long Calls;
        public int State;
        public string? Failure;
    }

    private sealed class Redirect(FletTieredModule owner) : IFletCallRedirect
    {
        public bool Watches(int functionId) =>
            (uint)functionId < (uint)owner._slots.Length && owner._slots[functionId] is { Watched: true };

        public bool TryInvoke(
            int functionId,
            ReadOnlySpan<FletValue> arguments,
            long instructionsLeft,
            out FletValue result,
            out long instructionsSpent) =>
            owner.TryInvoke(owner._slots[functionId]!, arguments, instructionsLeft, out result, out instructionsSpent);
    }
}
