namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountAdministration<TContext>
{
    /// <summary>
    ///     Sets an explicitly supplied local override, including JSON null, or removes it to reveal the current
    ///     authorized source or host baseline.
    /// </summary>
    public Task<long> SetProfileOverrideAsync(
        ScimProvisioningScope scope,
        string target,
        ScimAccountIdentity identity,
        string destination,
        ScimLocalOverride<JsonElement> value,
        long expectedTargetRevision,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        if (value is { IsSet: true, Value.ValueKind: JsonValueKind.Undefined })
        {
            throw new ArgumentException("Expected an explicit JSON value.", nameof(value));
        }

        return Run(
            scope,
            target,
            "profile-override",
            null,
            identity,
            async (db, mapping, operation, runCancellationToken) =>
            {
                var profile = mapping.Profile ?? throw new InvalidOperationException("A managed profile is required.");
                await mapping
                    .Host
                    .AuthorizeAsync(
                        db,
                        scope,
                        target,
                        "profile-override:" + destination,
                        null,
                        identity,
                        runCancellationToken)
                    .ConfigureAwait(false);

                var account = await ScimAccountMapping<TContext>
                    .AccountAsync(db, mapping.AccountId(identity), runCancellationToken)
                    .ConfigureAwait(false);

                Match(expectedTargetRevision, account.Revision);
                var key = ScimIdentityReservation.KeyFor(account.Id, "profile-field", destination);
                var field = await ScimAccountMapping<TContext>
                    .FindTrackedAsync(db.Set<ScimManagedProfileField>(), key, runCancellationToken)
                    .ConfigureAwait(false);

                if (!profile.CanOverride(destination)
                    && (value.IsSet || field?.OverrideJson is null))
                {
                    throw new InvalidOperationException("The selected destination is outside this generation.");
                }

                if (value.IsSet)
                {
                    profile.Validate(destination, value.Value);
                }

                if (!value.IsSet
                    && field?.OverrideJson is null)
                {
                    return account.Revision;
                }

                StageOverride(
                    db,
                    field,
                    key,
                    account,
                    destination,
                    profile,
                    value);

                await mapping
                    .ProjectAsync(
                        db,
                        scope,
                        account,
                        operation,
                        "profile-override",
                        false,
                        new ScimAccountProjectionOptions(ChangedOverride: destination),
                        runCancellationToken)
                    .ConfigureAwait(false);

                return account.Revision;
            },
            cancellationToken);
    }

    private static void StageOverride(
        TContext db,
        ScimManagedProfileField? field,
        string key,
        ScimAccountRecord account,
        string destination,
        IScimManagedProfile<TContext> profile,
        ScimLocalOverride<JsonElement> value
    )
    {
        if (field is null)
        {
            field = new ScimManagedProfileField(key, account.Id, destination, profile.MappingId)
            {
                Generation = profile.Generation,
            };

            db.Add(field);
        }

        field.OverrideJson = value.IsSet
            ? value.Value.GetRawText()
            : null;

        var entry = db.Entry(field);
        entry.DetectChanges();
        db
            .GetService<ScimCreateSession>()
            .Approve(entry);
    }

    /// <summary>
    ///     Reads separately authorized field provenance, provider desired value and local override for the selected
    ///     stable account incarnation.
    /// </summary>
    public Task<ScimProfileFieldEffect?> InspectProfileAsync(
        ScimProvisioningScope scope,
        string target,
        ScimAccountIdentity identity,
        string destination,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(destination);
        var mapping = _mappings.Single(m => m.Policy.Covers(scope.TenantId) && m.Policy.Target == target);

        return _store.RunObservationAsync<ScimProfileFieldEffect?>(
            scope,
            async (session, unitCancellationToken) =>
            {
                session.BeginHostMapping();
                await mapping
                    .Host
                    .AuthorizeAsync(
                        _store.Context,
                        scope,
                        target,
                        "inspect-profile:" + destination,
                        null,
                        identity,
                        unitCancellationToken)
                    .ConfigureAwait(false);

                var key = ScimIdentityReservation.KeyFor(mapping.AccountId(identity), "profile-field", destination);
                var state = await _store
                    .Context
                    .Set<ScimManagedProfileField>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(row => row.Id == key, unitCancellationToken)
                    .ConfigureAwait(false);

                if (state is null)
                {
                    return null;
                }

                var origins = ScimJsonValues.Required<ScimProfileOrigin[]>(state.OriginsJson);

                return new ScimProfileFieldEffect(
                    destination,
                    ScimProfileFieldAction.Preserve,
                    state.Managed,
                    Element(state.DesiredJson),
                    state.OverrideJson is not null,
                    Element(state.OverrideJson ?? state.DesiredJson),
                    state.Generation,
                    state.Revision,
                    origins,
                    origins
                        .Select(o => o.LinkKey)
                        .ToArray()) { MappingId = state.MappingId };
            },
            cancellationToken);

        static JsonElement? Element(
            string? json
        ) => json is null
            ? null
            : JsonSerializer.Deserialize<JsonElement>(json);
    }
}
