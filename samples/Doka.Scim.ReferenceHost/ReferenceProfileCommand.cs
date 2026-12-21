namespace Doka.Scim.ReferenceHost;

internal sealed class ReferenceProfileCommand : IScimEntraProfileAuthority
{
    private readonly ScimProvisioningScope _administrator;
    private readonly string _subject;

    private ReferenceProfileCommand(
        ScimProvisioningScope administrator,
        string subject
    )
    {
        _administrator = administrator;
        _subject = subject;
    }

    public bool CanManage(
        ScimProvisioningScope scope,
        string connectionId
    ) => ReferenceEquals(_administrator, scope) && connectionId == _subject;

    public bool CanInspect(
        ScimProvisioningScope scope,
        ScimEntraConflict rule,
        string resourceId
    ) => false;

    public string DescribeWriteConflict(
        ScimEntraConflict rule
    ) => "An Entra profile constraint conflicts.";

    internal static async Task ActivateAsync(
        IServiceProvider services,
        string subject,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = services.CreateAsyncScope();
        var provider = lifetime.ServiceProvider;
        var (scope, profiles) = Bind(provider, subject);
        var revision = await profiles.GetRevisionAsync(scope, subject, cancellationToken);
        var change = await profiles.ChangeAsync(scope, subject, revision, true, cancellationToken);
        if (!change.Accepted)
        {
            throw new InvalidOperationException("Existing resources conflict with the requested Entra profile.");
        }

        Console.WriteLine(
            "Entra provisioning binding is active at revision "
            + change.Revision.ToString(CultureInfo.InvariantCulture));
    }

    internal static async Task<ScimFeatureDiagnostic> InspectAsync(
        IServiceProvider services,
        string subject,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = services.CreateAsyncScope();
        var (scope, profiles) = Bind(lifetime.ServiceProvider, subject);

        return await profiles
            .IsActiveAsync(scope, subject, cancellationToken)
            .ConfigureAwait(false)
            ? new ScimFeatureDiagnostic(
                "compatibility.entra",
                ScimFeatureState.Active,
                "The configured Entra binding is active.",
                null)
            : new ScimFeatureDiagnostic(
                "compatibility.entra",
                ScimFeatureState.ApprovalRequired,
                "The configured Entra binding awaits activation.",
                "Run activate-entra for the configured subject after reviewing the inventory.");
    }

    private static (ScimProvisioningScope Scope, EfScimEntraProfiles<ReferenceContext> Profiles) Bind(
        IServiceProvider provider,
        string subject
    )
    {
        var scope = provider
            .GetRequiredService<ReferenceAccess>()
            .GetEntraAdministrationScope(subject);

        return (scope,
            new EfScimEntraProfiles<ReferenceContext>(
                provider.GetRequiredService<EfScimStore<ReferenceContext>>(),
                new ReferenceProfileCommand(scope, subject)));
    }
}
