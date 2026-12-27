namespace Doka.AspNetCore.Scim.Conditions;

/// <summary>
///     Selects whether a successful PUT response carries <c>ETag</c> without proof that the content was stored
///     unchanged.
/// </summary>
/// <remarks><c>Last-Modified</c> does not depend on this option; without that proof no rule sends it.</remarks>
[PublicAPI]
public sealed class ScimPutValidatorOptions
{
    /// <summary>The RFC that decides; <see cref="ScimPutValidatorRule.Rfc7644EntityTagHeader" /> by default.</summary>
    public ScimPutValidatorRule Rule
    {
        get;
        init
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The PUT validator rule is not defined.");
            }

            field = value;
        }
    }

    internal static bool SendsEntityTagAfterTransformation(
        HttpContext http
    ) => http.RequestServices.GetService<ScimPutValidatorOptions>() is not
        { Rule: ScimPutValidatorRule.Rfc9110UntransformedOnly };
}
