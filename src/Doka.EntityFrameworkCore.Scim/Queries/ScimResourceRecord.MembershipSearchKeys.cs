namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimResourceRecord
{
    /// <summary>Index key for the resource type within the tenant and source.</summary>
    public string ScopeTypeKey { get; internal set; } = string.Empty;

    /// <summary>Index key of the immutable endpoint binding.</summary>
    public string EndpointKey { get; internal set; } = string.Empty;

    /// <summary>
    ///     Registered endpoint used to construct the canonical resource location and membership reference.
    /// </summary>
    public string ResourceEndpoint { get; internal set; } = string.Empty;

    /// <summary>Caseless match key for a membership target identifier.</summary>
    public string? MembershipValueMatch { get; internal set; }

    /// <summary>Caseless order key for a membership target identifier.</summary>
    public string? MembershipValueSort { get; internal set; }

    /// <summary>Leading sort bytes of the caseless membership identifier.</summary>
    public long MembershipValueBucket { get; internal set; }

    /// <summary>Leading sort bytes of the resource-relative URI.</summary>
    public long MembershipPathBucket { get; internal set; }

    /// <summary>Scalar key of the escaped resource-relative target path.</summary>
    public string? MembershipPathMatch { get; internal set; }

    /// <summary>Primary collation weights of the escaped target path.</summary>
    public string? MembershipPathPrimary { get; internal set; }

    /// <summary>Secondary collation weights of the escaped target path.</summary>
    public string? MembershipPathSecondary { get; internal set; }

    /// <summary>Tertiary collation weights of the escaped target path.</summary>
    public string? MembershipPathTertiary { get; internal set; }

    /// <summary>Scalar tie breaker of the ASCII URI path.</summary>
    public string? MembershipPathScalars { get; internal set; }

    internal void PrepareMembershipKeys()
    {
        ScopeTypeKey = ScimIdentityReservation.KeyFor(TenantId, SourceId, ResourceType);
        EndpointKey = ScimIdentityReservation.KeyFor(ResourceType, BaseSchemaId, ResourceEndpoint);
        var id = ScimStringComparison.GetKey(Id, false);
        MembershipValueMatch = ScimIdentitySearchKeys.Match(id);
        MembershipValueSort = ScimIdentitySearchKeys.Sort(id);
        MembershipValueBucket = ScimIdentitySearchKeys.Bucket(MembershipValueSort);
        PrepareResourcePathKeys();
    }

    /// <summary>Prepares the keys that follow the configured order of case-exact strings.</summary>
    internal void PrepareTextOrder(
        ScimTextOrder order
    )
    {
        IdSort = ScimIdentitySearchKeys.Sort(Id, true, order);
        IdBucket = ScimIdentitySearchKeys.Bucket(IdSort);
        IdOrderPrefix = ScimIdOrderPrefix.Of(IdSort);
        ExternalSort = ScimIdentitySearchKeys.Sort(ExternalId, true, order);
        ExternalBucket = ScimIdentitySearchKeys.Bucket(ExternalSort);
        MembershipPathBucket = ScimIdentitySearchKeys.Bucket(
            order == ScimTextOrder.CodePoint
                ? MembershipPathScalars
                : MembershipPathPrimary);
    }

    internal void PrepareResourcePathKeys()
    {
        var endpoint = ResourceEndpoint.Trim('/');
        if (endpoint.Length == 0)
        {
            throw new InvalidOperationException("The resource is missing its registered endpoint.");
        }

        var path = new Uri("https://scim.invalid/" + endpoint + "/" + Uri.EscapeDataString(Id), UriKind.Absolute)
            .AbsolutePath.TrimStart('/');

        MembershipPathMatch = ScimIdentitySearchKeys.Match(path);
        var parts = ScimUriSortParts.FromText(path);
        MembershipPathPrimary = parts.Primary;
        MembershipPathSecondary = parts.Secondary;
        MembershipPathTertiary = parts.Tertiary;
        MembershipPathScalars = parts.Original;
    }
}
