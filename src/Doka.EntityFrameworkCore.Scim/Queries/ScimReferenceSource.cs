namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimReferenceSource.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimReferenceSource : IScimStorageMetadata
{
    internal ScimReferenceSource(
        string inventoryDigest,
        string serviceBase,
        string endpointDigest
    )
    {
        InventoryDigest = inventoryDigest;
        ServiceBase = serviceBase;
        EndpointDigest = endpointDigest;
    }

    internal string InventoryDigest { get; init; }
    internal string ServiceBase { get; init; }
    internal string EndpointDigest { get; init; }

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        var entity = builder.RequiredEntity(typeof(ScimReferenceSource), fromDataAnnotation: true);
        entity.ToTable(prefix + "ScimReferenceSources", fromDataAnnotation: true);
        var key = entity.RequiredProperty(typeof(ScimReferenceSource).GetStorageProperty(nameof(InventoryDigest)));
        key.HasMaxLength(64);
        key.IsUnicode(false);
        key.IsFixedLength(true);
        key.ValueGenerated(ValueGenerated.Never);
        var property = (IMutableProperty)key.Metadata;
        property.IsNullable = false;
        ((IMutableEntityType)entity.Metadata).SetPrimaryKey([property]);
    }

    internal static void Validate(
        IReadOnlyModel model,
        string prefix
    )
    {
        var entity = model.FindEntityType(typeof(ScimReferenceSource));
        if (entity?.GetScimTableName() != prefix + "ScimReferenceSources"
            || entity.FindPrimaryKey()
                ?.Properties is not [{ Name: nameof(InventoryDigest) }])
        {
            throw new InvalidOperationException(
                "The SCIM reference source binding requires a permanent inventory key.");
        }
    }

    internal static ScimProtocolException EndpointMismatch() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The registered endpoint differs from the stored source contract.");

    internal static async Task EnsureTypeAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        CancellationToken cancellationToken
    )
    {
        var typeKey = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, type.Name);
        var endpointKey = ScimIdentityReservation.KeyFor(type.Name, type.BaseSchema.Id, type.Endpoint);
        var bound = db
            .Set<ScimResourceRecord>()
            .Where(item => item.ScopeTypeKey == typeKey)
            .Select(item => item.EndpointKey);

        // WHY: No index can seek an inequality, so it would read every resource of the type when all of them match.
        // The keys before and after the expected one are two ranges of the index on type and endpoint.
        if (await bound
            .Where(key => key.CompareTo(endpointKey) < 0)
            .Concat(bound.Where(key => key.CompareTo(endpointKey) > 0))
            .AnyAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            throw EndpointMismatch();
        }
    }

    /// <summary>Refuses a scope whose service base or reference types differ from this stored binding.</summary>
    internal void Require(
        ScimProvisioningScope scope
    )
    {
        if (scope.ServiceBase is { } address)
        {
            RequireBinding(address, ScimScopedKey.ForCatalog(scope.ReferenceTypes), ServiceBase, EndpointDigest);
        }
    }

    private static void RequireBinding(
        Uri address,
        string mapping,
        string storedBase,
        string storedMapping
    )
    {
        if (!string.Equals(storedBase, address.AbsoluteUri, StringComparison.Ordinal)
            || storedMapping != mapping)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The reference configuration is unavailable for this source.");
        }
    }

    internal static async Task EnsureAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimCreateSession? session,
        CancellationToken cancellationToken
    )
    {
        if (scope.ServiceBase is not { } address)
        {
            return;
        }

        var inventory = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, string.Empty);
        var mapping = ScimScopedKey.ForCatalog(scope.ReferenceTypes);
        var existing = await db
            .Set<ScimReferenceSource>()
            .AsNoTracking()
            .Where(r => r.InventoryDigest == inventory)
            .Select(r => new
            {
                r.ServiceBase,
                r.EndpointDigest,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            RequireBinding(address, mapping, existing.ServiceBase, existing.EndpointDigest);

            return;
        }

        if (session is not null)
        {
            session.Approve(
                db.Add(
                    new ScimReferenceSource(
                        inventoryDigest: inventory,
                        serviceBase: address.AbsoluteUri,
                        endpointDigest: mapping)));
        }
    }
}
