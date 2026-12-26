namespace Doka.Scim.Protocol.Events;

public sealed partial class ScimPublicationState
{
    /// <summary>Builds and replays one recipient's Full payload for the processed method.</summary>
    /// <remarks>
    ///     WHY: A class: the replay callback reaches the member-removal translator as a delegate and lambdas capture
    ///     the recipient state, so that state lived on the heap before it became a type of its own.
    /// </remarks>
    private sealed partial class Publication
    {
        private readonly Func<string, bool> _allowsPath;
        private readonly ScimPublicationChange _change;
        private readonly ScimResourceProjection _projection;
        private readonly ScimProvisioningScope _recipient;
        private readonly ScimPublicationState _state;
        private JsonElement _historical;
        private int _normalizedRemaining;

        internal Publication(
            ScimPublicationState state,
            ScimPublicationChange change,
            ScimProvisioningScope recipient,
            ScimResourceProjection projection,
            Func<string, bool> allowsPath
        )
        {
            _state = state;
            _change = change;
            _recipient = recipient;
            _projection = projection;
            _allowsPath = allowsPath;
        }

        private ScimFilterEvaluator Evaluator => field ??= new ScimFilterEvaluator(
            serviceBase: _recipient.ServiceBase,
            referenceTypes: _recipient.MembershipTypes,
            textOrder: _state._textOrder);

        internal JsonObject Authorized(
            JsonElement resource
        )
        {
            var document = ScimMembershipTarget.ReadDocument(resource, _change.Type, _recipient);
            var view = _projection.Apply(JsonSerializer.SerializeToElement(document));
            ScimChannelElements.Hide(_recipient, _change.Type, view);
            if (view[ScimAttributeNames.Meta] is JsonObject meta)
            {
                meta.Remove(ScimAttributeNames.Version);
            }

            return view;
        }

        internal JsonObject? Put(
            JsonObject visible
        )
        {
            if (_state._protectedChanges.Count > 0
                || !_change.ChangedPaths.All(DisclosesChangedPath))
            {
                return null;
            }

            var before = _state._before;
            if (before is null
                || !Identifies(before.Resource, _change.Id))
            {
                return null;
            }

            var expected = visible
                .DeepClone()
                .AsObject();

            expected.Remove(ScimAttributeNames.Meta);
            RemoveServerFields(visible);

            return ReplaysReplacement(before, visible, expected)
                ? visible
                : null;
        }

        internal JsonObject? Patch(
            ScimResourceSnapshot before,
            JsonObject visible
        )
        {
            _normalizedRemaining = _state._patch.Count(operation
                => operation.Action == ScimPatchAction.RemoveMembersById || operation.AgreedElement);

            _historical = before.Resource;
            _visible = visible;

            // WHY: The evaluator is bound before translation so that an invalid recipient type set fails before any
            // operation is inspected.
            var evaluator = Evaluator;
            var operations = new JsonArray();
            foreach (var operation in _state._patch)
            {
                if (!TranslateOperation(operation, operations))
                {
                    return null;
                }
            }

            if (operations.Count == 0)
            {
                return null;
            }

            return VerifyPatch(before, visible, operations, evaluator);
        }

        private bool DisclosesChangedPath(
            string path
        ) => _allowsPath(path)
            && ScimFilterParser.TryParsePath(path, out var bound)
            && _change.Type.TryResolveAttribute(bound.Schema, bound.Attribute, bound.SubAttribute, out var field)
            && CanDisclose(field)
            && _projection.AllowsField(
                bound.Schema ?? _change.Type.BaseSchema.Id,
                bound.Attribute
                + (bound.SubAttribute is null
                    ? string.Empty
                    : "." + bound.SubAttribute));

        private void RemoveServerFields(
            JsonObject visible
        )
        {
            visible.Remove(ScimAttributeNames.Id);
            visible.Remove(ScimAttributeNames.Meta);
            foreach (var field in _change.Type.BaseSchema.Attributes.Where(field
                => field.Mutability == ScimMutability.ReadOnly))
            {
                visible.Remove(field.Name);
            }

            foreach (var extension in _change.Type.Extensions)
            {
                if (visible[extension.Schema.Id] is not JsonObject fields)
                {
                    continue;
                }

                foreach (var field in extension.Schema.Attributes.Where(field
                    => field.Mutability == ScimMutability.ReadOnly))
                {
                    fields.Remove(field.Name);
                }
            }
        }

        private bool ReplaysReplacement(
            ScimResourceSnapshot before,
            JsonObject visible,
            JsonObject expected
        )
        {
            try
            {
                var input = ScimResourceInputValidator.Parse(
                    JsonSerializer.SerializeToUtf8Bytes(visible),
                    _change.Type);

                var recipientBefore = JsonSerializer.SerializeToElement(Authorized(before.Resource));
                var replacement = ScimReplacement.Apply(
                    recipientBefore,
                    _change.Type,
                    input,
                    Evaluator,
                    member => ScimMembershipTarget.GetId(_recipient, member));

                var replayed = Authorized(replacement.WritableAttributes);
                replayed.Remove(ScimAttributeNames.Meta);
                if (expected[ScimAttributeNames.Id] is { } id)
                {
                    replayed[ScimAttributeNames.Id] = id.DeepClone();
                }

                return JsonNode.DeepEquals(replayed, expected);
            }
            catch (ScimProtocolException error) when (IsReplayRefusal(error))
            {
                return false;
            }
        }

        /// <summary>Replays an operation on the state before it and moves that state behind the operation.</summary>
        /// <returns>False when the recipient cannot replay the operation.</returns>
        private bool TryAdvanceHistory(
            ScimPatchOperation operation
        )
        {
            if (!TryReplayHistory(operation, out var after))
            {
                return false;
            }

            _historical = after;

            return true;
        }

        /// <summary>Replays an operation on the state before it, as the recipient would.</summary>
        /// <returns>False when the recipient cannot replay the operation.</returns>
        private bool TryReplayHistory(
            ScimPatchOperation operation,
            out JsonElement after
        )
        {
            try
            {
                after = ReplayDraft(_historical, [operation]);

                return true;
            }
            catch (ScimProtocolException error) when (IsReplayRefusal(error))
            {
                after = default;

                return false;
            }
        }

        private JsonElement ReplayDraft(
            JsonElement current,
            ImmutableArray<ScimPatchOperation> operations
        ) => ScimPatchApplicator.ApplyDraft(
                current,
                _change.Type,
                operations,
                Evaluator,
                pointer => _state._protectedChanges.Contains(pointer.TrimStart('/'), StringComparer.Ordinal),
                member => ScimMembershipTarget.GetId(_recipient, member),
                canWritePrivateField: null)
            .Resource;

        private bool AllowsLocalPath(
            ScimPatchPath target,
            string path
        ) => _allowsPath(
            target.SchemaId == _change.Type.BaseSchema.Id
                ? path
                : target.SchemaId + ":" + path);
    }
}
