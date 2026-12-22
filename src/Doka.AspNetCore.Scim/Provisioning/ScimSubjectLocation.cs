namespace Doka.AspNetCore.Scim.Provisioning;

/// <summary>Carries the location of the bound subject to every error answer of a subject alias request.</summary>
internal sealed class ScimSubjectLocation
{
    private ScimSubjectLocation(
        string value
    )
    {
        Value = value;
    }

    private string Value { get; }

    /// <summary>
    ///     Keeps the location of the subject's bound resource once the operation has checked the binding.
    /// </summary>
    internal static void Capture(
        HttpContext http,
        string location
    ) => http.Features.Set(new ScimSubjectLocation(location));

    /// <summary>
    ///     Resolves the subject's location for an input error found before the operation began, within an
    ///     operation budget of its own.
    /// </summary>
    internal static async Task ResolveAsync(
        HttpContext http,
        ScimResourceTypeDefinition[] aliasTypes
    )
    {
        if (await ScimResourceOperation
                .BoundSubjectLocationAsync(ScimHttpOperationContext.For(http), aliasTypes, http.RequestAborted)
                .ConfigureAwait(false) is { } location)
        {
            Capture(http, location);
        }
    }

    /// <summary>Sets the kept location on an error answer that carries none.</summary>
    internal static void Restore(
        HttpContext http
    )
    {
        if (http.Features.Get<ScimSubjectLocation>() is { } subject
            && !http.Response.HasStarted
            && !http.Response.Headers.ContainsKey(ScimHttpHeaders.Location))
        {
            http.Response.Headers.Location = subject.Value;
        }
    }
}
