namespace Doka.Scim.Protocol.Events;

public sealed partial class ScimPublicationState
{
    /// <summary>
    ///     Gets whether the change altered an element of a typed multi-valued attribute that the recipient can read.
    /// </summary>
    /// <remarks>
    ///     WHY: A recipient granted some type values of the attribute sees no element of another type, so a change of
    ///     such elements alone is no change of the attribute for it.
    /// </remarks>
    internal bool ChangesVisibleElements(
        ScimProvisioningScope recipient,
        ScimResourceTypeDefinition type,
        string schemaId,
        string attribute
    ) => !JsonNode.DeepEquals(
        VisibleList(_before, recipient, type, schemaId, attribute),
        VisibleList(_after, recipient, type, schemaId, attribute));

    private static JsonNode? VisibleList(
        ScimResourceSnapshot? snapshot,
        ScimProvisioningScope recipient,
        ScimResourceTypeDefinition type,
        string schemaId,
        string attribute
    )
    {
        if (snapshot is null
            || JsonObject.Create(snapshot.Resource) is not { } document)
        {
            return null;
        }

        ScimChannelElements.Hide(recipient, type, document);

        return List(document, type, schemaId, attribute)
            ?.DeepClone();
    }

    /// <summary>Reads a multi-valued attribute of a document, with names compared without case.</summary>
    private static JsonNode? List(
        JsonObject document,
        ScimResourceTypeDefinition type,
        string schemaId,
        string attribute
    )
    {
        var container = string.Equals(schemaId, type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase)
            ? document
            : Member(document, schemaId) as JsonObject;

        return Member(container, attribute);
    }

    private static JsonNode? Member(
        JsonObject? container,
        string name
    ) => container?.FirstOrDefault(member => string.Equals(member.Key, name, StringComparison.OrdinalIgnoreCase))
        .Value;

    private sealed partial class Publication
    {
        /// <summary>
        ///     Appends the recipient form of an operation on typed lists the recipient reads only per type value: the
        ///     list as the recipient sees it after the change.
        /// </summary>
        /// <remarks>
        ///     WHY: The operation can carry or select elements of other types, which do not exist for the recipient.
        ///     Replacing the visible list reproduces the recipient's view, and a list whose visible elements did not
        ///     change contributes no operation, as an operation on a hidden field does.
        /// </remarks>
        /// <returns>False when the operation also assigns other fields, which this form cannot carry.</returns>
        private bool TranslateTypedLists(
            ScimPatchOperation operation,
            JsonArray operations
        )
        {
            if (!operation.Assignments.All(RestrictedList))
            {
                return false;
            }

            foreach (var (schemaId, name) in operation
                .Assignments
                .Select(assignment => (assignment.Path.SchemaId, assignment.Path.Parent.Name))
                .Distinct())
            {
                if (!_state.ChangesVisibleElements(_recipient, _change.Type, schemaId, name))
                {
                    continue;
                }

                var path = string.Equals(schemaId, _change.Type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase)
                    ? name
                    : schemaId + ":" + name;

                var list = _state._after is { } after
                    ? List(Authorized(after.Resource), _change.Type, schemaId, name)
                    : null;

                operations.Add(
                    list is null
                        ? new JsonObject
                        {
                            [ScimMessageMembers.Op] = ScimPatchOperations.Remove,
                            [ScimMessageMembers.Path] = path,
                        }
                        : new JsonObject
                        {
                            [ScimMessageMembers.Op] = ScimPatchOperations.Replace,
                            [ScimMessageMembers.Path] = path,
                            [ScimMessageMembers.Value] = list.DeepClone(),
                        });
            }

            if (_normalizedRemaining > 0)
            {
                try
                {
                    _historical = ReplayDraft(_historical, [operation]);
                }
                catch (ScimProtocolException)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Gets whether an assignment targets a typed list the recipient reads only per type value.</summary>
        private bool RestrictedList(
            ScimPatchAssignment assignment
        ) => ScimChannelElements.IsTyped(assignment.Path.Parent)
            && ScimChannelElements.Types(
                _recipient,
                _change.Type,
                assignment.Path.SchemaId,
                assignment.Path.Parent.Name,
                false) is not null;
    }
}
