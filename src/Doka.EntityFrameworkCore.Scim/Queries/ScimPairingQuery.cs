namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimPairingQuery
{
    internal static void RequireFieldAccess(
        ScimIdentitySearchRequest request,
        string ble,
        string schema,
        string field
    )
    {
        if (request.CanReadSchema?.Invoke(ble) != true
            || !request.CanReadSchema(schema)
            || !request.CanReadField(schema, field)
            || !request.Scope.CanReadField(schema, field))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The search is outside the authorized field scope.");
        }
    }

    internal static void Authorize(
        ScimIdentitySearchRequest request,
        ScimDeviceCredentialStore? devices,
        string ble,
        string schema,
        string field
    )
    {
        RequireFieldAccess(request, ble, schema, field);
        if (devices?.CanQuery(request, schema, field) != true)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The search is outside the authorized credential scope.");
        }
    }

    internal static Expression Bind(
        ScimIdentitySearchRequest request,
        DbContext db,
        ScimDeviceCredentialStore? devices,
        ScimAttributeFilter atom,
        ParameterExpression row,
        ScimSchemaDefinition ble,
        ScimSchemaDefinition pairing,
        ScimAttributeDefinition field,
        ScimFilterEvaluator validator,
        string collation
    )
    {
        Authorize(request, devices, ble.Id, pairing.Id, field.Name);
        _ = validator.Bind(atom, request.ResourceType);
        string schema = pairing.Id, name = field.Name;
        Expression<Func<ScimSearchRow, bool>> assigned = resource => db
            .Set<ScimDeviceCredentialRecord>()
            .Any(credential => credential.Returnable
                && credential.StorageKey == resource.Resource.StorageKey
                && EF.Functions.Collate(credential.SchemaId, collation) == schema
                && EF.Functions.Collate(credential.Attribute, collation) == name);

        var present = Expression.Invoke(assigned, row);
        if (atom.Operation == ScimFilterOperator.Present)
        {
            return present;
        }

        if (atom.Literal.ValueKind == JsonValueKind.Null)
        {
            return atom.Operation == ScimFilterOperator.Equal
                ? Expression.Not(present)
                : present;
        }

        if (pairing.Id != ScimSchemaUris.PairingPassKey
            || field.Name != ScimAttributeNames.Key)
        {
            throw Unsupported();
        }

        var literal = atom.Literal.GetRawText();
        int number;
        if (atom.Literal.TryGetInt32(out var parsed))
        {
            number = parsed;
        }
        else
        {
            number = literal.StartsWith('-')
                ? int.MinValue
                : int.MaxValue;
        }

        bool? result = atom.Operation switch
        {
            ScimFilterOperator.Equal when number is < 0 or > 999999 => false,
            ScimFilterOperator.NotEqual when number is < 0 or > 999999 => true,
            ScimFilterOperator.GreaterThan when number < 0 => true,
            ScimFilterOperator.GreaterThan when number >= 999999 => false,
            ScimFilterOperator.GreaterThanOrEqual when number <= 0 => true,
            ScimFilterOperator.GreaterThanOrEqual when number > 999999 => false,
            ScimFilterOperator.LessThan when number > 999999 => true,
            ScimFilterOperator.LessThan when number <= 0 => false,
            ScimFilterOperator.LessThanOrEqual when number >= 999999 => true,
            ScimFilterOperator.LessThanOrEqual when number < 0 => false,
            _ => null,
        };

        return result switch { true => present, false => Expression.Constant(false), null => throw Unsupported() };
    }

    // WHY: Pairing values are stored sealed without an index, so RFC 7644 table 9 names the answer: the attribute and
    // comparison combination is not supported.
    // https://www.rfc-editor.org/rfc/rfc7644.html#section-3.12
    internal static ScimProtocolException Unsupported() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidFilter,
        "The provider does not support comparing or sorting by this pairing value.");
}
