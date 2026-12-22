namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Completes the group members of a write with the type and location of the resources they name.</summary>
internal sealed class ScimMemberCompletion
{
    private static readonly string[] s_derivedNames = [ScimAttributeNames.Type, ScimAttributeNames.Ref];

    private readonly Dictionary<string, (string Type, string? Reference)> _targets;

    private ScimMemberCompletion(
        Dictionary<string, (string Type, string? Reference)> targets
    )
    {
        _targets = targets;
    }

    // WHY: RFC 7643 section 2.4 asks the provider to canonicalize a multi-valued attribute by returning its "type"
    // when appropriate, and section 4.2 describes "$ref" as the URI of the member resource. A member names exactly
    // one resource of the inventory, so its resource type and location are known. They are supplied before the
    // write is versioned, journaled and returned, so every representation of the group carries them. Only a member
    // sent with its "value" is completed: a member sent by "$ref" alone already carries its reference and stays
    // concealed from a caller who cannot read references. A member that names no resource stays as sent and fails
    // the membership validation.
    // https://www.rfc-editor.org/rfc/rfc7643.html#section-2.4
    // https://www.rfc-editor.org/rfc/rfc7643.html#section-4.2
    internal static async Task<bool> SupplyAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord owner,
        JsonObject body,
        CancellationToken cancellationToken
    )
    {
        var completion = await ResolveAsync(db, scope, type, owner, [body], cancellationToken)
            .ConfigureAwait(false);

        return completion?.Supply(body) == true;
    }

    /// <summary>Resolves the resources named by the members of the given bodies; null when none names one.</summary>
    internal static async Task<ScimMemberCompletion?> ResolveAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord owner,
        IEnumerable<JsonObject> bodies,
        CancellationToken cancellationToken
    )
    {
        if (ScimMembershipTarget.FieldForSchema(type.BaseSchema.Id) != ScimAttributeNames.Members)
        {
            return null;
        }

        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var body in bodies)
        {
            foreach (var id in Members(body)
                .Select(Value)
                .OfType<string>())
            {
                keys.TryAdd(ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id), id);
            }
        }

        if (keys.Count == 0)
        {
            return null;
        }

        var storageKeys = keys.Keys.ToArray();
        var targets = await db
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(row => row.InventoryDigest == owner.InventoryDigest && storageKeys.Contains(row.StorageKey))
            .Select(row => new
            {
                row.StorageKey,
                row.Id,
                row.ResourceType,
                row.ResourceEndpoint,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (targets.Count == 0)
        {
            return null;
        }

        var resolved = new Dictionary<string, (string Type, string? Reference)>(StringComparer.Ordinal);
        foreach (var target in targets)
        {
            // WHY: A reference resolves only against the trusted service base; without one the type alone is known.
            var reference = scope.ServiceBase is { } root
                ? root.AbsoluteUri.TrimEnd('/')
                + "/"
                + target.ResourceEndpoint.Trim('/')
                + "/"
                + Uri.EscapeDataString(target.Id)
                : null;

            resolved[keys[target.StorageKey]] = (target.ResourceType, reference);
        }

        return new ScimMemberCompletion(resolved);
    }

    /// <summary>Adds the type and reference to every member sent with a value that names a known resource.</summary>
    internal bool Supply(
        JsonObject body
    )
    {
        var supplied = false;
        foreach (var member in Members(body))
        {
            if ((member.ContainsKey(ScimAttributeNames.Type) && member.ContainsKey(ScimAttributeNames.Ref))
                || Value(member) is not { } id
                || !_targets.TryGetValue(id, out var target))
            {
                continue;
            }

            supplied = true;
            member.TryAdd(ScimAttributeNames.Type, target.Type);
            if (target.Reference is not null)
            {
                member.TryAdd(ScimAttributeNames.Ref, target.Reference);
            }
        }

        return supplied;
    }

    /// <summary>
    ///     Returns a copy of the body without the member types and references that equal the values this completion
    ///     derives from the member values.
    /// </summary>
    /// <remarks>
    ///     WHY: The write authorization judges what the caller changes. A derived type or reference follows from the
    ///     member value the caller may write, so it is removed from both revisions alike before they are compared; a
    ///     type or reference that differs from the derived value stays and is judged as the caller's write.
    /// </remarks>
    internal JsonElement WithoutDerivedValues(
        JsonObject body
    )
    {
        var copy = body
            .DeepClone()
            .AsObject();

        foreach (var member in Members(copy))
        {
            if (Value(member) is not { } id
                || !_targets.TryGetValue(id, out var target))
            {
                continue;
            }

            foreach (var name in s_derivedNames)
            {
                var derived = name == ScimAttributeNames.Type
                    ? target.Type
                    : target.Reference;

                if (derived is not null
                    && member[name] is JsonValue sent
                    && sent.TryGetValue<string>(out var text)
                    && string.Equals(text, derived, StringComparison.Ordinal))
                {
                    member.Remove(name);
                }
            }
        }

        return JsonSerializer.SerializeToElement(copy);
    }

    private static IEnumerable<JsonObject> Members(
        JsonObject body
    ) => body[ScimAttributeNames.Members] is JsonArray members
        ? members.OfType<JsonObject>()
        : [];

    private static string? Value(
        JsonObject member
    ) => member[ScimAttributeNames.Value] is JsonValue value && value.TryGetValue<string>(out var id)
        ? id
        : null;
}
