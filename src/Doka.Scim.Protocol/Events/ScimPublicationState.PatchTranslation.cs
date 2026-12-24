namespace Doka.Scim.Protocol.Events;

public sealed partial class ScimPublicationState
{
    private sealed partial class Publication
    {
        /// <summary>Appends the recipient form of one processed operation.</summary>
        /// <returns>False when the operation cannot be disclosed or replayed.</returns>
        private bool TranslateOperation(
            ScimPatchOperation operation,
            JsonArray operations
        )
        {
            if (operation.Assignments.Length == 0)
            {
                return false;
            }

            if (operation.Assignments.Any(RestrictedList))
            {
                return TranslateTypedLists(operation, operations);
            }

            if (operation.Action == ScimPatchAction.RemoveMembersById)
            {
                return TranslateMemberRemoval(operation, operations);
            }

            var paths = new JsonObject();
            var translated = false;
            foreach (var assignment in operation.Assignments)
            {
                if (!TranslateAssignment(operation, assignment, paths, operations, ref translated))
                {
                    return false;
                }
            }

            if (!translated
                && _normalizedRemaining > 0)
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

            if (operation.Assignments.Length > 1)
            {
                operations.Add(
                    new JsonObject
                    {
                        [ScimMessageMembers.Op] = operation
                            .Action
                            .ToString()
                            .ToLowerInvariant(),
                        [ScimMessageMembers.Value] = paths,
                    });
            }

            return true;
        }

        private bool TranslateMemberRemoval(
            ScimPatchOperation operation,
            JsonArray operations
        )
        {
            try
            {
                var converted = ScimPublicationMemberRemoval.Translate(
                    operation,
                    _historical,
                    _change.Type,
                    _recipient,
                    _projection,
                    _allowsPath,
                    ReplayDraft,
                    out _historical);

                if (converted is null)
                {
                    return false;
                }

                // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
                // arrays or spans.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < converted.Count; index++)
                {
                    operations.Add(converted[index]);
                }

                _normalizedRemaining--;
            }
            catch (ScimProtocolException)
            {
                return false;
            }

            return true;
        }

        /// <summary>Appends or collects the recipient form of one assignment.</summary>
        /// <returns>False when the assignment cannot be disclosed or replayed.</returns>
        private bool TranslateAssignment(
            ScimPatchOperation operation,
            ScimPatchAssignment assignment,
            JsonObject paths,
            JsonArray operations,
            ref bool translated
        )
        {
            var target = assignment.Path;
            var field = target.Child ?? target.Parent;
            var local = target.Parent.Name
                + (target.Child is null
                    ? string.Empty
                    : "." + target.Child.Name);

            bool AllowsLocal(
                string path
            ) => AllowsLocalPath(target, path);

            if (!AllowsLocal(local)
                || !_projection.AllowsSchema(target.SchemaId)
                || !_projection.AllowsField(target.SchemaId, target.Parent.Name)
                || !_projection.AllowsField(target.SchemaId, local)
                || !SafeSelector(target, _projection, AllowsLocal)
                || (_recipient.RelatedIds is not null
                    && target.Parent.Name is ScimAttributeNames.Members or ScimAttributeNames.Groups))
            {
                return false;
            }

            if (operation.AgreedElement)
            {
                if (!TryRewriteAgreed(operation, target, operations, out var rewritten))
                {
                    return false;
                }

                if (rewritten)
                {
                    translated = true;

                    return true;
                }
            }

            var removal = operation.Action == ScimPatchAction.Remove;
            var value = removal
                ? assignment.Value
                : WithSuppliedMemberValues(target, assignment.Value);

            if (!removal
                && (!CanDisclose(field)
                    || !CanDisclose(target.Parent)
                    || !SafeValue(value, field, target.SchemaId, local, _projection, AllowsLocal)))
            {
                return false;
            }

            var node = new JsonObject
            {
                [ScimMessageMembers.Op] = operation
                    .Action
                    .ToString()
                    .ToLowerInvariant(),
            };

            if (operation.Assignments.Length == 1)
            {
                node[ScimMessageMembers.Path] = target.Expression;
                if (!removal)
                {
                    node[ScimMessageMembers.Value] = JsonNode.Parse(value.GetRawText());
                }

                operations.Add(node);
            }
            else
            {
                paths[target.Expression] = JsonNode.Parse(value.GetRawText());
            }

            return true;
        }

        private JsonObject? VerifyPatch(
            ScimResourceSnapshot before,
            JsonObject visible,
            JsonArray operations,
            ScimFilterEvaluator evaluator
        )
        {
            var result = new JsonObject
            {
                [ScimAttributeNames.Schemas] = new JsonArray(ScimMessageUris.PatchOp),
                [ScimMessageMembers.Operations] = operations,
            };

            try
            {
                // WHY: The publisher rechecks accepted paths and any locally generated member selectors.
                var parsed = ScimPatchParser.ParseElement(
                    JsonSerializer.SerializeToElement(result),
                    _change.Type,
                    maximumOperations: operations.Count,
                    limits: ReplayLimits());

                var recipientBefore = JsonSerializer.SerializeToElement(Authorized(before.Resource));
                var finalState = ReplayDraft(recipientBefore, parsed);
                ScimResourceInputValidator.ValidateManagerIdentity(finalState, evaluator);
                var replayed = Authorized(finalState);
                replayed.Remove(ScimAttributeNames.Meta);
                visible.Remove(ScimAttributeNames.Meta);
                SupplyAddressMode(replayed, visible, operations);

                return JsonNode.DeepEquals(replayed, visible)
                    ? result
                    : null;
            }
            catch (ScimProtocolException)
            {
                return null;
            }
        }

        private ScimFilterLimits ReplayLimits()
        {
            var generated = new ScimFilterLimits();
            var patch = _state._patch;

            return new ScimFilterLimits(
                Math.Max(generated.MaximumDepth, patch.Max(operation => operation.PathLimits.MaximumDepth)),
                Math.Max(generated.MaximumConditions, patch.Max(operation => operation.PathLimits.MaximumConditions)),
                Math.Max(generated.MaximumUtf8Bytes, patch.Max(operation => operation.PathLimits.MaximumUtf8Bytes)));
        }
    }
}
