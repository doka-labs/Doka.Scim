using Doka.AspNetCore.Scim.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Confirms every connection, standing in for the TLS terminator in front of a test host's plain listener.
/// </summary>
public sealed class ScimTestTransport : IScimProxyTransportAuthority
{
    private readonly Func<bool> _confirmed;

    /// <summary>Confirms every connection, or only while the given switch is on.</summary>
    public ScimTestTransport(
        Func<bool>? confirmed = null
    )
    {
        _confirmed = confirmed ?? (static () => true);
    }

    /// <inheritdoc />
    public Task<bool> AcceptAsync(
        HttpContext context,
        CancellationToken cancellationToken
    ) => Task.FromResult(_confirmed());
}

/// <summary>Registers the transport confirmation of test hosts.</summary>
public static class ScimTestTransportRegistration
{
    /// <summary>Registers the transport confirmation a test host needs on its plain listener.</summary>
    public static IServiceCollection AddScimTestTransport(
        this IServiceCollection services
    )
    {
        services.TryAddSingleton<IScimProxyTransportAuthority>(new ScimTestTransport());

        return services;
    }
}
