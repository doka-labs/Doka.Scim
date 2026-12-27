namespace Doka.Scim.Protocol.Patch;

public static partial class ScimPatchApplicator
{
    internal sealed partial class Draft
    {
        private void ApplyAssignment(
            ScimPatchOperation operation,
            ScimPatchAssignment assignment
        )
        {
            var path = assignment.Path;
            var nestedMethod = BindTarget(path, out var ble, out var pairing);
            var remove = operation.Action is ScimPatchAction.Remove or ScimPatchAction.RemoveMembersById;
            var clear = remove || assignment.Value.ValueKind == JsonValueKind.Null;
            Address(
                operation.Action,
                assignment,
                clear,
                nestedMethod
                    ? ble
                    : null);

            AssertWritable(path.Parent);
            if (path.Child is { } child)
            {
                AssertWritable(child);
            }

            var extension = path.SchemaId != _resource.BaseSchema.Id;
            var container = extension
                ? Root[path.SchemaId] as JsonObject
                : Root;

            var pointer = extension
                ? "/" + ScimJsonPointer.Escape(path.SchemaId)
                : "";

            var parent = path.Parent;
            if (nestedMethod
                && ble is not null
                && pairing is not null)
            {
                container = PairingContainer(assignment, ble, pairing);
                pointer = "/" + ScimJsonPointer.Escape(ble.Id) + "/" + ScimJsonPointer.Escape(pairing.Id);
                if (ScimDeviceSchemas.IsExplicitNullMarker(pairing, parent))
                {
                    if (remove)
                    {
                        throw Mutability();
                    }

                    AssignNullMarker(assignment, container, parent);

                    return;
                }
            }

            if (path is { SelectsChildElements: true, Child: { IsPrivateInput: true } childList }
                && !parent.IsPrivateInput
                && !nestedMethod)
            {
                var parentNode = container?[parent.Name] as JsonObject;
                ApplyPrivateContainer(
                    parentNode,
                    pointer + "/" + ScimJsonPointer.Escape(parent.Name),
                    path,
                    operation.Action,
                    assignment.Value,
                    childList,
                    parent.Mutability == ScimMutability.Immutable);

                return;
            }

            if (parent.IsPrivateInput
                && !nestedMethod
                && (parent is { MultiValued: false, Type: ScimAttributeType.Complex }
                    || (parent.MultiValued && (path.Selector is not null || path.Child is not null))))
            {
                ApplyPrivateContainer(container, pointer, path, operation.Action, assignment.Value);
                return;
            }

            if (container is null)
            {
                if (path.Selector is not null
                    && !remove
                    && !operation.AgreedElement)
                {
                    throw NoTarget();
                }

                if (clear)
                {
                    return;
                }

                container = AddExtension(path.SchemaId);
            }

            if (operation.Action == ScimPatchAction.RemoveMembersById)
            {
                RemoveMembersById(container, parent, operation.MemberIds);
                return;
            }

            ApplyToContainer(operation, assignment, container, pointer, remove, clear);
        }

        private bool BindTarget(
            ScimPatchPath path,
            out ScimSchemaDefinition? ble,
            out ScimSchemaDefinition? pairing
        )
        {
            var nestedMethod = ScimDeviceSchemas.TryGetPairingSchema(_resource, path.SchemaId, out ble, out pairing);

            var known = pairing is not null && nestedMethod
                ? pairing.TryGetAttribute(path.Parent.Name, out var bound)
                : _resource.TryResolveAttribute(path.SchemaId, path.Parent.Name, path.Child?.Name, out bound);

            if (!known
                || !ReferenceEquals(bound, path.Child ?? path.Parent))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidPath,
                    "PATCH targets must belong to the selected resource.");
            }

            return nestedMethod;
        }

        private JsonObject PairingContainer(
            ScimPatchAssignment assignment,
            ScimSchemaDefinition ble,
            ScimSchemaDefinition pairing
        )
        {
            var bluetooth = Root[ble.Id] as JsonObject;
            if (bluetooth?[pairing.Id] is JsonObject existing)
            {
                return existing;
            }

            if (!assignment.DeclaresPairingObject)
            {
                throw NoTarget();
            }

            bluetooth ??= AddExtension(ble.Id);
            var container = new JsonObject();
            bluetooth[pairing.Id] = container;

            return container;
        }

        private static void AssignNullMarker(
            ScimPatchAssignment assignment,
            JsonObject container,
            ScimAttributeDefinition marker
        )
        {
            if (assignment.Value.ValueKind != JsonValueKind.Null)
            {
                throw InvalidValue();
            }

            if (container.ContainsKey(marker.Name))
            {
                return;
            }

            if (!assignment.DeclaresPairingObject)
            {
                throw NoTarget();
            }

            container.Add(marker.Name, null);
        }

        private void RemoveMembersById(
            JsonObject container,
            ScimAttributeDefinition parent,
            ImmutableArray<string> memberIds
        )
        {
            var ids = memberIds.ToHashSet(StringComparer.Ordinal);
            if (container[parent.Name] is not JsonArray members)
            {
                return;
            }

            List<int> positions = [];
            for (var i = 0; i < members.Count; i++)
            {
                if (members[i] is JsonObject member
                    && MemberId(JsonSerializer.SerializeToElement(member)) is { } id
                    && ids.Contains(id))
                {
                    positions.Add(i);
                }
            }

            foreach (var position in positions)
            {
                AddressElement(_resource.BaseSchema.Id, parent, members[position], true);
            }

            RemoveElements(container, parent, members, positions);
        }

        private void ApplyToContainer(
            ScimPatchOperation operation,
            ScimPatchAssignment assignment,
            JsonObject container,
            string pointer,
            bool remove,
            bool clear
        )
        {
            var action = operation.Action;
            var path = assignment.Path;
            var parent = path.Parent;
            var immutableParent = parent.Mutability == ScimMutability.Immutable
                && container[parent.Name] is not null and not JsonArray { Count: 0 };

            if (path.SelectsChildElements)
            {
                if (container[parent.Name] is not JsonObject nested)
                {
                    if (remove)
                    {
                        return;
                    }

                    throw NoTarget();
                }

                ApplyList(
                    nested,
                    path.SelectedList,
                    null,
                    path,
                    action,
                    assignment.Value,
                    pointer + "/" + parent.Name,
                    immutableParent);
            }
            else if (path.Selector is not null
                || (parent.MultiValued && path.Child is not null))
            {
                ApplyList(
                    container,
                    parent,
                    path.Child,
                    path,
                    action,
                    assignment.Value,
                    pointer,
                    agreedElement: operation.AgreedElement);
            }
            else if (path.Child is { } field)
            {
                if (container[parent.Name] is not JsonObject obj)
                {
                    if (clear)
                    {
                        return;
                    }

                    obj = new JsonObject();
                    container[parent.Name] = obj;
                }

                ApplyField(
                    path.SchemaId,
                    obj,
                    field,
                    action,
                    assignment.Value,
                    pointer + "/" + parent.Name,
                    immutableParent);
            }
            else
            {
                ApplyField(path.SchemaId, container, parent, action, assignment.Value, pointer);
            }
        }
    }
}
