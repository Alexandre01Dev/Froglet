namespace Froglet.StandardLibrary.Http;

/// <summary>
/// The bounds every Froglet HTTP server enforces before a request reaches Froglet code. A request outside them is
/// answered by the server itself — 408, 413, 431, 503 — and never handed to a route handler.
/// </summary>
public sealed class HttpServerLimits
{
    /// <summary>The limits a server uses when its host gives none.</summary>
    public static HttpServerLimits Default { get; } = new();

    /// <summary>The largest request line plus headers, in bytes. Beyond it the server answers 431.</summary>
    public int MaxHeaderBytes { get; init; } = 16 * 1024;

    /// <summary>The most header fields a request may carry. Beyond it the server answers 431.</summary>
    public int MaxHeaderCount { get; init; } = 100;

    /// <summary>The largest request body, in bytes. A longer declared <c>Content-Length</c> is answered 413.</summary>
    public int MaxBodyBytes { get; init; } = 1024 * 1024;

    /// <summary>How many connections are served at once. Further clients wait in the listen backlog.</summary>
    public int MaxConnections { get; init; } = 256;

    /// <summary>How many requests may wait for the Froglet thread. Beyond it the server answers 503.</summary>
    public int MaxPendingRequests { get; init; } = 512;

    /// <summary>How many requests one kept-alive connection may carry before the server closes it.</summary>
    public int MaxRequestsPerConnection { get; init; } = 1000;

    /// <summary>How long a client has to send a complete request head. A slow one is answered 408.</summary>
    public TimeSpan HeaderTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How long a client has to send the body it declared.</summary>
    public TimeSpan BodyTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long an idle kept-alive connection stays open waiting for its next request.</summary>
    public TimeSpan KeepAliveTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a request may wait for its Froglet handler to answer before the server answers 503.</summary>
    public TimeSpan HandlerTimeout { get; init; } = TimeSpan.FromSeconds(30);

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxHeaderBytes, 256);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxHeaderCount);
        ArgumentOutOfRangeException.ThrowIfNegative(MaxBodyBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxConnections);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxPendingRequests);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxRequestsPerConnection);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(HeaderTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(BodyTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(KeepAliveTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(HandlerTimeout, TimeSpan.Zero);
    }
}
