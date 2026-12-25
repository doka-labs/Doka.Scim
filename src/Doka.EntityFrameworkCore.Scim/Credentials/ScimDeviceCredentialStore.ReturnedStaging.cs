namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimDeviceCredentialStore
{
    internal async Task<List<string>> StageReturnedAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord resource,
        JsonObject desired,
        JsonObject? previous,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        List<string> changes = [];
        if (HasCustomFields(type))
        {
            await StageCustomReturnedAsync(
                    db,
                    scope,
                    resource,
                    type,
                    desired,
                    previous,
                    changes,
                    session,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var fields = ReturnedFields(type);
        if (fields.Length == 0)
        {
            return changes;
        }

        if (type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id)
        {
            PrepareEndpointCredentials(scope, type, resource, desired, previous, session);
        }

        foreach (var field in fields)
        {
            var next = Container(desired, field)?[field.Name];
            var old = previous is null
                ? null
                : Container(previous, field)?[field.Name];

            if (JsonNode.DeepEquals(next, old))
            {
                continue;
            }

            if (field.SchemaId != ScimDeviceSchemas.EndpointApp.Id)
            {
                Authorize(scope, field);
            }

            var key = ScimIdentityReservation.KeyFor(resource.StorageKey, field.SchemaId, field.Name);
            var row = await db
                .Set<ScimDeviceCredentialRecord>()
                .AsTracking()
                .SingleOrDefaultAsync(item => item.CredentialKey == key, cancellationToken)
                .ConfigureAwait(false);

            StoreReturned(
                db,
                scope,
                resource,
                session,
                field,
                key,
                row,
                next);

            changes.Add(field.SchemaId + ":" + field.Name);
        }

        return changes;
    }

    /// <summary>
    ///     Validates an endpoint application's authentication mode and, on enrollment, generates its client token;
    ///     an existing token is carried over unchanged.
    /// </summary>
    private void PrepareEndpointCredentials(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord resource,
        JsonObject desired,
        JsonObject? previous,
        ScimCreateSession session
    )
    {
        var json = JsonSerializer.SerializeToElement(desired);
        if (ScimDeviceValueValidator.FindInvalidPath(type.BaseSchema, json) is not null)
        {
            throw InvalidValue();
        }

        var certificateChanged = previous is null
            || !JsonNode.DeepEquals(
                previous[ScimAttributeNames.CertificateInfo],
                desired[ScimAttributeNames.CertificateInfo]);

        if (certificateChanged)
        {
            var cert = json.TryGetProperty(ScimAttributeNames.CertificateInfo, out var value)
                ? value
                : default;

            var mode = ChooseEndpointAuthentication(scope, resource, json, cert);
            if (previous is null)
            {
                EnrollEndpoint(
                    scope,
                    type,
                    resource,
                    desired,
                    session,
                    cert,
                    mode);
            }
            else if (mode is ScimEndpointAuthentication.Token or ScimEndpointAuthentication.Both
                != previous[ScimAttributeNames.ClientToken] is not null)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidValue,
                    "The endpoint credential change requires explicit service reconfiguration.");
            }
        }

        if (previous?[ScimAttributeNames.ClientToken] is { } token)
        {
            desired[ScimAttributeNames.ClientToken] = token.DeepClone();
        }
    }

    private ScimEndpointAuthentication ChooseEndpointAuthentication(
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        JsonElement json,
        JsonElement cert
    )
    {
        var mode = _endpoints?.ChooseAuthentication(
                scope,
                resource.Id,
                json
                    .GetProperty(ScimAttributeNames.ApplicationType)
                    .GetRequiredString(),
                cert)
            ?? (cert.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
                ? ScimEndpointAuthentication.Token
                : throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "A qualified certificate enrollment service is required."));

        var hasCert = cert.ValueKind == JsonValueKind.Object;
        if (!Enum.IsDefined(mode)
            || mode is ScimEndpointAuthentication.Certificate or ScimEndpointAuthentication.Both != hasCert)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "The endpoint application cannot use the submitted authentication mode.");
        }

        return mode;
    }

    /// <summary>Requires an authorized response route for the enrollment results and generates the client
    /// token.</summary>
    private void EnrollEndpoint(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord resource,
        JsonObject desired,
        ScimCreateSession session,
        JsonElement cert,
        ScimEndpointAuthentication mode
    )
    {
        var schema = type.BaseSchema.Id;
        var reader = session.AsyncExecution is null
            ? scope
            : scope.CreateCompletionReadScope();

        bool CanReturn(
            string path
        ) => reader.CanReadField(schema, path) && reader.AllowsEnrollmentField(schema, path);

        if (cert.ValueKind == JsonValueKind.Object
            && (!CanReturn(ScimAttributeNames.CertificateInfo)
                || cert
                    .EnumerateObject()
                    .Any(item => !CanReturn(ScimAttributeNames.CertificateInfo + "." + item.Name))))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The accepted certificate information requires an authorized enrollment response.");
        }

        if (mode is not (ScimEndpointAuthentication.Token or ScimEndpointAuthentication.Both))
        {
            return;
        }

        if (!scope.CanReadField(schema, ScimAttributeNames.ClientToken)
            || !MayDisclose(scope, resource.Id, schema, ScimAttributeNames.ClientToken)
            || ((!CanReturn(ScimAttributeNames.ClientToken)
                    || (session.AsyncExecution is not null
                        && !scope.AllowsCompletionCredential(schema, ScimAttributeNames.ClientToken)))
                && _disclosure?.HasAgreedTokenRetrieval(scope, resource.Id) != true))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "An authorized endpoint credential delivery route is required.");
        }

        if (session.AsyncExecution is { } execution)
        {
            execution.AgreedEnrollmentRetrieval = ()
                => MayDisclose(scope, resource.Id, schema, ScimAttributeNames.ClientToken)
                && _disclosure?.HasAgreedTokenRetrieval(scope, resource.Id) == true;
        }

        desired[ScimAttributeNames.ClientToken] = GenerateEndpointToken();
    }

    private void StoreReturned(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        ScimCreateSession session,
        Field field,
        string key,
        ScimDeviceCredentialRecord? row,
        JsonNode? next
    )
    {
        if (row is not null
            && (!row.Returnable
                || row.StorageKey != resource.StorageKey
                || row.SchemaId != field.SchemaId
                || row.Attribute != field.Name))
        {
            throw ConfigurationFailure();
        }

        if (next is null)
        {
            if (row is not null)
            {
                session.Approve(db.Remove(row));
            }

            return;
        }

        var payload = Seal(scope, resource, field, JsonSerializer.SerializeToElement(next));
        if (row is null)
        {
            session.Approve(
                db.Add(
                    new ScimDeviceCredentialRecord
                    {
                        StorageKey = resource.StorageKey,
                        CredentialKey = key,
                        SchemaId = field.SchemaId,
                        Attribute = field.Name,
                        Returnable = true,
                        AssignmentId = session.OperationId,
                        Ciphertext = payload,
                    }));

            return;
        }

        var entry = db.Entry(row);
        entry.Property(item => item.Ciphertext)
            .CurrentValue = payload;

        entry.Property(item => item.AssignmentId)
            .CurrentValue = session.OperationId;

        session.Approve(entry);
    }

    private static string GenerateEndpointToken()
    {
        Span<byte> bytes = stackalloc byte[32];
        try
        {
            RandomNumberGenerator.Fill(bytes);
            return Convert.ToBase64String(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}
