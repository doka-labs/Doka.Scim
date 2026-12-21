namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Collects the private attribute values of one resource write: the retained stored values, the authorized
///     submitted and generated assignments, and the paths whose values changed.
/// </summary>
internal sealed class ScimPrivateStage
{
    private readonly JsonElement _before;
    private readonly JsonElement _desired;
    private readonly ScimPatchResult? _patch;
    private readonly ScimProvisioningScope _scope;
    private readonly ScimResourceTypeDefinition _type;
    private ScimFilterEvaluator? _evaluator;

    internal ScimPrivateStage(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonElement before,
        JsonElement desired,
        ScimPatchResult? patch
    )
    {
        _scope = scope;
        _type = type;
        _before = before;
        _desired = desired;
        _patch = patch;
    }

    internal HashSet<string> Changed { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, JsonElement> Values { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, JsonElement> PriorOwners { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, int?[]> RetainedOwners { get; } = new(StringComparer.Ordinal);

    internal ScimFilterEvaluator Comparison() => _evaluator ??= new ScimFilterEvaluator(
        null,
        _scope.ServiceBase,
        ScimTypedScalarPredicate.ReferenceTypes(_type, _scope.EffectiveReferenceTypes));

    /// <summary>Keeps each stored value whose rebound owner remains, and authorizes the removal of every other
    /// one.</summary>
    internal void RetainStored(
        Dictionary<string, JsonElement> stored,
        ImmutableArray<ScimWriteOnlyInput> inputs
    )
    {
        ScimPrivateReplacementOwners? owners = null;
        foreach (var (oldPath, value) in stored)
        {
            var field = ScimPrivateFieldPath.BindStored(_type, oldPath);
            var path = _patch is null
                ? (owners ??= new ScimPrivateReplacementOwners(_scope, _type)).Rebind(
                    field.Schema,
                    _before,
                    _desired,
                    oldPath)
                : _patch.GetRetainedPath(oldPath);

            var parent = ImmutableParent(field);
            if (_patch is null
                && parent is null
                && !ServerOwned(field)
                && field.Field.Mutability == ScimMutability.ReadWrite
                && !HasInput(inputs, path)
                && _scope.PutPolicy?.PreservesOmittedPrivate(_type, field.Schema.Id, field.AttributePath) != true)
            {
                path = null;
            }

            if (path is not null
                && ScimPrivateFieldPath
                    .BindStored(_type, path)
                    .HasOwner(_desired))
            {
                Values.Add(path, value);
                if (field.Field.Type == ScimAttributeType.Complex
                    && field.Field.SubAttributes.Any(child => child.Mutability == ScimMutability.ReadOnly))
                {
                    PriorOwners.Add(path, value);
                }
            }
            else
            {
                if (!ServerOwned(field))
                {
                    field.Authorize(_scope.CanWriteField, value);
                }

                if (parent is not null)
                {
                    throw Immutable();
                }

                Changed.Add(field.Schema.Id + ":" + field.AttributePath);
            }
        }
    }

    /// <summary>Authorizes and applies one submitted private assignment.</summary>
    internal void Apply(
        ScimWriteOnlyInput assignment
    )
    {
        var field = ScimPrivateFieldPath.Bind(_type, assignment.Path);
        var value = BindAuthorized(assignment, field, out var previous, out var previouslyAssigned);
        ScimProtectedReferences.Validate(_scope, _type, field.Field, value);
        var parent = ImmutableParent(field);
        if (assignment.AppendsElements)
        {
            if (ScimPatchApplicator.AppendPrivateElements(field, previous, value, Comparison()) is not { } appended)
            {
                return;
            }

            value = appended;
        }

        TrackPriorOwners(assignment, field, previous, value);
        if (previouslyAssigned)
        {
            if (field.Field.Mutability == ScimMutability.Immutable
                || parent is not null)
            {
                if (value.ValueKind == JsonValueKind.Null
                    || !ScimReplacement.Equal(field.Field, previous, value, Comparison()))
                {
                    throw Immutable();
                }

                return;
            }

            if (JsonElement.DeepEquals(previous, value)
                || (assignment.AddsValue
                    && !field.Field.MultiValued
                    && field.Field.Type != ScimAttributeType.Complex
                    && Comparison()
                        .AreEqual(field.Field, previous, value)))
            {
                return;
            }
        }

        if (value.ValueKind == JsonValueKind.Null
            || (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 0))
        {
            if (!Values.Remove(assignment.Path))
            {
                return;
            }
        }
        else
        {
            if (!previouslyAssigned
                && parent is not null
                && AssignedParent(_before, _type, field.Schema, parent))
            {
                throw Immutable();
            }

            if (!field.HasOwner(_desired))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidPath,
                    "Invalid private attribute owner.");
            }

            Values[assignment.Path] = value;
        }

        Changed.Add(field.Schema.Id + ":" + field.AttributePath);
    }

    /// <summary>Adds the server-generated private values, which may only fill unassigned server-owned fields.</summary>
    internal void ApplyGenerated(
        ImmutableArray<ScimWriteOnlyInput> generated
    )
    {
        if (generated.IsDefaultOrEmpty)
        {
            return;
        }

        // WHY: The immutable array is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < generated.Length; index++)
        {
            var assignment = generated[index];
            var field = ScimPrivateFieldPath.BindStored(_type, assignment.Path);
            var value = assignment.GetValue();
            if (ScimScalarComparison.IsUnassigned(value))
            {
                continue;
            }

            if (!ServerOwned(field)
                || !field.HasOwner(_desired)
                || !Values.TryAdd(assignment.Path, value))
            {
                throw ScimCustomCredentialStore.Unavailable();
            }

            ScimProtectedReferences.Validate(_scope, _type, field.Field, value);
            Changed.Add(field.Schema.Id + ":" + field.AttributePath);
        }
    }

    private JsonElement BindAuthorized(
        ScimWriteOnlyInput assignment,
        ScimPrivateFieldPath field,
        out JsonElement previous,
        out bool previouslyAssigned
    )
    {
        var value = assignment.MergedPrivateObject
            ? ScimResourceInputValidator.BindMergedPrivateValue(_type, field, assignment.GetValue(), Comparison())
            : ScimResourceInputValidator.BindPrivateValue(_type, field, assignment.GetValue(), Comparison());

        previouslyAssigned = Values.TryGetValue(assignment.Path, out previous);
        if (assignment.MergedPrivateObject)
        {
            field.AuthorizeChanges(_scope.CanWriteField, previous, value, Comparison(), assignment.RetainedListOwners);

            return value;
        }

        field.Authorize(_scope.CanWriteField, value);
        if (previouslyAssigned
            && (_patch is null || (!assignment.AddsValue && value.ValueKind != JsonValueKind.Null))
            && field.Field.Type == ScimAttributeType.Complex
            && field.Field.Mutability != ScimMutability.Immutable)
        {
            if (value.ValueKind is JsonValueKind.Object or JsonValueKind.Array
                && field.Field.SubAttributes.Any(child
                    => child.Mutability is ScimMutability.Immutable or ScimMutability.ReadOnly))
            {
                var replacement = value.Deserialize<JsonNode>();
                ScimReplacement.MergeComplexField(
                    field.Schema.Id,
                    field.Field,
                    previous,
                    replacement,
                    Comparison(),
                    member => ScimMembershipReference.MemberId(_scope, member));

                value = JsonSerializer.SerializeToElement(replacement);
            }

            ScimFieldWriteAuthorization.CheckField(
                _scope,
                field.Schema.Id,
                field.Field,
                previous,
                value,
                "",
                null,
                Comparison());
        }
        else if (previouslyAssigned)
        {
            field.Authorize(_scope.CanWriteField, previous);
        }

        return value;
    }

    private void TrackPriorOwners(
        ScimWriteOnlyInput assignment,
        ScimPrivateFieldPath field,
        JsonElement previous,
        JsonElement value
    )
    {
        if (!PriorOwners.ContainsKey(assignment.Path))
        {
            return;
        }

        if (ScimScalarComparison.IsUnassigned(value))
        {
            PriorOwners.Remove(assignment.Path);
            RetainedOwners.Remove(assignment.Path);
        }
        else if (field.Field.MultiValued
            && previous.ValueKind == JsonValueKind.Array
            && value.ValueKind == JsonValueKind.Array)
        {
            var indices = assignment.RetainedListOwners
                ?? ScimReplacementOwners.Resolve(
                    field.Field,
                    previous,
                    value,
                    Comparison(),
                    unmatchedOnAmbiguity: true,
                    inputOmitsReadOnly: true);

            if (RetainedOwners.TryGetValue(assignment.Path, out var earlier))
            {
                indices = indices
                    .Select(position => position is { } original
                        ? earlier[original]
                        : null)

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();
            }

            RetainedOwners[assignment.Path] = indices;
        }
    }

    private static bool ServerOwned(
        ScimPrivateFieldPath field
    )
    {
        if (field.Field.Mutability == ScimMutability.ReadOnly)
        {
            return true;
        }

        var segments = field.AttributePath.Split('.');
        if (!field.Schema.TryGetAttribute(segments[0], out var owner))
        {
            return false;
        }

        foreach (var segment in segments.AsSpan(1))
        {
            if (owner.Mutability == ScimMutability.ReadOnly)
            {
                return true;
            }

            if (!owner.TryGetSubAttribute(segment, out owner))
            {
                return false;
            }
        }

        return false;
    }

    private static bool HasInput(
        ImmutableArray<ScimWriteOnlyInput> inputs,
        string? path
    )
    {
        // WHY: The immutable array is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < inputs.Length; index++)
        {
            var input = inputs[index];
            if (input.Path == path)
            {
                return true;
            }
        }

        return false;
    }

    private static ScimAttributeDefinition? ImmutableParent(
        ScimPrivateFieldPath field
    )
    {
        var separator = field.AttributePath.IndexOf('.', StringComparison.Ordinal);

        return separator >= 0
            && field.Schema.TryGetAttribute(field.AttributePath[..separator], out var parent)
            && parent.Mutability == ScimMutability.Immutable
                ? parent
                : null;
    }

    private static bool AssignedParent(
        JsonElement before,
        ScimResourceTypeDefinition type,
        ScimSchemaDefinition schema,
        ScimAttributeDefinition parent
    )
    {
        if (before.ValueKind != JsonValueKind.Object
            || (schema.Id != type.BaseSchema.Id && !before.TryGetProperty(schema.Id, out before))
            || !before.TryGetProperty(parent.Name, out var old))
        {
            return false;
        }

        return old.ValueKind == JsonValueKind.Object
            || (old.ValueKind == JsonValueKind.Array && old.GetArrayLength() > 0);
    }

    private static ScimProtocolException Immutable() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.Mutability,
        "An assigned immutable value cannot be changed.");
}
