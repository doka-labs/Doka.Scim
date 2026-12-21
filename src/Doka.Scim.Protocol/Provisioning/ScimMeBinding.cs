namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Identifies the permitted alias target. A null resource id allows an expressly authorized creation.
/// </summary>
[PublicAPI]
public sealed record ScimMeBinding(
    string TenantId,
    string SourceId,
    ScimResourceTypeDefinition ResourceType,
    string? ResourceId,
    bool RedirectToResource = false
)
{
    /// <summary>
    ///     Stable host-authorized subject across credential changes and delegations. Defaults to the authorized actor
    ///     identifier.
    /// </summary>
    public string? SubjectKey { get; init; }

    /// <summary>Gets the resource id of a binding that was checked to address an existing resource.</summary>
    internal string BoundResourceId => ResourceId
        ?? throw new InvalidOperationException("The subject binding addresses no existing resource.");

    internal string KeyFor(
        ScimProvisioningScope scope
    ) => SubjectKey switch
    {
        null => scope.ActorId,
        var key when !string.IsNullOrWhiteSpace(key) => key,
        _ => throw new ScimProtocolException(
            ScimHttpStatusCodes.ServiceUnavailable,
            null,
            "The subject binding is unavailable."),
    };

    internal static async Task RequireUnboundCreateAsync(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        string expectedSubject,
        CancellationToken cancellationToken
    )
    {
        if (access.Capabilities?.Me == false)
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotImplemented, null, "The subject alias is disabled.");
        }

        var resolver = services.GetService<IScimMeResolver>();
        var current = resolver is null
            ? null
            : await resolver
                .ResolveAsync(caller, ScimProvisioningOperation.Create, cancellationToken)
                .ConfigureAwait(false);

        if (current is null
            || current.ResourceId is not null
            || current.RedirectToResource
            || current.ResourceType != type
            || current.TenantId != access.Scope.TenantId
            || current.SourceId != access.Scope.SourceId
            || current.KeyFor(access.Scope) != expectedSubject)
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
        }

        if (services.GetRequiredService<IScimResourceService>() is not IScimSubjectCreationStore store)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.NotImplemented,
                null,
                "Atomic subject registration is unavailable.");
        }

        if (await store
            .FindSubjectResourceIdAsync(access.Scope, expectedSubject, type, cancellationToken)
            .ConfigureAwait(false) is not null)
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
        }
    }
}
