namespace Doka.Scim.Protocol.Provisioning;

internal static class ScimSubmittedFields
{
    internal static void CheckPatch(
        ScimProvisioningScope scope,
        ImmutableArray<ScimPatchOperation> operations,
        HashSet<string>? supplied = null,
        bool changePassword = true
    )
    {
        foreach (var operation in operations)
        {
            ScimPatchSelectorAuthorization.Validate(scope, operation);
            foreach (var assignment in operation.Assignments)
            {
                var path = assignment.Path;
                var field = path.Child ?? path.Parent;
                var name = path.Child is null
                    ? path.Parent.Name
                    : path.Parent.Name + "." + path.Child.Name;

                if (path.Child is not null)
                {
                    DemandSubmitted(scope, path.SchemaId, path.Parent, path.Parent.Name);
                }

                Visit(
                    scope,
                    path.SchemaId,
                    field,
                    name,
                    assignment.Value,
                    supplied,
                    changePassword);
            }
        }
    }

    internal static void Visit(
        ScimProvisioningScope scope,
        string schema,
        ScimAttributeDefinition field,
        string path,
        JsonElement value,
        HashSet<string>? supplied,
        bool changePassword
    )
    {
        DemandSubmitted(scope, schema, field, path);
        if (!changePassword
            && schema == ScimIdentitySchemas.User.Id
            && path == ScimAttributeNames.Password)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.NotImplemented,
                null,
                "Password assignment is disabled.");
        }

        if (field.Type != ScimAttributeType.Complex
            || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            supplied?.Add(schema + ":" + path);
            return;
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in value.EnumerateArray())
            {
                VisitChildren(element);
            }
        }
        else
        {
            VisitChildren(value);
        }

        void VisitChildren(
            JsonElement element
        )
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var property in element.EnumerateObject())
            {
                if (field.TryGetSubAttribute(property.Name, out var child)
                    && child.Mutability != ScimMutability.ReadOnly)
                {
                    Visit(
                        scope,
                        schema,
                        child,
                        path + "." + child.Name,
                        property.Value,
                        supplied,
                        changePassword);
                }
            }
        }
    }

    /// <summary>
    ///     Refuses a submitted field the caller can neither write nor, for a value the resource shows, read.
    /// </summary>
    /// <remarks>
    ///     WHY: A field the caller may only read accepts the value it already has. Whether the value differs is
    ///     known only against the stored resource, so the change check of the write decides it. A value the
    ///     resource never shows, the schemas list and the Bluetooth pairing method objects are not compared there
    ///     and still need the write grant here.
    /// </remarks>
    private static void DemandSubmitted(
        ScimProvisioningScope scope,
        string schema,
        ScimAttributeDefinition field,
        string path
    )
    {
        if (field is { Returned: not ScimReturned.Never, RequiresProtectedStorage: false }
            && field.Mutability != ScimMutability.WriteOnly
            && path != ScimAttributeNames.Schemas
            && !ScimDeviceSchemas.BlePairingMethods.Any(method => method.Id == schema)
            && scope.CanReadField(schema, path))
        {
            return;
        }

        Demand(scope, schema, path);
    }

    internal static void Demand(
        ScimProvisioningScope scope,
        string schema,
        string path
    )
    {
        if (!scope.CanWriteField(schema, path))
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.Forbidden, null, "Attribute access denied.");
        }
    }
}
