namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private async Task<HashSet<string>> OrdinaryPolicyClaimsAsync(
        ScimProvisioningScope source,
        ScimResourceRecord owner,
        ScimResourceTypeDefinition type,
        string schemaId,
        string path,
        ScimAttributeDefinition field,
        CancellationToken cancellationToken
    )
    {
        var fieldKey = ScimIdentityReservation.KeyFor(type.Name, schemaId, path);
        var values = _context
            .Set<ScimAttributeRecord>()
            .AsNoTracking()
            .Where(row => row.StorageKey == owner.StorageKey && row.FieldKey == fieldKey && row.HasAssignedValue);

        var claims = new HashSet<string>(StringComparer.Ordinal);
        ScimReferenceComparison? references = null;
        await foreach (var row in values
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            if (row.SchemaId != schemaId
                || row.AttributePath != path
                || row.DataType != field.Type)
            {
                throw new InvalidOperationException("The stored field requires a separate data-type migration.");
            }

            if (field.Type == ScimAttributeType.Text
                && row.ScalarMatchKey
                != ScimIdentitySearchKeys.Match(ScimStringComparison.GetKey(row.ReadText(), field.CaseExact == true)))
            {
                throw new InvalidOperationException("The stored value requires a separate comparison-key migration.");
            }

            if (field.Type == ScimAttributeType.Reference)
            {
                references ??= ScimTypedScalarPredicate.References(
                    source.ServiceBase,
                    type,
                    source.EffectiveReferenceTypes);

                var canonical = references.GetAssignedKey(row.ReadReference(), field);
                var sort = ScimIdentitySearchKeys.Sort(canonical, true, ScimTextOrderOptions.Of(_context));
                if (row.ReferenceMatchKey != ScimIdentitySearchKeys.Match(canonical)
                    || row.ScalarSortKey != sort
                    || row.ScalarSortBucket != ScimIdentitySearchKeys.Bucket(sort))
                {
                    throw new InvalidOperationException(
                        "The stored reference requires a separate comparison-key migration.");
                }
            }

            if (field.Type is ScimAttributeType.WholeNumber or ScimAttributeType.FractionalNumber)
            {
                var lexeme = row.NumberLexeme
                    ?? throw new InvalidOperationException("The assigned numeric value is missing.");

                var order = ScimOrderedValues.ForNumber(lexeme);
                var sort = Convert.ToHexString(order);
                if (!order
                        .AsSpan()
                        .SequenceEqual(row.NumberOrder)
                    || row.ScalarSortKey != sort
                    || row.ScalarSortBucket != ScimIdentitySearchKeys.Bucket(sort))
                {
                    throw new InvalidOperationException(
                        "The stored number requires a separate comparison-key migration.");
                }
            }

            claims.Add(ScimUniqueAttributes.ClaimFor(row, owner.InventoryDigest, field.Uniqueness));
        }

        return claims;
    }

    private async Task<int> StageHistoricalClaimsAsync(
        ScimCreateSession session,
        ScimResourceRecord owner,
        HashSet<string> claims,
        CancellationToken cancellationToken
    )
    {
        var added = 0;
        var attributes = _context.Set<ScimAttributeClaim>();
        var local = attributes.Local;
        foreach (var batch in claims.Chunk(128))
        {
            var committed = await attributes
                .AsNoTracking()
                .Where(row => batch.Contains(row.Claim))
                .ToDictionaryAsync(row => row.Claim, row => row.StorageKey, cancellationToken)
                .ConfigureAwait(false);

            foreach (var claim in batch)
            {
                var previous = committed.GetValueOrDefault(claim)
                    ?? local.FindEntry(claim)
                        ?.Entity.StorageKey;

                if (previous is not null)
                {
                    if (previous != owner.StorageKey)
                    {
                        throw ScimUniqueAttributes.Conflict();
                    }

                    continue;
                }

                var next = new ScimAttributeClaim(claim, owner.StorageKey);
                session.Approve(_context.Add(next));
                session.AttributeClaims.Add(next);
                added++;
            }
        }

        return added;
    }

    private async Task<ScimProvisioningScope> PolicySourceAsync(
        ScimProvisioningScope operation,
        ScimResourceRecord owner,
        ScimAttributeDefinition field,
        Func<string, string, IEnumerable<ScimResourceTypeDefinition>> referenceTypes,
        CancellationToken cancellationToken
    )
    {
        var binding = await _context
            .Set<ScimReferenceSource>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.InventoryDigest == owner.InventoryDigest, cancellationToken)
            .ConfigureAwait(false);

        var source = new ScimProvisioningScope(
            owner.TenantId,
            owner.SourceId,
            operation.ActorId,
            serviceBase: binding is null
                ? null
                : new Uri(binding.ServiceBase),
            referenceTypes: referenceTypes(owner.TenantId, owner.SourceId));

        if (field.Type == ScimAttributeType.Reference)
        {
            await ScimReferenceSource
                .EnsureAsync(_context, source, null, cancellationToken)
                .ConfigureAwait(false);
        }

        return source;
    }
}
