namespace Doka.Scim.Protocol.Events;

public sealed partial class ScimPublicationState
{
    private sealed partial class Publication
    {
        /// <summary>
        ///     Appends the recipient form of an operation on the element of a member agreement when the operation
        ///     created or removed the whole element.
        /// </summary>
        /// <remarks>
        ///     WHY: Such an operation creates a missing element and removes one that keeps only its identifying
        ///     values. A recipient applies RFC 7644 PATCH, which has neither, so it receives the add or the remove of
        ///     the whole element. An operation that changed an existing element keeps its ordinary form.
        /// </remarks>
        /// <returns>False when the operation cannot be replayed.</returns>
        private bool TryRewriteAgreed(
            ScimPatchOperation operation,
            ScimPatchPath target,
            JsonArray operations,
            out bool rewritten
        )
        {
            rewritten = false;
            if (!TryReplayHistory(operation, out var after))
            {
                return false;
            }

            var created = AgreedList(after, target);
            var count = AgreedList(_historical, target)
                .Length;

            if (created.Length == count)
            {
                return true;
            }

            var parent = target.SchemaId == _change.Type.BaseSchema.Id
                ? target.Parent.Name
                : target.SchemaId + ":" + target.Parent.Name;

            JsonObject node;
            if (created.Length > count)
            {
                // WHY: The element holds only the identifying values and the receiving sub-attribute, which the
                // translation released before; the replay already leaves out values that are never returned.
                node = new JsonObject
                {
                    [ScimMessageMembers.Op] = ScimPatchOperations.Add,
                    [ScimMessageMembers.Path] = parent,
                    [ScimMessageMembers.Value] = new JsonArray(
                        JsonNode.Parse(
                            created[^1]
                                .GetRawText())),
                };
            }
            else
            {
                node = new JsonObject
                {
                    [ScimMessageMembers.Op] = ScimPatchOperations.Remove,
                    [ScimMessageMembers.Path] = target.Expression[..(target.Expression.LastIndexOf(']') + 1)],
                };
            }

            operations.Add(node);
            _historical = after;
            _normalizedRemaining--;
            rewritten = true;

            return true;
        }

        private JsonElement[] AgreedList(
            JsonElement resource,
            ScimPatchPath target
        )
        {
            var container = resource;
            if (target.SchemaId != _change.Type.BaseSchema.Id
                && !container.TryGetProperty(target.SchemaId, out container))
            {
                return [];
            }

            return container.ValueKind == JsonValueKind.Object
                && container.TryGetProperty(target.Parent.Name, out var list)
                && list.ValueKind == JsonValueKind.Array
                    ? list
                        .EnumerateArray()

                        // WHY: The fluent chain stays an explicit materialization instead of a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray()
                    : [];
        }
    }
}
