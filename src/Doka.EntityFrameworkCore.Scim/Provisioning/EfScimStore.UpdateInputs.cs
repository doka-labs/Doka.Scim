namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private static (ScimResourceInput Input, ImmutableArray<ScimWriteOnlyInput> Credentials, ScimPatchResult? Patch)
        ApplyReplacement(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimResourceInput input,
            ScimResourceSnapshot current,
            HashSet<string> assigned,
            ScimFilterEvaluator evaluator,
            List<string> appliedRules
        )
    {
        appliedRules.Clear();
        var body = ScimReplacement.BuildDraft(
            current.Resource,
            type,
            input,
            evaluator,
            member => ScimMembershipReference.MemberId(scope, member),
            scope.PutPolicy,
            appliedRules,
            scope.CanWriteField);

        var credentials = body.GetWriteOnlyValues();
        _ = ScimResourceInputValidator.BindRedactedState(
            body.WritableAttributes,
            type,
            path => assigned.Contains(path) || credentials.Any(item => item.Path == path),
            evaluator,
            preserveServerFields: false);

        return (body, credentials, null);
    }

    private async
        ValueTask<(ScimResourceInput Input, ImmutableArray<ScimWriteOnlyInput> Credentials, ScimPatchResult? Patch)>
        ApplyPatchAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ImmutableArray<ScimPatchOperation> operations,
            ScimResourceSnapshot current,
            ScimResourceRecord owner,
            HashSet<string> assigned,
            Dictionary<string, JsonElement> storedPrivate,
            ScimFilterEvaluator evaluator,
            Dictionary<string, ScimResourceRecord>? membershipTargets,
            CancellationToken cancellationToken
        )
    {
        bool? ReadStoredPrimary(
            string path
        ) => storedPrivate.TryGetValue(path, out var value)
            && value.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? value.GetBoolean()
                : null;

        JsonElement? ReadStoredValue(
            string path
        ) => storedPrivate.TryGetValue(path, out var value)
            ? value
            : null;

        bool CanCompare(
            string schema,
            string path
        ) => CanComparePatchSelector(scope, type, owner.Id, schema, path, out _);

        var draft = ScimPatchApplicator.Begin(
            current.Resource,
            type,
            operations,
            evaluator,
            assigned.Contains,
            member => ScimMembershipReference.MemberId(scope, member),
            scope.CanWriteField,
            ReadStoredPrimary,
            ReadStoredValue,
            CanCompare);

        var state = current.Resource;
        for (var index = 0; index < operations.Length; index++)
        {
            var operation = operations[index];
            state = draft.ApplyOperation(operation);

            // WHY: A later operation can erase an invalid reference before the final membership write checks it.
            if (index + 1 < operations.Length
                && membershipTargets is not null
                && operation.Action is ScimPatchAction.Add or ScimPatchAction.Replace
                && operation.Assignments.Any(assignment
                    => assignment.Path.SchemaId == type.BaseSchema.Id
                    && assignment.Path.Parent.Name == ScimAttributeNames.Members))
            {
                var desired = ScimMembershipReference.Parse(scope, owner, state);
                await ScimMembershipRepository
                    .ValidateTargetsAsync(
                        _context,
                        scope,
                        owner,
                        type,
                        desired,
                        membershipTargets,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        var patch = draft.Finish(current.Resource, state);
        var retained = assigned
            .Select(patch.GetRetainedPath)
            .OfType<string>()
            .ToArray();

        assigned.Clear();
        assigned.UnionWith(retained);
        var changes = patch.GetWriteOnlyValues();
        foreach (var item in changes)
        {
            if (item.GetValue()
                    .ValueKind
                == JsonValueKind.Null)
            {
                assigned.Remove(item.Path);
            }
            else
            {
                assigned.Add(item.Path);
            }
        }

        return (
            ScimResourceInputValidator.BindRedactedState(
                patch.Resource,
                type,
                assigned.Contains,
                evaluator,
                preserveServerFields: true,
                canonicalValues: scope.EntraConnectionId is null), changes, patch);
    }

    private ScimFilterEvaluator ReferenceEvaluator(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    ) => new(
        _names,
        scope.ServiceBase,
        ScimTypedScalarPredicate.ReferenceTypes(type, scope.EffectiveReferenceTypes),
        ScimTextOrderOptions.Of(_context));

    private static (ImmutableArray<ScimWriteOnlyInput> Builtin, ImmutableArray<ScimWriteOnlyInput> Custom) SplitInputs(
        ScimResourceTypeDefinition type,
        ImmutableArray<ScimWriteOnlyInput> inputs
    )
    {
        if (inputs.IsEmpty)
        {
            return ([], []);
        }

        var builtin = ImmutableArray.CreateBuilder<ScimWriteOnlyInput>();
        var custom = ImmutableArray.CreateBuilder<ScimWriteOnlyInput>();
        foreach (var item in inputs)
        {
            (ScimCustomCredentialStore.IsCustom(type, item.Path)
                ? custom
                : builtin).Add(item);
        }

        return (builtin.ToImmutable(), custom.ToImmutable());
    }
}
