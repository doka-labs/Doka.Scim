namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Provider limit for the original request target, including its escaped query.</summary>
[PublicAPI]
public sealed class ScimRequestTargetOptions
{
    internal const int DefaultMaximumBytes = 8000;

    /// <summary>Maximum raw request-target octets after transport header decompression.</summary>
    public int MaximumBytes { get; init; } = DefaultMaximumBytes;
}
