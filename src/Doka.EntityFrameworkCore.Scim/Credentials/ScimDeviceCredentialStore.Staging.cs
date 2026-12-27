namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimDeviceCredentialStore
{
    internal async Task<IReadOnlyList<string>> StageAsync<TContext>(
        TContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord resource,
        JsonElement finalOrdinary,
        ImmutableArray<ScimWriteOnlyInput> inputs,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
        where TContext : DbContext
    {
        RequireDeviceScope(scope, type, resource);
        var fields = WriteOnlyFields(type);
        var submitted = Submitted(scope, fields, inputs);
        var effective = finalOrdinary.Deserialize<JsonObject>() ?? throw InvalidValue();
        var rows = await db
            .Set<ScimDeviceCredentialRecord>()
            .AsTracking()
            .Where(record => record.StorageKey == resource.StorageKey && !record.Returnable)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var changes = Merge(scope, resource, fields, submitted, effective, rows);
        if (ScimDeviceValueValidator.FindInvalidPath(
            type.BaseSchema,
            JsonSerializer.SerializeToElement(effective)) is not null)
        {
            throw InvalidValue();
        }

        await StageManufacturerClaimsAsync(db, resource, effective, session, cancellationToken)
            .ConfigureAwait(false);

        List<string> changed = [];

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < changes.Count; index++)
        {
            var (field, value, row) = changes[index];
            changed.Add(field.SchemaId + ":" + field.Name);
            var voucher = IsVoucher(field.SchemaId, field.Name);
            if (voucher && row is not null)
            {
                await ScimFdoOwnerRegistration
                    .WithdrawVoucherAsync(db, session, resource, row.AssignmentId, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                if (row is not null)
                {
                    session.Approve(db.Remove(row));
                }

                continue;
            }

            var sealedValue = Seal(scope, resource, field, value);
            if (voucher)
            {
                await StageVoucherAsync(db, scope, type, resource.Id, value, cancellationToken)
                    .ConfigureAwait(false);
            }

            StoreSealed(db, session, resource, field, row, sealedValue);
        }

        return changed;
    }

    private static void RequireDeviceScope(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord resource
    )
    {
        if (type.BaseSchema.Id != ScimDeviceSchemas.Device.Id
            || resource.BaseSchemaId != type.BaseSchema.Id
            || resource.StorageKey != ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, resource.Id)
            || resource.TenantId != scope.TenantId
            || resource.SourceId != scope.SourceId)
        {
            throw new InvalidOperationException("The device credential scope is invalid.");
        }
    }

    private static Dictionary<string, Field> WriteOnlyFields(
        ScimResourceTypeDefinition type
    ) => s_writeOnlyFields.GetValue(
        type,
        static definition => definition
            .Extensions
            .Where(extension => ScimDeviceSchemas.DeviceExtensions.Any(item => item.Id == extension.Schema.Id))
            .SelectMany(extension => extension
                .Schema
                .Attributes
                .Where(attribute => attribute.Mutability == ScimMutability.WriteOnly)
                .Select(attribute => new Field(extension.Schema.Id, attribute.Name)))
            .ToDictionary(f => f.Path, StringComparer.Ordinal));

    private static Dictionary<string, JsonElement> Submitted(
        ScimProvisioningScope scope,
        Dictionary<string, Field> fields,
        ImmutableArray<ScimWriteOnlyInput> inputs
    )
    {
        var submitted = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        // WHY: The immutable array is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var position = 0; position < inputs.Length; position++)
        {
            var value = inputs[position];
            if (!fields.TryGetValue(value.Path, out var field))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidPath,
                    "Unrecognized protected device field.");
            }

            Authorize(scope, field);
            if (value.GetValue()
                    .ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidValue,
                    "Invalid protected device field.");
            }

            submitted[value.Path] = value.GetValue();
        }

        return submitted;
    }

    /// <summary>
    ///     Applies submitted values and opened stored values to the effective document, and returns the rows to write
    ///     or remove.
    /// </summary>
    private List<(Field Field, JsonElement Value, ScimDeviceCredentialRecord? Row)> Merge(
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        Dictionary<string, Field> fields,
        Dictionary<string, JsonElement> submitted,
        JsonObject effective,
        List<ScimDeviceCredentialRecord> rows
    )
    {
        var byPath = rows.ToDictionary(row => Pointer(row.SchemaId, row.Attribute), StringComparer.Ordinal);
        List<(Field Field, JsonElement Value, ScimDeviceCredentialRecord? Row)> changes = [];
        foreach (var (path, field) in fields)
        {
            byPath.Remove(path, out var row);
            if (row is not null
                && row.CredentialKey != ScimIdentityReservation.KeyFor(resource.StorageKey, field.SchemaId, field.Name))
            {
                throw ConfigurationFailure();
            }

            var target = effective[field.SchemaId] as JsonObject;
            if (submitted.TryGetValue(path, out var value))
            {
                if (target is null
                    && value.ValueKind != JsonValueKind.Null)
                {
                    throw InvalidValue();
                }

                target?[field.Name] = value.Deserialize<JsonNode>();

                if (value.ValueKind != JsonValueKind.Null
                    || row is not null)
                {
                    changes.Add((field, value, row));
                }
            }
            else if (row is not null
                && target is null)
            {
                Authorize(scope, field);
                changes.Add((field, default, row));
            }
            else if (row is not null
                && target is not null)
            {
                target[field.Name] = Open(scope, resource, field, row);
            }
        }

        if (byPath.Count != 0)
        {
            throw ConfigurationFailure();
        }

        return changes;
    }

    private static void StoreSealed(
        DbContext db,
        ScimCreateSession session,
        ScimResourceRecord resource,
        Field field,
        ScimDeviceCredentialRecord? row,
        byte[] sealedValue
    )
    {
        if (row is null)
        {
            session.Approve(
                db.Add(
                    new ScimDeviceCredentialRecord
                    {
                        CredentialKey =
                            ScimIdentityReservation.KeyFor(resource.StorageKey, field.SchemaId, field.Name),
                        StorageKey = resource.StorageKey,
                        SchemaId = field.SchemaId,
                        Attribute = field.Name,
                        AssignmentId = session.OperationId,
                        Ciphertext = sealedValue,
                    }));

            return;
        }

        var entry = db.Entry(row);
        entry.Property(record => record.AssignmentId)
            .CurrentValue = session.OperationId;

        entry.Property(record => record.Ciphertext)
            .CurrentValue = sealedValue;

        session.Approve(entry);
    }

    private async Task StageVoucherAsync<TContext>(
        TContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        JsonElement value,
        CancellationToken cancellationToken
    )
        where TContext : DbContext
    {
        if (_vouchers is null)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "A configured FDO processing route is required.");
        }

        var pem = Encoding.UTF8.GetBytes(value.GetRequiredString());
        try
        {
            db
                .GetService<ScimCreateSession>()
                .BeginHostMapping();

            await ScimFdoOwnerRegistration
                .StageVoucherAsync(
                    _vouchers,
                    db,
                    scope,
                    type,
                    id,
                    pem,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Protection, owner-route and host exceptions can carry credential material in their messages or inner
        // exceptions, so they are replaced rather than wrapped; after cancellation any failure reports the
        // cancellation.
        catch when (!cancellationToken.IsCancellationRequested)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The FDO processing route could not accept this operation.");
        }
        catch
        {
            throw new OperationCanceledException(cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pem);
        }
    }
}
