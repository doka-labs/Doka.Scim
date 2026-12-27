namespace Doka.Scim.Protocol.Importing;

/// <summary>
///     The file channel of a customer: the records of a CSV or JSON file run as SCIM operations of the configured
///     channel, so the mappings, rules and evidence of SCIM apply to every record.
/// </summary>
/// <remarks>
///     <para>
///         What a run may do follows from the configured channel with the same id. A channel that may create is the
///         main source of a customer without SCIM: it creates, replaces and removes, and the key of a record becomes
///         the <c>externalId</c> of its resource. A channel that may only patch is an extra source next to SCIM: it
///         patches the fields of its map on the resources its keys select and never sets <c>externalId</c>.
///     </para>
///     <para>
///         Each key resolves through the normal SCIM search with <c>eq</c>: one match selects that resource, no match
///         creates it when the channel may create and is an error for the record otherwise, several matches are an
///         error. Each write commits on its own, so a failed record affects only itself. A creation claims its key,
///         so two runs that create one key at once store one resource, and the later run replaces it.
///     </para>
///     <para>
///         The key searches of a run draw on no search budget of a client, and the key attribute needs no read grant.
///         A complete file of an extra source is the state of the channel's own fields: a field a record lacks or
///         leaves empty is cleared where this channel wrote the value stored when the write runs, per type value of a
///         list and per part of a complex value. A field that another writer took over stays. A changes file leaves a
///         field a record lacks unchanged. Before its first write a complete run of an extra source counts the values
///         it would clear per field, and writes nothing when one field exceeds the field safeguard. A 5xx of a search
///         or a write ends the run with that error.
///     </para>
/// </remarks>
[PublicAPI]
public sealed partial class ScimFileChannel
{
    /// <summary>Defines the file channel with the formats, the removal rule and the safeguard of its records.</summary>
    /// <param name="channelId">The id of the configured channel the file runs as.</param>
    /// <param name="users">The User records.</param>
    /// <param name="removal">What the complete run of a main source does with a User the file no longer lists.</param>
    /// <param name="groups">The Group records, or null for a file without Groups.</param>
    /// <param name="maximumRemovalShare">
    ///     The largest share of the resources of one kind that a complete run may remove or clear, above zero and at
    ///     most one, or null to disable the safeguard.
    /// </param>
    /// <param name="safeguardMinimum">The number of resources of one kind from which the safeguard applies.</param>
    /// <param name="maximumFieldRemovalShare">
    ///     The largest share of the values of one field that a complete run of an extra source may clear, above zero
    ///     and below one. A run that would clear more is blocked; <see cref="ScimFileRunHost.FieldRemovalRelease" />
    ///     allows one such plan.
    /// </param>
    /// <param name="fieldSafeguardMinimum">
    ///     The number of resources with a value of the field from which the field safeguard applies.
    /// </param>
    /// <exception cref="ArgumentException">A format has the wrong base schema.</exception>
    public ScimFileChannel(
        string channelId,
        ScimFileResource users,
        ScimSourceRemoval removal,
        ScimFileResource? groups = null,
        double? maximumRemovalShare = 0.2,
        int safeguardMinimum = 100,
        double maximumFieldRemovalShare = 0.2,
        int fieldSafeguardMinimum = 100
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(channelId);
        ArgumentNullException.ThrowIfNull(users);
        if (users.Type.BaseSchema.Id != ScimIdentitySchemas.User.Id)
        {
            throw new ArgumentException("The User records need the SCIM User base schema.", nameof(users));
        }

        if (groups is not null
            && groups.Type.BaseSchema.Id != ScimIdentitySchemas.Group.Id)
        {
            throw new ArgumentException("The Group records need the SCIM Group base schema.", nameof(groups));
        }

        if (!Enum.IsDefined(removal))
        {
            throw new ArgumentOutOfRangeException(nameof(removal));
        }

        if (maximumRemovalShare is { } share
            && (double.IsNaN(share) || share <= 0 || share > 1))
        {
            throw new ArgumentOutOfRangeException(nameof(maximumRemovalShare));
        }

        if (double.IsNaN(maximumFieldRemovalShare)
            || maximumFieldRemovalShare is <= 0 or >= 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumFieldRemovalShare));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(safeguardMinimum);
        ArgumentOutOfRangeException.ThrowIfNegative(fieldSafeguardMinimum);
        ChannelId = channelId;
        Users = users;
        Removal = removal;
        Groups = groups;
        MaximumRemovalShare = maximumRemovalShare;
        SafeguardMinimum = safeguardMinimum;
        MaximumFieldRemovalShare = maximumFieldRemovalShare;
        FieldSafeguardMinimum = fieldSafeguardMinimum;
    }

    /// <summary>Gets the id of the configured channel the file runs as.</summary>
    public string ChannelId { get; }

    /// <summary>Gets the User records.</summary>
    public ScimFileResource Users { get; }

    /// <summary>Gets what the complete run of a main source does with a User the file no longer lists.</summary>
    public ScimSourceRemoval Removal { get; }

    /// <summary>Gets the Group records, or null for a file without Groups.</summary>
    public ScimFileResource? Groups { get; }

    /// <summary>Gets the largest share of the resources of one kind that a complete run may remove or clear.</summary>
    public double? MaximumRemovalShare { get; }

    /// <summary>Gets the number of resources of one kind from which the safeguard applies.</summary>
    public int SafeguardMinimum { get; }

    /// <summary>
    ///     Gets the largest share of the values of one field that a complete run of an extra source may clear.
    /// </summary>
    public double MaximumFieldRemovalShare { get; }

    /// <summary>Gets the number of resources with a value of a field from which the field safeguard applies.</summary>
    public int FieldSafeguardMinimum { get; }

    /// <summary>
    ///     Resolves the keys of the file, checks the safeguards and then writes the Users, the Groups and the removals.
    /// </summary>
    /// <param name="host">The job that runs the file, with the identity of the channel.</param>
    /// <param name="snapshot">The records of the file.</param>
    /// <param name="mode">Whether the file is the complete state of the channel or lists only changes.</param>
    /// <param name="cancellationToken">Cancels the run between and inside operations.</param>
    /// <returns>One result per record and per removed or cleared resource, with no field values and no keys.</returns>
    /// <exception cref="ArgumentException">
    ///     The snapshot has Group records and the channel has no Group format.
    /// </exception>
    /// <exception cref="ScimProtocolException">
    ///     With 403 when the channel serves another kind of input, or a search or a write failed with a 5xx.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    ///     No channel with the id is configured, it may neither create nor patch, a main source keys its records
    ///     by another attribute than <c>externalId</c>, the store records no field origins for the complete run of
    ///     an extra source, or it lists no revisions for the complete run of a main source.
    /// </exception>
    public async Task<ScimSourceSyncReport> RunAsync(
        ScimFileRunHost host,
        ScimSourceSnapshot snapshot,
        ScimSourceSyncMode mode,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        if (Groups is null
            && (snapshot.Groups.Count != 0 || snapshot.UnreadGroups.Count != 0))
        {
            throw new ArgumentException("The channel has no Group format.", nameof(snapshot));
        }

        var run = new Run(this, host, RoleOf(host), mode);
        var users = await run
            .PlanAsync(Users, ScimSourceSyncKind.User, snapshot.Users, snapshot.UnreadUsers, cancellationToken)
            .ConfigureAwait(false);

        var groups = Groups is { } format
            ? await run
                .PlanAsync(format, ScimSourceSyncKind.Group, snapshot.Groups, snapshot.UnreadGroups, cancellationToken)
                .ConfigureAwait(false)
            : null;

        var removals = await run
            .PlanFieldRemovalsAsync(users, groups, cancellationToken)
            .ConfigureAwait(false);

        var report = new ScimSourceSyncReport([])
        {
            RunId = host.RunId,
            PlannedUserRemovals = users.Removals.Count,
            PlannedGroupRemovals = groups?.Removals.Count ?? 0,
            UserRemovalsWithheld = run.Complete && users.Withheld,
            GroupRemovalsWithheld = run.Complete && groups is { Withheld: true },
            FieldRemovals = removals.Fields,
            PlanDigest = removals.Digest,
        };

        if (removals.Fields.Any(removal => removal.Exceeded
                && host.FieldRemovalRelease?.Allows(removals.Digest, removal) != true)
            || Exceeds(users)
            || (groups is not null && Exceeds(groups)))
        {
            return report with
            {
                // WHY: A blocked report is made to be shown for a release, so it names no resource.
                Results = run
                    .Results
                    .Select(result => result with { ResourceId = null })

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToImmutableArray(),
                Blocked = true,
            };
        }

        await run
            .WriteAsync(users, cancellationToken)
            .ConfigureAwait(false);

        if (groups is not null)
        {
            await run
                .WriteGroupsAsync(groups, users, cancellationToken)
                .ConfigureAwait(false);

            await run
                .RemoveAsync(groups, ScimSourceRemoval.Delete, cancellationToken)
                .ConfigureAwait(false);
        }

        await run
            .RemoveAsync(users, Removal, cancellationToken)
            .ConfigureAwait(false);

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return report with { Results = run.Results.ToImmutableArray() };
    }

    // WHY: The safeguard compares the removals with the resources of the kind, and applies only from the configured
    // inventory size, as the import safeguards of identity providers do.
    private bool Exceeds(
        Plan plan
    ) => MaximumRemovalShare is { } share
        && plan.Inventory >= SafeguardMinimum
        && plan.Removals.Count > share * plan.Inventory;

    private Role RoleOf(
        ScimFileRunHost host
    )
    {
        var channel = host
                .Services
                .GetService<IOptions<ScimChannelConfiguration>>()
                ?.Value
                .Entries
                .Select(entry => entry.Channel)
                .FirstOrDefault(channel => channel.Id == ChannelId)
            ?? throw new InvalidOperationException($"No channel '{ChannelId}' is configured.");

        // WHY: The kind of input is a rule of the channels that the pipeline applies to every operation; resolving
        // the channel through it refuses a channel of another kind before the run reads or writes anything.
        (ScimChannelRegistry.Of(host.Services) ?? throw ScimChannelRegistry.Missing()).Resolve(
            host.Services,
            host.Caller,
            ChannelId,
            ScimChannelKind.File);

        if ((channel.Operations & ScimChannelOperations.Create) != 0)
        {
            if (!Users.Key.IsExternalId(Users.Type)
                || (Groups is not null && !Groups.Key.IsExternalId(Groups.Type)))
            {
                throw new InvalidOperationException("A main source keys its records by externalId.");
            }

            return Role.Main;
        }

        return (channel.Operations & ScimChannelOperations.Patch) != 0
            ? Role.Extra
            : throw new InvalidOperationException(
                $"Channel '{ChannelId}' may neither create as a main source nor patch as an extra source.");
    }

    /// <summary>What the configured channel makes of the file.</summary>
    private enum Role
    {
        /// <summary>The main source of a customer without SCIM: creates, replaces and removes.</summary>
        Main,

        /// <summary>An extra source next to SCIM: patches only its own fields.</summary>
        Extra,
    }
}
