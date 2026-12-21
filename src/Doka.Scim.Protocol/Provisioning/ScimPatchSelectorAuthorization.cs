namespace Doka.Scim.Protocol.Provisioning;

internal static class ScimPatchSelectorAuthorization
{
    internal static void Validate(
        ScimProvisioningScope scope,
        ScimPatchOperation operation
    )
    {
        foreach (var assignment in operation.Assignments)
        {
            Validate(scope.CanReadField, assignment.Path);
            if (operation.Action == ScimPatchAction.RemoveMembersById)
            {
                RequireRead(scope.CanReadField, assignment.Path.SchemaId, assignment.Path.Parent.Name);
                RequireRead(scope.CanReadField, assignment.Path.SchemaId, assignment.Path.Parent.Name + ".value");
            }
        }
    }

    internal static void Validate(
        Func<string, string, bool> canRead,
        ScimPatchPath path
    )
    {
        if (path.Selector is not { } selector)
        {
            return;
        }

        if (path.SelectsChildElements)
        {
            RequireRead(canRead, path.SchemaId, path.Parent.Name);
            var child = path.SelectedList;
            CheckSelector(canRead, path.SchemaId, child, path.Parent.Name + "." + child.Name, selector);
        }
        else
        {
            CheckSelector(canRead, path.SchemaId, path.Parent, path.Parent.Name, selector);
        }
    }

    private static void CheckSelector(
        Func<string, string, bool> canRead,
        string schema,
        ScimAttributeDefinition field,
        string path,
        ScimFilter filter
    )
    {
        var pending = new Stack<(ScimAttributeDefinition Field, string Path, ScimFilter Filter)>();
        pending.Push((field, path, filter));
        while (pending.TryPop(out var item))
        {
            RequireRead(canRead, schema, item.Path);
            switch (item.Filter)
            {
                case ScimLogicalFilter logical:
                    pending.Push((item.Field, item.Path, logical.Left));
                    pending.Push((item.Field, item.Path, logical.Right));
                    break;
                case ScimNegatedFilter negated:
                    pending.Push((item.Field, item.Path, negated.Operand));
                    break;
                case ScimAttributeFilter atom:
                    Resolve(atom.Path);
                    break;
                case ScimValuePathFilter nested:
                    var resolved = Resolve(nested.Path);
                    pending.Push((resolved.Field, resolved.Path, nested.Predicate));
                    break;
                default:
                    throw Denied();
            }

            (ScimAttributeDefinition Field, string Path) Resolve(
                ScimFilterPath selected
            )
            {
                var target = ScimFilterBinder.ResolveSelectorField(selected, item.Field, schema, out var parent);
                if (parent is null)
                {
                    return (target, item.Path);
                }

                var next = item.Path;
                if (selected.SubAttribute is not null)
                {
                    next += "." + parent.Name;
                    RequireRead(canRead, schema, next);
                }

                next += "." + target.Name;
                RequireRead(canRead, schema, next);

                return (target, next);
            }
        }
    }

    private static void RequireRead(
        Func<string, string, bool> canRead,
        string schema,
        string path
    )
    {
        if (!canRead(schema, path))
        {
            throw Denied();
        }
    }

    private static ScimProtocolException Denied() => new(
        ScimHttpStatusCodes.Forbidden,
        null,
        "Attribute access denied.");
}
