namespace Doka.Scim.Protocol.Channels;

/// <summary>Declares one configured client of a tenant inventory, fixed at the start of the host.</summary>
[PublicAPI]
public sealed class ScimChannel
{
    /// <summary>Declares the channel with its operations, caller matches and field grants.</summary>
    /// <exception cref="ArgumentException">The id is empty or consists of white space.</exception>
    public ScimChannel(
        string id,
        ScimChannelKind kind,
        ScimChannelOperations operations,
        IEnumerable<ScimChannelCallerMatch> callerMatches,
        IEnumerable<ScimChannelResourceGrant> grants
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(callerMatches);
        ArgumentNullException.ThrowIfNull(grants);
        Id = id;
        Kind = kind;
        Operations = operations;
        CallerMatches = [.. callerMatches];
        Grants = [.. grants];
        foreach (var match in CallerMatches)
        {
            ArgumentNullException.ThrowIfNull(match, nameof(callerMatches));
        }

        foreach (var grant in Grants)
        {
            ArgumentNullException.ThrowIfNull(grant, nameof(grants));
        }
    }

    /// <summary>Gets the id that is unique among all configured channels.</summary>
    public string Id { get; }

    /// <summary>Gets the tenant whose inventory the channel works on, or null for the default tenant.</summary>
    /// <remarks>
    ///     The host start fails for an empty id or one of white space; only null means the default tenant.
    /// </remarks>
    public string? TenantId { get; init; }

    /// <summary>Gets the transport of the channel.</summary>
    public ScimChannelKind Kind { get; }

    /// <summary>Gets the operations the channel may perform.</summary>
    public ScimChannelOperations Operations { get; }

    /// <summary>Gets the matches that map a caller to this channel.</summary>
    public ImmutableArray<ScimChannelCallerMatch> CallerMatches { get; }

    /// <summary>Gets the field grants per resource type.</summary>
    public ImmutableArray<ScimChannelResourceGrant> Grants { get; }

    /// <summary>
    ///     Requires an If-Match precondition on PUT, PATCH and DELETE of an existing resource, as
    /// <see cref="ScimProvisioningAccess.RequireIfMatch" /> does for one operation.
    /// </summary>
    public bool RequireIfMatch { get; init; }

    /// <summary>
    ///     Rejects members that no schema defines, as <see cref="ScimProvisioningAccess.RejectUnknownMembers" /> does
    ///     for one operation.
    /// </summary>
    public bool RejectUnknownMembers { get; init; }

    /// <summary>Gets the integration profile of the channel's callers.</summary>
    public ScimCompatibilityProfile CompatibilityProfile { get; init; }

    /// <summary>
    ///     Accepts HTTP Basic authentication from the channel's callers. Only a channel of the Okta profile may set
    ///     it, because Okta offers Basic authentication for its SCIM connections; every other caller is refused.
    /// </summary>
    public bool AcceptBasicAuthentication { get; init; }
}
