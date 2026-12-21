using System.Reflection;
using System.Security.Authentication;
using Microsoft.AspNetCore.Connections.Features;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Reports a negotiated TLS version for a request that arrived over the plain test listener.</summary>
/// <remarks>
/// WHY: The remaining members of <see cref="ITlsHandshakeFeature" /> use types that .NET marks obsolete, so a
/// runtime proxy answers the one member the transport check reads instead of a class implementing all of them. The
/// proxy derives from this class at run time, so the class stays unsealed and public.
/// </remarks>
public class ScimTestTlsHandshake : DispatchProxy
{
    private SslProtocols _protocol;

    internal static ITlsHandshakeFeature For(
        SslProtocols protocol
    )
    {
        // WHY: The proxy implements the interface and derives from this class; the compiler sees only the interface.
        object proxy = Create<ITlsHandshakeFeature, ScimTestTlsHandshake>();
        ((ScimTestTlsHandshake)proxy)._protocol = protocol;

        return (ITlsHandshakeFeature)proxy;
    }

    protected override object Invoke(
        MethodInfo? targetMethod,
        object?[]? args
    ) => targetMethod?.Name == "get_" + nameof(ITlsHandshakeFeature.Protocol)
        ? _protocol
        : throw new NotSupportedException("The test handshake reports only its protocol.");
}
