namespace Doka.AspNetCore.Scim.Conditions;

/// <summary>Selects the validator headers of a successful PUT response whose stored representation differs.</summary>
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

    internal static bool SendsValidatorsAfterTransformation(
        HttpContext http
    ) => http.RequestServices.GetService<ScimPutValidatorOptions>() is not
        { Rule: ScimPutValidatorRule.Rfc9110UntransformedOnly };
}
