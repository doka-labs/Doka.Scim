namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimSearchVersionCandidates
{
    private readonly ScimSearchBranch _branch;
    private readonly Dictionary<string, Candidate> _candidates = new(StringComparer.Ordinal);

    public ScimSearchVersionCandidates(
        ScimSearchBranch branch
    )
    {
        _branch = branch;
    }

    internal ScimSearchBranch Branch => _branch;
    internal bool UsesWireVersion { get; set; }
    internal bool HasCandidates => _candidates.Count != 0;

    internal Expression Match(
        string expected,
        string token,
        ParameterExpression row
    )
    {
        if (!_candidates.TryGetValue(expected, out var item))
        {
            item = new Candidate(expected[1..65], token);
            _candidates.Add(expected, item);
        }

        Expression<Func<ScimSearchRow, bool>> matches = owner => owner.VersionToken == item.MatchingToken;

        return Expression.Invoke(matches, row);
    }

    internal async Task PrepareAsync(
        DbContext db,
        CancellationToken cancellationToken
    )
    {
        var request = _branch.Request;
        var scope = request.Scope;
        var user = ScimManagerDisplayReader.Target(scope, request.ResourceType, request.CanReturnField);
        if (user is null)
        {
            throw new InvalidOperationException("The selected representation has no manager grant.");
        }

        var tokens = _candidates
            .Values
            .Select(candidate => candidate.Token)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var digest = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, string.Empty);
        var owners = await ChannelTokens(
                db,
                ScimManagerDisplayQuery
                    .Owners(db, _branch)
                    .Where(owner => owner.InventoryDigest == digest),
                scope.ChannelId)
            .Where(owner => tokens.Contains(owner.VersionToken))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (owners.Count == 0)
        {
            return;
        }

        var keys = owners
            .Select(owner => owner.StorageKey)
            .ToArray();

        var schema = ScimIdentitySchemas.EnterpriseUser.Id;
        var idField = ScimIdentityReservation.KeyFor(
            request.ResourceType.Name,
            schema,
            ScimAttributePaths.ManagerValue);

        var refField = ScimIdentityReservation.KeyFor(request.ResourceType.Name, schema, ScimAttributePaths.ManagerRef);
        var bindings = await db
            .Set<ScimAttributeRecord>()
            .AsNoTracking()
            .Where(field => keys.Contains(field.StorageKey)
                && (field.FieldKey == idField || field.FieldKey == refField)
                && field.HasAssignedValue)
            .Select(field => new ManagerBinding
            {
                StorageKey = field.StorageKey,
                FieldKey = field.FieldKey,
                TextValue = field.TextValue,
                BinaryValue = field.BinaryValue,
                ReferenceValue = field.ReferenceValue,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var bodies = ManagerBodies(bindings, schema, refField);
        await ScimManagerDisplayReader
            .ReadPageAsync(db, request, user, bodies.Values, cancellationToken)
            .ConfigureAwait(false);

        var variant = ScimSearchMetadata.RequireVersionVariant(request);
        var actual = owners.ToDictionary(
            owner => owner.VersionToken,
            owner => bodies.TryGetValue(owner.StorageKey, out var body)
                ? ScimResourceVersion.WithManagerDisplay(variant, body)
                : variant,
            StringComparer.Ordinal);

        Confirm(actual);
    }

    /// <summary>
    ///     Pairs each owner with the revision token of the requesting channel, or with its own token without a
    ///     channel.
    /// </summary>
    private static IQueryable<OwnerToken> ChannelTokens(
        DbContext db,
        IQueryable<ScimResourceRecord> owners,
        string? channel
    )
    {
        if (channel is null)
        {
            return owners.Select(owner => new OwnerToken
            {
                StorageKey = owner.StorageKey,
                VersionToken = owner.VersionToken,
            });
        }

        var versions = db
            .Set<ScimChannelVersionRecord>()
            .AsNoTracking()
            .Where(version => version.ChannelId == channel);

        return from owner in owners
            join v in versions on owner.StorageKey equals v.StorageKey into channelVersions
            from version in channelVersions.DefaultIfEmpty()
            select new OwnerToken
            {
                StorageKey = owner.StorageKey,
                VersionToken = version == null
                    ? owner.ChannelBaseVersionToken
                    : version.VersionToken,
            };
    }

    /// <summary>Rebuilds the stored manager reference of every owner as a minimal enterprise body.</summary>
    private static Dictionary<string, JsonObject> ManagerBodies(
        List<ManagerBinding> bindings,
        string schema,
        string refField
    )
    {
        var bodies = new Dictionary<string, JsonObject>(StringComparer.Ordinal);

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < bindings.Count; index++)
        {
            var binding = bindings[index];
            if (!bodies.TryGetValue(binding.StorageKey, out var body))
            {
                body = new JsonObject { [schema] = new JsonObject { [ScimAttributeNames.Manager] = new JsonObject() } };
                bodies.Add(binding.StorageKey, body);
            }

            var manager = body
                .RequiredMember(schema)
                .RequiredMember(ScimAttributeNames.Manager);

            if (binding.FieldKey == refField)
            {
                manager[ScimAttributeNames.Ref] = binding.ReferenceValue;
            }
            else
            {
                manager[ScimAttributeNames.Value] = binding.TextValue
                    ?? (binding.BinaryValue is { } utf8
                        ? Encoding.UTF8.GetString(utf8)
                        : throw new InvalidOperationException("The assigned manager identifier is missing."));
            }
        }

        return bodies;
    }

    private void Confirm(
        Dictionary<string, string> actual
    )
    {
        foreach (var item in _candidates.Values)
        {
            if (actual.TryGetValue(item.Token, out var selected)
                && item.Variant == selected)
            {
                item.MatchingToken = item.Token;
            }
        }
    }

    private sealed class Candidate
    {
        public Candidate(
            string variant,
            string token
        )
        {
            Variant = variant;
            Token = token;
        }

        internal string Variant { get; }
        internal string Token { get; }
        internal string? MatchingToken { get; set; }
    }

    private sealed class ManagerBinding
    {
        public string StorageKey { get; init; } = string.Empty;
        public string FieldKey { get; init; } = string.Empty;
        public string? TextValue { get; init; }
        public byte[]? BinaryValue { get; init; }
        public string? ReferenceValue { get; init; }
    }

    private sealed class OwnerToken
    {
        public string StorageKey { get; init; } = string.Empty;
        public string VersionToken { get; init; } = string.Empty;
    }
}
