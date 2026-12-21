namespace Doka.AspNetCore.Scim.Search;

public static partial class ScimSearchHosting
{
    private static ScimFeatureDiagnostic Execution(
        IServiceProvider services,
        string feature,
        ScimSearchGrant grant,
        bool root,
        bool device
    )
    {
        if (!ScimSearchPrerequisites.ValidConsistency(grant))
        {
            return Missing(
                feature,
                "a distinct consistency contract identifier",
                "Assign the host consistency contract a stable, non-reserved identifier.");
        }

        var missing = ScimSearchPrerequisites.MissingExecution(services, grant, root, device);
        return missing.Count == 0
            ? Active(feature)
            : Missing(
                feature,
                string.Join(", ", missing),
                "Register the listed services, or bind an equivalent host consistency or trusted gateway quota policy "
                + "for its respective responsibility.");
    }

    private static ScimFeatureDiagnostic Cursor(
        IServiceProvider services,
        string feature
    )
    {
        var missing = ScimSearchPrerequisites.MissingCursor(services);
        return missing.Length == 0
            ? Active(feature)
            : Missing(
                feature,
                string.Join(", ", missing),
                "Register cursor authorization, cursor state storage and ASP.NET Core data protection, or configure "
                + "index pagination for this binding.");
    }

    private static ScimFeatureDiagnostic Missing(
        string feature,
        string missing,
        string remedy
    ) => new(feature, ScimFeatureState.MissingPrerequisite, "Search requires " + missing + ".", remedy);

    private static ScimFeatureDiagnostic Active(
        string feature
    ) => new(feature, ScimFeatureState.Active, "The configured search prerequisites are present.", null);

    private static ScimFeatureDiagnostic Disabled(
        string feature
    ) => new(
        feature,
        ScimFeatureState.ExplicitlyDisabled,
        "This pagination method is disabled in the effective search binding.",
        null);
}
