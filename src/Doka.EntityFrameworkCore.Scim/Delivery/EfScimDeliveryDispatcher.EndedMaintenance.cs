namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimDeliveryDispatcher<TContext>
{
    /// <summary>
    ///     Returns the payload of an account effect without the assignments of profile fields whose maintenance
    ///     changed hands after the effect was committed.
    /// </summary>
    /// <remarks>
    ///     A detach ends the maintenance of a field and keeps the value the application has. An older assignment that
    ///     still waits would replace that value, so it reaches the receiver as a preserved field. The same holds for
    ///     an older clearing of a field that a later link maintains again. A maintained field always has a row, so a
    ///     missing row means that the field was released and its row was removed since. A local override stays in the
    ///     payload, because the application owns that value.
    /// </remarks>
    private async Task<string> WithoutEndedMaintenanceAsync(
        string payload,
        CancellationToken cancellationToken
    )
    {
        if (!_profile.AccountProjection
            || JsonNode.Parse(payload) is not JsonObject document
            || document["profileFields"] is not JsonArray fields)
        {
            return payload;
        }

        var assignments = fields
            .Select((field, index) => (Index: index,
                Effect: field?.Deserialize<ScimProfileFieldEffect>()
                ?? throw new InvalidOperationException("A stored profile effect names its field.")))
            .Where(field => field.Effect is { Action: ScimProfileFieldAction.Assign, HasOverride: false })
            .ToArray();

        if (assignments.Length == 0)
        {
            return payload;
        }

        var account = ScimAccountRecord.KeyFor(
            _profile.Tenant,
            _profile.Target,
            new ScimAccountIdentity(Text(document, "account"), Text(document, "incarnation")));

        var current = await Context
            .Set<ScimManagedProfileField>()
            .AsNoTracking()
            .Where(row => row.AccountId == account)
            .ToDictionaryAsync(row => row.Destination, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        var changed = false;
        foreach (var (index, effect) in assignments)
        {
            var superseded = current.TryGetValue(effect.Destination, out var field)
                ? field.Revision > effect.Revision && field.Managed != effect.Managed
                : effect.Managed;

            if (!superseded)
            {
                continue;
            }

            fields[index] = JsonSerializer.SerializeToNode(
                effect with
                {
                    Action = ScimProfileFieldAction.Preserve,
                    Desired = null,
                    Effective = null,
                });

            changed = true;
        }

        return changed
            ? document.ToJsonString()
            : payload;
    }

    private static string Text(
        JsonObject document,
        string name
    ) => document[name]
            ?.GetValue<string>()
        ?? throw new InvalidOperationException("A stored account effect names its account.");
}
