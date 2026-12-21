namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Effective server-wide Kestrel limits before any upstream proxy policies.</summary>
[PublicAPI]
public sealed record ScimKestrelLimits(
    int RequestLineBytes,
    int TotalHeaderBytes,
    int HeaderFields,
    TimeSpan HeaderReception,
    MinDataRate? IncomingRate,
    MinDataRate? OutgoingRate
);
