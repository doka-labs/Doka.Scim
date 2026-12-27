namespace Doka.Scim.Protocol.Patch;

public static partial class ScimPatchApplicator
{
    internal sealed partial class Draft
    {
        /// <summary>Gets the fields the applied operations sent.</summary>
        private ScimPatchTargets Sent { get; } = new();

        /// <summary>Gets the fields from which the applied operations removed a value.</summary>
        private ScimPatchTargets Removed { get; } = new();

        /// <summary>Records the fields an assignment names without a look at the selected elements.</summary>
        private void Address(
            ScimPatchAction action,
            ScimPatchAssignment assignment,
            bool clear,
            ScimSchemaDefinition? enclosing
        )
        {
            var path = assignment.Path;
            var parent = path.Parent;
            var targets = clear
                ? Removed
                : Sent;

            if (enclosing is not null)
            {
                // WHY: A pairing method is one member of the Bluetooth extension, and the channel fields name it so.
                targets.Add(enclosing.Id, path.SchemaId);
            }
            else if (path.SelectsChildElements
                || path is { Child: not null, Parent.MultiValued: false })
            {
                targets.Add(path.SchemaId, parent.Name + "." + path.Child?.Name);
            }
            else if (path.Selector is not null
                || action == ScimPatchAction.RemoveMembersById)
            {
                // WHY: Only the list the operation finds tells which elements these are; see AddressElement.
            }
            else if (!clear
                && path.Child is null
                && action == ScimPatchAction.Add
                && ScimChannelElements.IsTyped(parent))
            {
                if (assignment.Value.ValueKind != JsonValueKind.Array)
                {
                    targets.AddElement(path.SchemaId, parent, assignment.Value);

                    return;
                }

                foreach (var element in assignment.Value.EnumerateArray())
                {
                    targets.AddElement(path.SchemaId, parent, element);
                }
            }
            else if (!clear
                && path.Child is null
                && parent is { Type: ScimAttributeType.Complex, MultiValued: false }
                && assignment.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var member in assignment.Value.EnumerateObject())
                {
                    if (parent.TryGetSubAttribute(member.Name, out var child))
                    {
                        targets.Add(path.SchemaId, parent.Name + "." + child.Name);
                    }
                }
            }
            else
            {
                targets.Add(path.SchemaId, parent.Name);
            }
        }

        /// <summary>Records the type value an element of a list has right now.</summary>
        private void AddressElement(
            string schemaId,
            ScimAttributeDefinition list,
            JsonNode? element,
            bool removed
        ) => (removed
            ? Removed
            : Sent).AddElement(schemaId, list, JsonSerializer.SerializeToElement(element));
    }
}
