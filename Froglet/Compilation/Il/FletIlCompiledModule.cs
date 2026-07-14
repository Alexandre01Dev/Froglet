using Froglet.Runtime;

namespace Froglet.Compilation.Il;

/// <summary>Represents one generated IL artifact containing module initialization and event handlers.</summary>
public sealed class FletIlCompiledModule
{
    private readonly IReadOnlyDictionary<int, FletIlCompiledFunction> _functions;
    private readonly IReadOnlyDictionary<string, FletIlCompiledFunction> _eventHandlers;

    internal FletIlCompiledModule(
        FletIlCompiledFunction initializer,
        IReadOnlyDictionary<string, FletIlCompiledFunction> eventHandlers,
        IReadOnlyDictionary<int, FletIlCompiledFunction> functions)
    {
        Initializer = initializer ?? throw new ArgumentNullException(nameof(initializer));
        _eventHandlers = eventHandlers ?? throw new ArgumentNullException(nameof(eventHandlers));
        _functions = functions ?? throw new ArgumentNullException(nameof(functions));
    }

    /// <summary>Gets the generated module initializer.</summary>
    public FletIlCompiledFunction Initializer { get; }

    /// <summary>Gets the generated event handlers keyed by their Froglet event name.</summary>
    public IReadOnlyDictionary<string, FletIlCompiledFunction> EventHandlers => _eventHandlers;

    /// <summary>Runs the module initializer and preserves its generated global state for later events.</summary>
    public object? Initialize() => Initializer.Invoke();

    /// <summary>Invokes an event handler from this generated module.</summary>
    public object? InvokeEvent(string eventName, params object?[] arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        if (!_eventHandlers.TryGetValue(eventName, out FletIlCompiledFunction? handler))
        {
            throw new KeyNotFoundException(
                $"Froglet event '{eventName}' was not declared in the compiled module.");
        }

        return handler.Invoke(arguments);
    }

    /// <summary>Invokes an event using Froglet values, converting them to the generated event signature.</summary>
    public object? InvokeEventValues(string eventName, params FletValue[] arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        if (!_eventHandlers.TryGetValue(eventName, out FletIlCompiledFunction? handler))
        {
            throw new KeyNotFoundException(
                $"Froglet event '{eventName}' was not declared in the compiled module.");
        }

        return handler.InvokeFletValues(arguments);
    }

    /// <summary>Tries to get a generated event handler without throwing for missing events.</summary>
    public bool TryGetEventHandler(string eventName, out FletIlCompiledFunction? handler) =>
        _eventHandlers.TryGetValue(eventName, out handler);

    internal FletIlCompiledFunction GetFunction(int functionId) => _functions[functionId];
}
