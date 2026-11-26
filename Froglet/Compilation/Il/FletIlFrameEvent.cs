namespace Froglet.Compilation.Il;

/// <summary>
/// The handlers of an event a host calls each frame with one Float, its seconds (<c>game.update</c>,
/// <c>game.fixedUpdate</c>), bound once to typed delegates (<see cref="FletIlCompiledModule.BindFrameEvent"/>): a call
/// neither reflects nor allocates. Each handler starts the module's instruction budget anew, as an invocation does.
/// </summary>
public sealed class FletIlFrameEvent
{
    private readonly FletIlCompiledModule _module;
    private readonly Action<double>[] _handlers;

    internal FletIlFrameEvent(FletIlCompiledModule module, string eventName, Action<double>[] handlers)
    {
        _module = module;
        EventName = eventName;
        _handlers = handlers;
    }

    /// <summary>The event's name.</summary>
    public string EventName { get; }

    /// <summary>
    /// Calls each handler, in the order the source declares them, with <paramref name="seconds"/>. What the generated
    /// code throws comes out as it is (no <see cref="System.Reflection.TargetInvocationException"/> around it); the
    /// module must be initialized and not already executing.
    /// </summary>
    public void Invoke(double seconds)
    {
        _module.EnterFrameEvent();
        FletIlInstructionBudget? budget = _module.Initializer.Budget;
        budget?.BeginGroup();
        try
        {
            foreach (Action<double> handler in _handlers)
                handler(seconds);
        }
        finally
        {
            budget?.EndGroup();
            _module.ExitFrameEvent();
        }
    }
}
