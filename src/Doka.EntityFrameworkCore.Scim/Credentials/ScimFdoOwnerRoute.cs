namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Trusted assignment of one FDO owner to a source inventory and a versioned mapping.</summary>
[PublicAPI]
public sealed class ScimFdoOwnerRoute
{
    /// <summary>Configures the recipient, transfer lifetime, and history duration for this inventory.</summary>
    public ScimFdoOwnerRoute(
        string tenant,
        string source,
        string owner,
        string mapping,
        long generation,
        TimeSpan? transferLifetime = null,
        TimeSpan? completedRetention = null
    ) : this(
        ScimDeviceResourceTypes.Device,
        tenant,
        source,
        owner,
        mapping,
        generation,
        transferLifetime,
        completedRetention) { }

    private ScimFdoOwnerRoute(
        ScimResourceTypeDefinition type,
        string tenant,
        string source,
        string owner,
        string mapping,
        long generation,
        TimeSpan? transferLifetime,
        TimeSpan? completedRetention
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type.BaseSchema.Id != ScimDeviceSchemas.Device.Id
            || type.Extensions.All(item => item.Schema.Id != ScimSchemaUris.FidoDeviceOnboard))
        {
            throw new ArgumentException("Expected a Device collection with the FDO extension.", nameof(type));
        }

        Profile = new ScimDeliveryProfile(
            tenant,
            source,
            owner,
            mapping,
            generation,
            type,
            []);

        Pipeline = ScimDeliveryRoute
            .From(Profile)
            .PipelineKey();

        TransferLifetime = transferLifetime ?? TimeSpan.FromHours(24);
        CompletedRetention = completedRetention ?? TimeSpan.FromDays(90);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(TransferLifetime, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(CompletedRetention, TimeSpan.Zero);
    }

    /// <summary>Gets the authorized recipient identity and field-free general delivery profile.</summary>
    public ScimDeliveryProfile Profile { get; }

    /// <summary>Gets the key that the transfers and the delivery messages of this route share.</summary>
    internal string Pipeline { get; }

    /// <summary>Gets the lifetime counted once from the original assignment.</summary>
    public TimeSpan TransferLifetime { get; }

    /// <summary>Gets the follow-up retention of secret-free terminal evidence.</summary>
    public TimeSpan CompletedRetention { get; }

    /// <summary>Configures an FDO recipient for an explicitly registered Device collection.</summary>
    public static ScimFdoOwnerRoute ForCollection(
        ScimResourceTypeDefinition type,
        string tenant,
        string source,
        string owner,
        string mapping,
        long generation,
        TimeSpan? transferLifetime = null,
        TimeSpan? completedRetention = null
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenant);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(mapping);

        return new ScimFdoOwnerRoute(
            type,
            tenant,
            source,
            owner,
            mapping,
            generation,
            transferLifetime,
            completedRetention);
    }

    internal bool Matches(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    ) => scope.TenantId == Profile.Tenant
        && scope.SourceId == Profile.Source
        && Profile.Type.MatchesCollection(type.Name, type.Endpoint, type.BaseSchema.Id);
}
