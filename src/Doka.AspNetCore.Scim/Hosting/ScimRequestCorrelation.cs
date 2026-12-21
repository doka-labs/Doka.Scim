namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Server-issued correlation usable by trusted host callbacks within one HTTP request.</summary>
[PublicAPI]
public sealed record ScimRequestCorrelation(Guid Id);
