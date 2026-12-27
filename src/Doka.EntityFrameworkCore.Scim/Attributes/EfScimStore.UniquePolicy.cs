namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    /// <summary>Atomically checks existing resources, claims each assigned value and activates one host-authorized
    /// custom uniqueness rule.</summary>
    /// <remarks>Server scope covers the exact tenant and source. Global scope covers this shared database. The callback
    /// authorizes that full scope.
    /// A conflict rolls back the activation. After correcting the data, repeat the call with a fresh context. Repeating
    /// a completed activation returns zero.
    /// For an ordinary reference field, repetition verifies the stored comparison keys and expected claims in the
    /// authorized scope. It changes and repairs nothing, and a difference throws an
    /// <see cref="InvalidOperationException" /> that names no stored value. Claims that no assigned value expects are
    /// not reported. The check reads the whole scope and holds its inventory lock meanwhile, so writers can wait for it
    /// or fail with a retryable conflict. Run it as a deliberate administrative step, not at every host
    /// start.</remarks>
    /// <returns>The number of claims added; zero when the rule was already active and, for an ordinary reference field,
    /// the check found no difference.</returns>
    public Task<int> ActivateAttributeUniquenessAsync(
        ScimProvisioningScope scope,
        ScimResourceCatalog catalog,
        ScimSchemaDefinition previousSchema,
        string path,
        Func<ScimProvisioningScope, string, string, ScimUniqueness, bool> authorize,
        CancellationToken cancellationToken
    ) => ActivateAttributeUniquenessAsync(
        scope,
        catalog,
        previousSchema,
        path,
        authorize,
        (_, _) => scope.ReferenceTypes,
        cancellationToken);

    /// <summary>Activates a custom uniqueness rule, resolving reference comparison catalogs for each affected tenant
    /// and source.</summary>
    /// <remarks>Scope, authorization, conflict and repetition follow the overload without a resolver. For an ordinary
    /// reference field, repetition verifies the stored comparison keys and expected claims in the authorized scope with
    /// the resolved catalogs. It changes and repairs nothing, and a difference throws an
    /// <see cref="InvalidOperationException" /> that names no stored value. Claims that no assigned value expects are
    /// not reported. The check reads the whole scope and holds its inventory lock meanwhile, so writers can wait for it
    /// or fail with a retryable conflict. Run it as a deliberate administrative step, not at every host
    /// start.</remarks>
    /// <returns>The number of claims added; zero when the rule was already active and, for an ordinary reference field,
    /// the check found no difference.</returns>
    public Task<int> ActivateAttributeUniquenessAsync(
        ScimProvisioningScope scope,
        ScimResourceCatalog catalog,
        ScimSchemaDefinition previousSchema,
        string path,
        Func<ScimProvisioningScope, string, string, ScimUniqueness, bool> authorize,
        Func<string, string, IEnumerable<ScimResourceTypeDefinition>> referenceTypes,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(previousSchema);
        var schemaId = previousSchema.Id;
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(authorize);
        ArgumentNullException.ThrowIfNull(referenceTypes);
        if (!catalog.Schemas.TryResolveSchemaPrefix(schemaId, out var schema)
            || schema.Id != schemaId
            || !ScimUniquePolicy.IsCustom(schemaId))
        {
            throw new ArgumentException("Expected a registered custom schema.", nameof(previousSchema));
        }

        var (field, isPrivate, shape) = ScimUniquePolicy.Describe(schema, path);
        var previousDescriptor = ScimUniquePolicy.Describe(previousSchema, path);
        if (previousDescriptor.Shape != shape
            || (previousDescriptor.Field.Uniqueness == ScimUniqueness.Global
                && field.Uniqueness == ScimUniqueness.Server))
        {
            throw new ArgumentException(
                "Only a compatible uniqueness introduction or strengthening is supported.",
                nameof(previousSchema));
        }

        if (field.Uniqueness == ScimUniqueness.None)
        {
            throw new ArgumentException("The selected descriptor must declare uniqueness.", nameof(path));
        }

        Demand();
        var inventory = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, string.Empty);
        var schemaScope = ScimUniquePolicy.ScopeKey(
            field.Uniqueness == ScimUniqueness.Global
                ? string.Empty
                : inventory,
            schemaId);

        var key = ScimIdentityReservation.KeyFor(schemaScope, path, string.Empty);
        var activation = new UniquenessActivation(
            scope,
            catalog,
            schemaId,
            path,
            field,
            isPrivate,
            shape,
            inventory,
            schemaScope,
            key,
            referenceTypes,
            Demand);

        return RunInventoryMutationAsync(
            scope,
            field.Uniqueness == ScimUniqueness.Global,
            (session, unitCancellationToken) => ActivateUniquenessAsync(session, activation, unitCancellationToken),
            cancellationToken);

        void Demand()
        {
            if (!authorize(scope, schemaId, path, field.Uniqueness))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Forbidden,
                    null,
                    "Uniqueness activation is not authorized.");
            }
        }
    }

    private async Task<int> ActivateUniquenessAsync(
        ScimCreateSession session,
        UniquenessActivation activation,
        CancellationToken cancellationToken
    )
    {
        if (activation.Field.Uniqueness == ScimUniqueness.Server)
        {
            await RequireNoGlobalPolicyAsync(activation, cancellationToken)
                .ConfigureAwait(false);
        }

        var existing = await _context
            .Set<ScimUniquePolicy>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.PolicyKey == activation.Key, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            if (existing.Shape != activation.Shape
                || existing.Mode != activation.Field.Uniqueness)
            {
                throw new InvalidOperationException("The active uniqueness descriptor differs.");
            }

            if (activation is { IsPrivate: false, Field.Type: ScimAttributeType.Reference })
            {
                activation.Demand();
                await VerifyReferencesAsync(activation, cancellationToken)
                    .ConfigureAwait(false);
            }

            activation.Demand();

            return 0;
        }

        var types = activation.Catalog.ResourceTypes.ToDictionary(type => type.Name, StringComparer.Ordinal);
        var added = 0;
        await foreach (var page in UniquenessOwnerPagesAsync(activation, cancellationToken)
            .ConfigureAwait(false))
        {
            foreach (var owner in page)
            {
                added = checked(added
                    + await ClaimOwnerAsync(session, activation, types, owner, cancellationToken)
                        .ConfigureAwait(false));
            }
        }

        activation.Demand();
        session.Approve(
            _context.Add(
                new ScimUniquePolicy(
                    activation.Key,
                    activation.SchemaScope,
                    activation.SchemaId,
                    activation.Path,
                    activation.Shape,
                    activation.Field.Uniqueness)));

        return added;
    }

    private async Task RequireNoGlobalPolicyAsync(
        UniquenessActivation activation,
        CancellationToken cancellationToken
    )
    {
        var global = ScimIdentityReservation.KeyFor(
            ScimUniquePolicy.ScopeKey(string.Empty, activation.SchemaId),
            activation.Path,
            string.Empty);

        if (await _context
            .Set<ScimUniquePolicy>()
            .AnyAsync(row => row.PolicyKey == global, cancellationToken)
            .ConfigureAwait(false))
        {
            throw new InvalidOperationException("The selected field already has an active global uniqueness policy.");
        }
    }

    /// <summary>Reads one owner's claims for the activated field and stages them for the new policy; returns the number
    /// of staged claims.</summary>
    private async Task<int> ClaimOwnerAsync(
        ScimCreateSession session,
        UniquenessActivation activation,
        Dictionary<string, ScimResourceTypeDefinition> types,
        ScimResourceRecord owner,
        CancellationToken cancellationToken
    )
    {
        var type = RequireActivationType(activation, types, owner);
        var source = activation.IsPrivate || activation.Field.Type == ScimAttributeType.Reference
            ? (await PolicySourceAsync(
                    activation.Scope,
                    owner,
                    activation.Field,
                    activation.ReferenceTypes,
                    cancellationToken)
                .ConfigureAwait(false)).WithReferenceCatalog(activation.Catalog)
            : activation.Scope;

        var claims = activation.IsPrivate
            ? await _private
                .ReadClaimsAsync(
                    _context,
                    source,
                    owner,
                    type,
                    activation.SchemaId,
                    activation.Path,
                    cancellationToken)
                .ConfigureAwait(false)
            : await OrdinaryPolicyClaimsAsync(
                    source,
                    owner,
                    type,
                    activation.SchemaId,
                    activation.Path,
                    activation.Field,
                    cancellationToken)
                .ConfigureAwait(false);

        return await StageHistoricalClaimsAsync(session, owner, claims, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads the resources that hold the activated schema in key order, one page at a time.</summary>
    private async IAsyncEnumerable<List<ScimResourceRecord>> UniquenessOwnerPagesAsync(
        UniquenessActivation activation,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var owners = UniquenessOwners(activation);
        string? last = null;
        while (true)
        {
            var page = last is null
                ? owners

                // WHY: The page query is executed below before the cursor advances.
                // ReSharper disable once AccessToModifiedClosure
                : owners.Where(owner => owner.StorageKey.CompareTo(last) > 0);

            var batch = await page
                .OrderBy(owner => owner.StorageKey)
                .Take(128)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (batch.Count == 0)
            {
                yield break;
            }

            yield return batch;

            last = batch[^1].StorageKey;
        }
    }

    /// <summary>Resources that hold the activated schema, limited to the source inventory for server
    /// uniqueness.</summary>
    private IQueryable<ScimResourceRecord> UniquenessOwners(
        UniquenessActivation activation
    )
    {
        var owners = _context
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(owner => _context
                .Set<ScimAttributeRecord>()
                .Any(row => row.StorageKey == owner.StorageKey
                    && row.SchemaId == activation.SchemaId
                    && row.AttributePath == ""));

        if (activation.Field.Uniqueness == ScimUniqueness.Server)
        {
            owners = owners.Where(row => row.InventoryDigest == activation.Inventory);
        }

        return owners;
    }

    private static ScimResourceTypeDefinition RequireActivationType(
        UniquenessActivation activation,
        Dictionary<string, ScimResourceTypeDefinition> types,
        ScimResourceRecord owner
    )
    {
        if (activation.Field.Uniqueness == ScimUniqueness.Server
            && (owner.TenantId != activation.Scope.TenantId || owner.SourceId != activation.Scope.SourceId))
        {
            throw new InvalidOperationException("The inventory differs from the authorized scope.");
        }

        if (!types.TryGetValue(owner.ResourceType, out var type)
            || type.BaseSchema.Id != owner.BaseSchemaId
            || !(type.BaseSchema.Id == activation.SchemaId
                || type.Extensions.Any(entry => entry.Schema.Id == activation.SchemaId)))
        {
            throw new InvalidOperationException("The activation catalog must cover every affected resource type.");
        }

        return type;
    }

    /// <summary>One authorized uniqueness activation of a custom schema attribute in its scope.</summary>
    private sealed record UniquenessActivation(
        ScimProvisioningScope Scope,
        ScimResourceCatalog Catalog,
        string SchemaId,
        string Path,
        ScimAttributeDefinition Field,
        bool IsPrivate,
        string Shape,
        string Inventory,
        string SchemaScope,
        string Key,
        Func<string, string, IEnumerable<ScimResourceTypeDefinition>> ReferenceTypes,
        Action Demand
    );
}
