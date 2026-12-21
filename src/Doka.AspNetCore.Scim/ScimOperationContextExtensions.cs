namespace Doka.AspNetCore.Scim;

/// <summary>Reads the HTTP request behind a SCIM operation context.</summary>
[PublicAPI]
public static class ScimOperationContextExtensions
{
    // WHY: The member keeps the classic syntax so the public surface carries no compiler-generated marker type.

    /// <summary>
    ///     Gets the HTTP request an operation runs for, so a host policy the operation calls, such as
    /// <see cref="ScimSearchRateOptions.Weight" />, can read it.
    /// </summary>
    /// <param name="context">The context of the operation.</param>
    /// <returns>The HTTP context, or null when the operation did not arrive over HTTP.</returns>
    public static HttpContext? GetHttpContext(
        this ScimOperationContext context
    )
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Get<HttpContext>();
    }
}
