namespace Doka.EntityFrameworkCore.Scim;

// WHY: Implementations are registered and resolved per closed context type; no consumer needs a variant
// conversion.
// ReSharper disable once TypeParameterCanBeVariant
internal interface IScimManagedProfile<TContext>
    where TContext : DbContext
{
    string Tenant { get; }
    string Target { get; }
    long Generation { get; }
    string MappingId { get; }

    bool Releases(
        string source
    );

    bool CanOverride(
        string destination
    );

    void Validate(
        string destination,
        JsonElement value
    );

    Task<IReadOnlyList<ScimProfileFieldEffect>> ComputeAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountRecord account,
        IEnumerable<ScimAccountLink> links,
        ScimResourceSnapshot? incoming,
        string? changedOverride,
        bool preview,
        DateTimeOffset now,
        IScimProfileManagerAccess? managerAccess,
        CancellationToken cancellationToken
    );
}
