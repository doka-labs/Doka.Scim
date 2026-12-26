namespace Doka.Scim.Protocol.Patch;

public static partial class ScimPatchApplicator
{
    internal sealed partial class Draft
    {
        /// <summary>
        ///     Returns the pairing methods that the device selects now, when the operation writes the selection.
        /// </summary>
        private string[]? SelectionBefore(
            ScimPatchOperation operation
        ) => operation.Assignments.Any(assignment => assignment.Path is
        {
            SchemaId: ScimSchemaUris.Ble,
            Parent.Name: ScimAttributeNames.PairingMethods,
        })
            ? SelectedMethods()
            : null;

        /// <summary>Removes the data of each pairing method that the operation took out of the selection.</summary>
        /// <remarks>
        ///     WHY: RFC 9944 section 7.1.2 makes pairingMethods mutable and nests the data of a method beside it. No
        ///     path addresses that data as a whole, so a client could otherwise not end a method with PATCH. Data
        ///     that the same operation submits stays and is refused as data without a selected method.
        /// </remarks>
        private void EndDeselectedMethods(
            ScimPatchOperation operation,
            string[] before
        )
        {
            if (Root[ScimSchemaUris.Ble] is not JsonObject bluetooth)
            {
                return;
            }

            var submitted = operation
                .Assignments
                .Select(assignment => assignment.Path.SchemaId)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var method in before.Except(SelectedMethods(), StringComparer.Ordinal))
            {
                if (!submitted.Contains(method))
                {
                    bluetooth.Remove(method);
                }
            }
        }

        private string[] SelectedMethods() => Root[ScimSchemaUris.Ble] is JsonObject bluetooth
            && bluetooth[ScimAttributeNames.PairingMethods] is JsonArray methods
                ? methods
                    .OfType<JsonValue>()
                    .Select(method => method.GetValue<string>())
                    .ToArray()
                : [];
    }
}
