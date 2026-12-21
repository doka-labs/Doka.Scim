namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimUniqueAttributes
{
    // WHY: Attribute claims name their field by a hash, so this label never equals the field of an attribute claim.
    private const string RecordKeyField = "record-key";

    internal static async Task StageAsync(
        DbContext db,
        ScimResourceRecord resource,
        ScimResourceTypeDefinition type,
        List<ScimAttributeRecord> rows,
        bool replacing,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        await ScimUniquePolicy
            .ValidateWriterAsync(db, resource.InventoryDigest, type, cancellationToken)
            .ConfigureAwait(false);

        var unique = UniqueFields(type);
        var claims = session.PrivateAttributeClaims.GetValueOrDefault(resource.StorageKey)
            ?? new HashSet<string>(StringComparer.Ordinal);

        if (unique.Count == 0
            && claims.Count == 0)
        {
            if (replacing)
            {
                await DeleteAsync(db, resource, session, cancellationToken)
                    .ConfigureAwait(false);
            }

            return;
        }

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            if (!unique.TryGetValue((row.SchemaId, row.AttributePath), out var mode)
                || !row.HasAssignedValue)
            {
                continue;
            }

            claims.Add(
                ClaimFor(
                    row,
                    ScimDeviceUniqueness.IsTenantWide(row.SchemaId)
                        ? ScimDeviceUniqueness.Domain(resource.TenantId)
                        : resource.InventoryDigest,
                    mode));
        }

        if (replacing)
        {
            foreach (var held in await Owned(db, resource)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                if (!claims.Remove(held.Claim))
                {
                    session.Approve(db.Remove(held));
                }
            }
        }

        foreach (var id in claims)
        {
            await AddClaimAsync(db, resource, session, id, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Returns the uniqueness mode of every ordinary field and sub-attribute that takes a claim.</summary>
    private static Dictionary<(string Schema, string Path), ScimUniqueness> UniqueFields(
        ScimResourceTypeDefinition type
    )
    {
        var unique = new Dictionary<(string Schema, string Path), ScimUniqueness>();
        foreach (var schema in type
            .Extensions
            .Select(entry => entry.Schema)
            .Prepend(type.BaseSchema))
        {
            foreach (var field in schema.Attributes)
            {
                if (ReferenceEquals(schema, ScimIdentitySchemas.User)
                    && field.Name == ScimAttributeNames.UserName)
                {
                    continue;
                }

                if (field.Uniqueness != ScimUniqueness.None
                    && !ScimPrivateUniqueness.ProtectedTree(field))
                {
                    unique.Add((schema.Id, field.Name), field.Uniqueness);
                }

                foreach (var child in field.SubAttributes)
                {
                    if (child.Uniqueness != ScimUniqueness.None
                        && !field.RequiresProtectedStorage
                        && !child.RequiresProtectedStorage)
                    {
                        unique.Add((schema.Id, field.Name + "." + child.Name), child.Uniqueness);
                    }
                }
            }
        }

        return unique;
    }

    private static async Task AddClaimAsync(
        DbContext db,
        ScimResourceRecord resource,
        ScimCreateSession session,
        string id,
        CancellationToken cancellationToken
    )
    {
        // WHY: A previous operation on this context can still track the former owner after another context released
        // it.
        var tracked = db
            .Set<ScimAttributeClaim>()
            .Local
            .FindEntry(id);

        if (tracked is not null)
        {
            if (tracked.State == EntityState.Added
                && tracked.Entity.StorageKey != resource.StorageKey)
            {
                throw Conflict();
            }

            if (await db
                .Set<ScimAttributeClaim>()
                .AsNoTracking()
                .AnyAsync(row => row.Claim == id && row.StorageKey != resource.StorageKey, cancellationToken)
                .ConfigureAwait(false))
            {
                throw Conflict();
            }

            if (tracked.State != EntityState.Unchanged)
            {
                throw new InvalidOperationException("The attribute claim is already changing.");
            }

            tracked.State = EntityState.Detached;
        }

        var claim = new ScimAttributeClaim(id, resource.StorageKey);
        session.Approve(db.Add(claim));
        session.AttributeClaims.Add(claim);
    }

    /// <summary>
    ///     Claims the record key a channel creates the resource under, so that two concurrent creations of the same
    ///     key conflict on the claim; a later change of the resource releases the claim.
    /// </summary>
    internal static void ClaimRecordKey(
        ScimCreateSession session,
        ScimResourceRecord resource,
        string? key
    )
    {
        if (key is null)
        {
            return;
        }

        if (!session.PrivateAttributeClaims.TryGetValue(resource.StorageKey, out var claims))
        {
            claims = new HashSet<string>(StringComparer.Ordinal);
            session.PrivateAttributeClaims[resource.StorageKey] = claims;
        }

        claims.Add(ScimIdentityReservation.KeyFor(resource.InventoryDigest, RecordKeyField, key));
    }

    internal static string ClaimFor(
        ScimAttributeRecord row,
        string inventory,
        ScimUniqueness mode
    )
    {
        var type = row.DataType
            ?? throw new InvalidOperationException("Expected a simple SCIM attribute comparison value.");

        var field = ScimIdentityReservation.KeyFor(row.SchemaId, row.AttributePath, type.ToString());

        return ScimIdentityReservation.KeyFor(
            mode == ScimUniqueness.Global
                ? string.Empty
                : inventory,
            field,
            Scalar(row));
    }

    private static string Scalar(
        ScimAttributeRecord row
    ) => row.DataType switch
    {
        ScimAttributeType.Text => row.ScalarMatchKey ?? throw UnpreparedKey(),
        ScimAttributeType.Reference => row.ReferenceMatchKey ?? throw UnpreparedKey(),
        ScimAttributeType.WholeNumber or ScimAttributeType.FractionalNumber => row.ScalarSortKey
            ?? throw UnpreparedKey(),
        _ => throw new InvalidOperationException("Expected a simple SCIM attribute comparison value."),
    };

    internal static async Task DeleteAsync(
        DbContext db,
        ScimResourceRecord resource,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        foreach (var item in await Owned(db, resource)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            session.Approve(db.Remove(item));
        }
    }

    // WHY: Row preparation sets the comparison key of every simple value before a claim is written.
    private static InvalidOperationException UnpreparedKey() => new("The attribute row lacks its comparison key.");

    private static IQueryable<ScimAttributeClaim> Owned(
        DbContext db,
        ScimResourceRecord resource
    ) => db
        .Set<ScimAttributeClaim>()
        .AsTracking()
        .Where(row => row.StorageKey == resource.StorageKey);

    internal static ScimProtocolException Conflict() => new(
        ScimHttpStatusCodes.Conflict,
        ScimErrorKeywords.Uniqueness,
        "An attribute value is already assigned.");

    internal static async Task<bool> CommittedConflictAsync(
        DbContext db,
        List<ScimAttributeClaim> attempted,
        CancellationToken cancellationToken
    )
    {
        foreach (var group in attempted.GroupBy(row => row.StorageKey, StringComparer.Ordinal))
        {
            foreach (var ids in group
                .Select(row => row.Claim)
                .Chunk(128))
            {
                var owner = group.Key;
                if (await db
                    .Set<ScimAttributeClaim>()
                    .AsNoTracking()
                    .AnyAsync(row => ids.Contains(row.Claim) && row.StorageKey != owner, cancellationToken)
                    .ConfigureAwait(false))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
