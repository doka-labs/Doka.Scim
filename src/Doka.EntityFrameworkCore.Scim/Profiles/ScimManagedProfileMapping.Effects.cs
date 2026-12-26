namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimManagedProfileMapping<TContext, TTarget>
{
    private List<ScimProfileFieldEffect> ComputeEffects(
        TContext db,
        ScimAccountRecord account,
        List<ProfileSnapshot> snapshots,
        string? changedOverride,
        bool preview,
        DateTimeOffset now
    )
    {
        var existing = db
            .Set<ScimManagedProfileField>()
            .Local
            .Where(row => row.AccountId == account.Id)
            .ToDictionary(row => row.Destination, StringComparer.Ordinal);

        if (existing.Values.Any(f
            => f.Revision > 0 && f.Generation == Generation && f.PolicyFingerprint != _fingerprint))
        {
            throw new InvalidOperationException("Profile rules changed without an authorized new generation.");
        }

        var owners = _profile.Owners.ToDictionary(owner => owner.Destination, StringComparer.Ordinal);
        List<ScimProfileFieldEffect> effects = [];
        foreach (var name in existing
            .Keys
            .Union(owners.Keys, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal))
        {
            existing.TryGetValue(name, out var field);
            owners.TryGetValue(name, out var owner);
            if (field is not null
                && field.Generation > Generation)
            {
                throw new InvalidOperationException("The field generation is obsolete.");
            }

            var decision = Decide(name, field, owner, snapshots, changedOverride);
            if (decision is null)
            {
                continue;
            }

            effects.Add(decision.Effect);
            if (preview)
            {
                continue;
            }

            StageField(
                db,
                account,
                name,
                field,
                owner,
                decision,
                now);
        }

        return effects;
    }

    private FieldDecision? Decide(
        string name,
        ScimManagedProfileField? field,
        ScimProfileOwner? owner,
        List<ProfileSnapshot> snapshots,
        string? changedOverride
    )
    {
        var previouslyOwned = field?.Managed == true;
        var owned = snapshots
            .Where(item => owner?.Sources.Contains(item.Link.Source, StringComparer.Ordinal) == true)
            .ToList();

        var inputs = owned
            .Select(item => new ScimProfileContribution(
                item.Link.Source,
                item.Link.UserId,
                item.Link.Revision,
                item.Revision,
                _profile.Projection.Compute(
                    name,
                    _managerFields.Contains(name)
                        ? item.WithManager
                        : item.Resource)))
            .ToList();

        var choice = Select(owner, inputs);
        var managed = choice.Used.Count != 0;
        if (managed && choice.Value.ValueKind != JsonValueKind.Undefined)
        {
            Validate(name, choice.Value);
        }

        var prior = field?.DesiredJson;
        var (desired, origins, previousOrigins) = Resolve(
            field,
            choice,
            inputs,
            owned
                .Select(item => item.Link.Id)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToList(),
            managed && previouslyOwned);

        var originsJson = JsonSerializer.Serialize(origins);
        var released = previouslyOwned && !managed;
        var clear = released && field is not null && (owner?.ClearOnRelease ?? field.ClearOnRelease);
        var change = field is null
            || field.Generation != Generation
            || field.Managed != managed
            || prior != desired
            || (managed && field.OriginsJson != originsJson)
            || name == changedOverride;

        if (!change
            || (field is null && !managed && name != changedOverride))
        {
            return null;
        }

        var mayAssign = managed || name == changedOverride || (clear && field?.OverrideJson is null);
        var effective = mayAssign switch
        {
            false => null,
            true when field?.OverrideJson is { } local => local,
            true when clear => "null",
            true => desired,
        };

        var assign = effective is not null
            && (field is null
                || field.Generation != Generation
                || managed != previouslyOwned
                || prior != desired
                || clear
                || name == changedOverride);

        var revision = checked((field?.Revision ?? 0) + 1);
        var effectOrigins = released
            ? previousOrigins
            : origins;

        var effect = new ScimProfileFieldEffect(
            name,
            Action(assign, released, name == changedOverride),
            managed,
            Element(desired),
            field?.OverrideJson is not null,
            Element(effective),
            Generation,
            revision,
            effectOrigins,
            effectOrigins
                .Select(o => o.LinkKey)
                .ToArray()) { MappingId = MappingId };

        return new FieldDecision(managed, released, desired, originsJson, revision, effect);
    }

    private static ScimProfileFieldAction Action(
        bool assigned,
        bool released,
        bool overrideEnded
    ) => assigned switch
    {
        true => ScimProfileFieldAction.Assign,
        false when released => ScimProfileFieldAction.Release,
        false when overrideEnded => ScimProfileFieldAction.RestoreLocal,
        false => ScimProfileFieldAction.Preserve,
    };

    private (string? Desired, ScimProfileOrigin[] Origins, ScimProfileOrigin[] PreviousOrigins) Resolve(
        ScimManagedProfileField? field,
        ScimProfileChoice choice,
        List<ScimProfileContribution> inputs,
        List<string> linkIds,
        bool stillOwned
    )
    {
        var prior = field?.DesiredJson;
        var desired = choice.Value.ValueKind == JsonValueKind.Undefined
            ? null
            : choice.Value.GetRawText();

        var origins = Origins(choice, inputs, linkIds);
        var previousOrigins = field is null
            ? []
            : ScimJsonValues.Required<ScimProfileOrigin[]>(field.OriginsJson);

        if (stillOwned
            && desired is null
            && prior is not null
            && field is not null
            && field.Generation == Generation
            && field.MappingId == MappingId
            && previousOrigins
                .Select(origin => origin.LinkKey)
                .ToHashSet(StringComparer.Ordinal)
                .SetEquals(origins.Select(origin => origin.LinkKey)))
        {
            return (prior, previousOrigins, previousOrigins);
        }

        return (desired, origins, previousOrigins);
    }

    private ScimProfileOrigin[] Origins(
        ScimProfileChoice choice,
        List<ScimProfileContribution> inputs,
        List<string> linkIds
    ) => choice
        .Used
        .Select(i => new ScimProfileOrigin(
            inputs[i].Source,
            inputs[i].UserId,
            inputs[i].LinkRevision,
            inputs[i].ResourceRevision,
            linkIds[i])
        {
            ProducingMappingId = MappingId,
            ProducingGeneration = Generation,
        })

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private void StageField(
        TContext db,
        ScimAccountRecord account,
        string name,
        ScimManagedProfileField? field,
        ScimProfileOwner? owner,
        FieldDecision decision,
        DateTimeOffset now
    )
    {
        if (field is null)
        {
            field = new ScimManagedProfileField(
                FieldKey(account.Id, name),
                account.Id,
                name,
                _profile.Projection.MappingId);

            db.Add(field);
        }

        field.Managed = decision.Managed;
        field.ReleasedUtcTicks = decision.Managed
            ? null
            : field.ReleasedUtcTicks ?? now.UtcTicks;

        field.ClearOnRelease = owner?.ClearOnRelease ?? field.ClearOnRelease;
        field.MappingId = _profile.Projection.MappingId;
        field.Generation = Generation;
        field.PolicyFingerprint = _fingerprint;
        field.DesiredJson = decision.Desired;
        if (decision.Managed
            || (!decision.Released && field.Revision == 0))
        {
            field.OriginsJson = decision.OriginsJson;
        }

        field.Revision = decision.Revision;
        var entry = db.Entry(field);
        entry.DetectChanges();
        db
            .GetService<ScimCreateSession>()
            .Approve(entry);
    }

    private static ScimProfileChoice Select(
        ScimProfileOwner? owner,
        List<ScimProfileContribution> inputs
    )
    {
        if (inputs.Count == 0)
        {
            return new ScimProfileChoice(default, []);
        }

        if (owner?.Resolve is null)
        {
            if (inputs.Count != 1)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Conflict,
                    ScimErrorKeywords.Uniqueness,
                    "The profile field has multiple eligible owners.");
            }

            return new ScimProfileChoice(inputs[0].Value, [0]);
        }

        var selected = owner.Resolve(inputs.AsReadOnly());
        if (selected
                .Used
                .Distinct()
                .Count()
            != selected.Used.Count
            || selected.Used.Any(i => i < 0 || i >= inputs.Count)
            || (selected.Used.Count == 0 && selected.Value.ValueKind != JsonValueKind.Undefined))
        {
            throw new InvalidOperationException("The profile policy selected an unauthorized origin.");
        }

        return selected;
    }

    private static string FieldKey(
        string account,
        string field
    ) => ScimIdentityReservation.KeyFor(account, "profile-field", field);

    private static JsonElement? Element(
        string? json
    ) => json is null
        ? null
        : JsonSerializer.Deserialize<JsonElement>(json);

    /// <summary>The computed state and reported effect of one changed profile field.</summary>
    private sealed record FieldDecision(
        bool Managed,
        bool Released,
        string? Desired,
        string OriginsJson,
        long Revision,
        ScimProfileFieldEffect Effect
    );
}
