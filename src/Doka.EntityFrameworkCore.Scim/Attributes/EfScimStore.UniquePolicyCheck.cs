namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    /// <summary>Compares the keys and claims of every assigned reference in the activated scope with those its URI
    /// produces; reads only.</summary>
    /// <remarks>A claim stores its hash and owner but not its field, so a surplus claim cannot be attributed to the
    /// checked field and stays unreported.</remarks>
    private async Task VerifyReferencesAsync(
        UniquenessActivation activation,
        CancellationToken cancellationToken
    )
    {
        var types = activation.Catalog.ResourceTypes.ToDictionary(type => type.Name, StringComparer.Ordinal);
        Dictionary<string, ScimProvisioningScope> sources = new(StringComparer.Ordinal);
        Dictionary<(string Inventory, string Type), ScimReferenceComparison> comparisons = [];
        await foreach (var page in UniquenessOwnerPagesAsync(activation, cancellationToken)
            .ConfigureAwait(false))
        {
            await AddSourcesAsync(activation, page, sources, cancellationToken)
                .ConfigureAwait(false);

            foreach (var owner in page)
            {
                var type = RequireActivationType(activation, types, owner);
                if (!comparisons.ContainsKey((owner.InventoryDigest, type.Name)))
                {
                    var source = sources[owner.InventoryDigest];
                    comparisons[(owner.InventoryDigest, type.Name)] = ScimTypedScalarPredicate.References(
                        source.ServiceBase,
                        type,
                        source.EffectiveReferenceTypes);
                }
            }

            var expected = await ExpectedClaimsAsync(activation, page, comparisons, cancellationToken)
                .ConfigureAwait(false);

            await RequireClaimsAsync(expected, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Adds the reference configuration of every inventory that the page reaches first.</summary>
    private async Task AddSourcesAsync(
        UniquenessActivation activation,
        List<ScimResourceRecord> page,
        Dictionary<string, ScimProvisioningScope> sources,
        CancellationToken cancellationToken
    )
    {
        var added = page
            .DistinctBy(owner => owner.InventoryDigest, StringComparer.Ordinal)
            .Where(owner => !sources.ContainsKey(owner.InventoryDigest))
            .ToArray();

        if (added.Length == 0)
        {
            return;
        }

        var inventories = added
            .Select(owner => owner.InventoryDigest)
            .ToArray();

        var bindings = await _context
            .Set<ScimReferenceSource>()
            .AsNoTracking()
            .Where(row => inventories.Contains(row.InventoryDigest))
            .ToDictionaryAsync(row => row.InventoryDigest, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        foreach (var owner in added)
        {
            var binding = bindings.GetValueOrDefault(owner.InventoryDigest);
            var source = PolicySource(activation.Scope, owner, binding, activation.ReferenceTypes);
            binding?.Require(source);
            sources.Add(owner.InventoryDigest, source.WithReferenceCatalog(activation.Catalog));
        }
    }

    /// <summary>Checks the stored keys of the page's references; returns the owner each claim must have.</summary>
    private async Task<Dictionary<string, string>> ExpectedClaimsAsync(
        UniquenessActivation activation,
        List<ScimResourceRecord> page,
        Dictionary<(string Inventory, string Type), ScimReferenceComparison> comparisons,
        CancellationToken cancellationToken
    )
    {
        var owners = page.ToDictionary(owner => owner.StorageKey, StringComparer.Ordinal);
        var storageKeys = owners.Keys.ToArray();
        var fieldKeys = page
            .Select(owner => owner.ResourceType)
            .Distinct(StringComparer.Ordinal)
            .Select(type => ScimIdentityReservation.KeyFor(type, activation.SchemaId, activation.Path))
            .ToArray();

        var values = _context
            .Set<ScimAttributeRecord>()
            .AsNoTracking()
            .Where(row => storageKeys.Contains(row.StorageKey)
                && fieldKeys.Contains(row.FieldKey)
                && row.HasAssignedValue);

        Dictionary<string, string> expected = new(StringComparer.Ordinal);
        await foreach (var row in values
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            var owner = owners[row.StorageKey];
            RequireStoredField(row, activation.SchemaId, activation.Path, activation.Field);
            try
            {
                RequireReferenceKeys(row, activation.Field, comparisons[(owner.InventoryDigest, owner.ResourceType)]);
            }
            catch (ScimProtocolException error)
            {
                // WHY: The comparison reports an invalid URI as a client error, but here the URI is stored state.
                throw new InvalidOperationException("A stored reference is invalid for its declared target.", error);
            }

            var claim = ScimUniqueAttributes.ClaimFor(row, owner.InventoryDigest, activation.Field.Uniqueness);
            if (!expected.TryAdd(claim, owner.StorageKey)
                && expected[claim] != owner.StorageKey)
            {
                throw ForeignClaim();
            }
        }

        return expected;
    }

    private async Task RequireClaimsAsync(
        Dictionary<string, string> expected,
        CancellationToken cancellationToken
    )
    {
        foreach (var batch in expected.Keys.Chunk(128))
        {
            var stored = await ReadClaimOwnersAsync(batch, cancellationToken)
                .ConfigureAwait(false);

            foreach (var claim in batch)
            {
                if (!stored.TryGetValue(claim, out var owner))
                {
                    throw new InvalidOperationException("A stored reference lacks its uniqueness claim.");
                }

                if (owner != expected[claim])
                {
                    throw ForeignClaim();
                }
            }
        }
    }

    private static InvalidOperationException ForeignClaim() => new(
        "The uniqueness claim of a stored reference belongs to another resource.");
}
