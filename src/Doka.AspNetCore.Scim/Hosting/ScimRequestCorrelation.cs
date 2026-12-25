namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Server-issued correlation usable by trusted host callbacks within one HTTP request.</summary>
[PublicAPI]
public sealed record ScimRequestCorrelation(Guid Id)
{
    /// <summary>Returns the correlation of the request and issues one when the host set none.</summary>
    internal static ScimRequestCorrelation For(
        HttpContext http
    )
    {
        if (http.Features.Get<ScimRequestCorrelation>() is { } issued
            && issued.Id != Guid.Empty)
        {
            return issued;
        }

        var correlation = new ScimRequestCorrelation(Guid.NewGuid());
        http.Features.Set(correlation);

        return correlation;
    }
}
