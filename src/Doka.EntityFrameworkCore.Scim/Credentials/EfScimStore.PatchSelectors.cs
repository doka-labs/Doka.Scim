namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private void AuthorizePatchSelectors(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ImmutableArray<ScimPatchOperation> operations,
        ScimCreateSession session
    )
    {
        HashSet<(string Schema, string Path)>? protectedFields = null;

        bool Check(
            string schema,
            string path
        )
        {
            var allowed = CanComparePatchSelector(scope, type, id, schema, path, out var sensitive);
            if (allowed && sensitive)
            {
                (protectedFields ??= []).Add((schema, path));
            }

            return allowed;
        }

        // WHY: The immutable array is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < operations.Length; index++)
        {
            var operation = operations[index];
            foreach (var assignment in operation.Assignments)
            {
                ScimPatchSelectorAuthorization.Validate(Check, assignment.Path);
            }
        }

        if (protectedFields is not null)
        {
            session.BeforeCommit += () =>
            {
                foreach (var (schema, path) in protectedFields)
                {
                    if (!CanComparePatchSelector(scope, type, id, schema, path, out _))
                    {
                        throw new ScimProtocolException(
                            ScimHttpStatusCodes.Forbidden,
                            null,
                            "Attribute access denied.");
                    }
                }
            };
        }
    }

    private bool CanComparePatchSelector(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        string schema,
        string path,
        out bool sensitive
    )
    {
        sensitive = false;
        if (!scope.CanReadField(schema, path))
        {
            return false;
        }

        var separator = path.IndexOf('.', StringComparison.Ordinal);
        var root = separator < 0
            ? path
            : path[..separator];

        if (!type.TryResolveAttribute(schema, root, null, out var parent))
        {
            if (!ScimDeviceSchemas.TryGetPairingSchema(type, schema, out _, out var pairing)
                || !pairing.TryGetAttribute(root, out parent))
            {
                return false;
            }
        }

        var field = parent;
        if (separator >= 0
            && !parent.TryGetSubAttribute(path[(separator + 1)..], out field))
        {
            return false;
        }

        sensitive = parent.RequiresProtectedStorage || field.RequiresProtectedStorage;
        if (!sensitive)
        {
            return true;
        }

        if (parent.Returned == ScimReturned.Never
            || parent.Mutability == ScimMutability.WriteOnly
            || field.Returned == ScimReturned.Never
            || field.Mutability == ScimMutability.WriteOnly)
        {
            return _protectedPatchSelectors?.CanCompare(scope, type, id, schema, path) == true;
        }

        return _devices.CanReadProtectedSelector(scope, type, id, schema, path);
    }
}
