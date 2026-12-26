namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimCustomCredentialStore
{
    private readonly IScimCustomAttributeProtection? _protection;
    private readonly IScimPrivateUniquenessAuthority? _uniqueness;

    public ScimCustomCredentialStore(
        IScimCustomAttributeProtection? protection,
        IScimPrivateUniquenessAuthority? uniqueness
    )
    {
        _protection = protection;
        _uniqueness = uniqueness;
    }

    internal static bool IsCustom(
        ScimResourceTypeDefinition type,
        string pointer
    )
    {
        if (type.BaseSchema.Id == ScimIdentitySchemas.User.Id
            && pointer == "/password")
        {
            return false;
        }

        if (type.BaseSchema.Id == ScimDeviceSchemas.Device.Id)
        {
            foreach (var extension in ScimDeviceSchemas.DeviceExtensions)
            {
                if (extension.Attributes.Any(field
                    => field.Mutability == ScimMutability.WriteOnly
                    && pointer == "/" + extension.Id + "/" + field.Name))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool HasCustom(
        ScimResourceTypeDefinition type
    )
    {
        foreach (var schema in type
            .Extensions
            .Select(item => item.Schema)
            .Prepend(type.BaseSchema))
        {
            var fields = new Stack<ScimAttributeDefinition>(schema.Attributes);
            while (fields.TryPop(out var field))
            {
                if ((field.IsPrivateInput
                        || field is { Returned: ScimReturned.Never, Mutability: ScimMutability.ReadOnly })
                    && IsCustom(
                        type,
                        (schema == type.BaseSchema
                            ? ""
                            : "/" + schema.Id)
                        + "/"
                        + field.Name))
                {
                    return true;
                }

                foreach (var child in field.SubAttributes)
                {
                    fields.Push(child);
                }
            }
        }

        return false;
    }

    internal async Task<Dictionary<string, JsonElement>> LoadAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        ScimResourceTypeDefinition type,
        CancellationToken cancellationToken
    )
    {
        if (!HasCustom(type))
        {
            return new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        }

        var record = await db
            .Set<ScimPrivateAttributeRecord>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.StorageKey == resource.StorageKey, cancellationToken)
            .ConfigureAwait(false);

        if (record is null)
        {
            return new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        }

        var binding = Binding(scope, resource, type);
        byte[]? plain = null;
        try
        {
            plain = _protection?.Unprotect(binding, record.Envelope) ?? throw Unavailable();
            return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(plain) ?? throw Unavailable();
        }

        // WHY: Protection, serializer and host exceptions can carry credential material in their messages or inner
        // exceptions, so every failure is replaced by the generic unavailable error.
        catch
        {
            throw Unavailable();
        }
        finally
        {
            if (plain is not null)
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
    }

    internal async Task<HashSet<string>> ReadClaimsAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceRecord owner,
        ScimResourceTypeDefinition type,
        string schemaId,
        string path,
        CancellationToken cancellationToken
    )
    {
        var values = await LoadAsync(db, scope, owner, type, cancellationToken)
            .ConfigureAwait(false);

        if (values.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var body = await ScimAttributeRepository
                .ReadAsync(db, scope, owner.Id, type, null, cancellationToken)
                .ConfigureAwait(false)
            ?? throw new InvalidOperationException("The private claim owner could not be loaded.");

        return ScimPrivateUniqueness.Prepare(
            scope,
            owner,
            type,
            JsonSerializer.SerializeToElement(body),
            values,
            _uniqueness,
            schemaId,
            path);
    }

    internal async Task<List<string>> StageAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord resource,
        Dictionary<string, JsonElement> stored,
        ImmutableArray<ScimWriteOnlyInput> inputs,
        JsonElement before,
        JsonElement desired,
        ScimPatchResult? patch,
        ScimCreateSession session,
        ImmutableArray<ScimWriteOnlyInput> generated,
        Func<CancellationToken, Task<IReadOnlyDictionary<string, JsonElement>>>? serverAssignments,
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyDictionary<string, JsonElement>>>?
            generatePrivateChildren,
        bool serverAssignmentsRequested,
        CancellationToken cancellationToken
    )
    {
        var stage = new ScimPrivateStage(scope, type, before, desired, patch);
        stage.RetainStored(stored, inputs);

        // WHY: The immutable array is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < inputs.Length; index++)
        {
            var assignment = inputs[index];
            stage.Apply(assignment);
        }

        stage.ApplyGenerated(generated);
        var values = stage.Values;
        if (values.Count != 0
            || serverAssignmentsRequested
            || (serverAssignments is not null && before.ValueKind == JsonValueKind.Undefined))
        {
            await ScimResourceInputValidator
                .ApplyPrivateServerValuesAsync(
                    type,
                    values,
                    stage.PriorOwners,
                    stage.RetainedOwners,
                    before.ValueKind == JsonValueKind.Undefined || serverAssignmentsRequested,
                    stage.Comparison(),
                    serverAssignments,
                    generatePrivateChildren,
                    stage.Changed,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (patch is null
            && stored.Count != 0)
        {
            ValidatePrimaryOwners(values);
        }

        ScimResourceInputValidator.ValidateServerList(type, desired, values, stage.Comparison());
        var claims = ScimPrivateUniqueness.Prepare(scope, resource, type, desired, values, _uniqueness);
        if (session.PrivateAttributeClaims.TryGetValue(resource.StorageKey, out var existing))
        {
            existing.UnionWith(claims);
        }
        else
        {
            session.PrivateAttributeClaims[resource.StorageKey] = claims;
        }

        if (stage.Changed.Count == 0
            && stored.Count == values.Count
            && stored.All(pair => values.TryGetValue(pair.Key, out var value)
                && JsonElement.DeepEquals(pair.Value, value)))
        {
            return [];
        }

        var binding = Binding(scope, resource, type);

        // WHY: A newly reserved resource cannot own a previous envelope. Probing a missing key on create would hold an
        // InnoDB gap lock until the subsequent insert.
        var record = before.ValueKind == JsonValueKind.Undefined
            ? null
            : await db
                .Set<ScimPrivateAttributeRecord>()
                .AsTracking()
                .SingleOrDefaultAsync(row => row.StorageKey == resource.StorageKey, cancellationToken)
                .ConfigureAwait(false);

        Store(db, session, resource, record, binding, values);

        return [.. stage.Changed];
    }

    private void Store(
        DbContext db,
        ScimCreateSession session,
        ScimResourceRecord resource,
        ScimPrivateAttributeRecord? record,
        ScimCustomAttributeBinding binding,
        Dictionary<string, JsonElement> values
    )
    {
        if (values.Count == 0)
        {
            if (record is not null)
            {
                session.Approve(db.Remove(record));
            }

            return;
        }

        var sealedValue = Seal(binding, values);
        if (record is null)
        {
            session.Approve(
                db.Add(
                    new ScimPrivateAttributeRecord
                    {
                        StorageKey = resource.StorageKey,
                        Envelope = sealedValue,
                    }));
        }
        else
        {
            var entry = db.Entry(record);
            entry.Property(row => row.Envelope)
                .CurrentValue = sealedValue;

            session.Approve(entry);
        }
    }

    private byte[] Seal(
        ScimCustomAttributeBinding binding,
        Dictionary<string, JsonElement> values
    )
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(values);
        try
        {
            var sealedValue = _protection?.Protect(binding, plain) ?? throw Unavailable();
            if (sealedValue.Length == 0
                || sealedValue
                    .AsSpan()
                    .SequenceEqual(plain))
            {
                throw Unavailable();
            }

            return sealedValue;
        }

        // WHY: Protection, serializer and host exceptions can carry credential material in their messages or inner
        // exceptions, so every failure is replaced by the generic unavailable error.
        catch
        {
            throw Unavailable();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    internal static async Task DeleteAsync(
        DbContext db,
        ScimResourceRecord resource,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        var row = await db
            .Set<ScimPrivateAttributeRecord>()
            .AsTracking()
            .SingleOrDefaultAsync(item => item.StorageKey == resource.StorageKey, cancellationToken)
            .ConfigureAwait(false);

        if (row is not null)
        {
            session.Approve(db.Remove(row));
        }
    }

    private static ScimCustomAttributeBinding Binding(
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        ScimResourceTypeDefinition type
    )
    {
        if (resource.TenantId != scope.TenantId
            || resource.SourceId != scope.SourceId
            || resource.BaseSchemaId != type.BaseSchema.Id
            || resource.StorageKey != ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, resource.Id))
        {
            throw Unavailable();
        }

        return new ScimCustomAttributeBinding(scope.TenantId, scope.SourceId, resource.Id, type.BaseSchema.Id);
    }

    internal static ScimProtocolException Unavailable() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "Private attribute processing is unavailable.");
}
