namespace Doka.AspNetCore.Scim.Hosting;

// WHY: Mapping only checks registrations, so limits held in options are read from the running host's services.
/// <summary>The request body bytes a SCIM endpoint accepts at each content coding stage.</summary>
internal sealed class ScimBodyLimit
{
    private readonly Func<IServiceProvider, int?> _bytes;

    internal ScimBodyLimit(
        Func<IServiceProvider, int?> bytes
    )
    {
        _bytes = bytes;
    }

    internal ScimBodyLimit(
        int bytes
    ) : this(_ => bytes) { }

    /// <summary>The limit in the running host, or null when the endpoint reads no body there.</summary>
    internal int? Bytes(
        IServiceProvider services
    ) => _bytes(services);

    // WHY: Endpoint routing replaces the server-wide limit of a request with size-limit metadata on its endpoint,
    // so this is the limit the server enforces before the provider reads the body. Null means unlimited.
    internal static long? ServerLimit(
        Endpoint endpoint,
        long? serverWide
    ) => endpoint.Metadata.GetMetadata<IRequestSizeLimitMetadata>() is { } limit
        ? limit.MaxRequestBodySize
        : serverWide;
}
