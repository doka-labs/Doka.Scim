namespace Doka.Scim.Protocol.Resources;

internal static partial class ScimReplacementOwners
{
    private sealed partial class Matching
    {
        private ScimAttributeDefinition? OwnerKey(
            string name
        ) => _list.TryGetSubAttribute(name, out var field)
            && !(_inputOmitsReadOnly && field.Mutability == ScimMutability.ReadOnly)
                ? field
                : null;

        private (object?, object?) Bucket(
            JsonElement item
        ) => (Component(_bucketField, item), Component(_value, item));

        private object? Component(
            ScimAttributeDefinition? field,
            JsonElement item
        )
        {
            if (field is null
                || field.Type == ScimAttributeType.Complex)
            {
                return null;
            }

            var member = item.MemberOrDefault(field.Name);
            if (field.MultiValued)
            {
                return ScimMultiValueIdentity.ComponentKey(field, member, _evaluator);
            }

            return ScimScalarComparison.IsUnassigned(member)
                ? null
                : _evaluator.ListComponentKey(field, member);
        }

        private bool SameOwnerKey(
            JsonElement a,
            JsonElement b
        )
        {
            if ((_type is null || ScimScalarComparison.IsUnassigned(b.MemberOrDefault(_type.Name)))
                && (_value is null || ScimScalarComparison.IsUnassigned(b.MemberOrDefault(_value.Name))))
            {
                return SameKeylessOwner(a, b);
            }

            return SameMember(_type, a, b) && SameMember(_value, a, b);
        }

        private bool SameMember(
            ScimAttributeDefinition? definition,
            JsonElement a,
            JsonElement b
        ) => definition is null
            || _evaluator.SameInputElement(
                definition,
                a.MemberOrDefault(definition.Name),
                b.MemberOrDefault(definition.Name));

        private bool SameKeylessOwner(
            JsonElement a,
            JsonElement b
        )
        {
            if (JsonElement.DeepEquals(a, b))
            {
                return true;
            }

            if (!_inputOmitsReadOnly
                || _protectedFields.All(child
                    => child.Mutability != ScimMutability.ReadOnly
                    || ScimScalarComparison.IsUnassigned(a.MemberOrDefault(child.Name))))
            {
                return false;
            }

            // WHY: The PUT binder has removed server fields. Only a complete, assigned client-visible identity can
            // link keyless occurrences.
            var hasAssignedField = false;
            foreach (var child in _list.SubAttributes)
            {
                if (child.Mutability == ScimMutability.ReadOnly)
                {
                    continue;
                }

                var proposed = b.MemberOrDefault(child.Name);
                if (!ScimReplacement.Equal(child, a.MemberOrDefault(child.Name), proposed, _evaluator))
                {
                    return false;
                }

                hasAssignedField |= !ScimScalarComparison.IsUnassigned(proposed);
            }

            return hasAssignedField;
        }

        private bool Compatible(
            int oldIndex,
            int newIndex
        ) => SameOwnerKey(_old[oldIndex], _next[newIndex]) && MatchScore(_old[oldIndex], _next[newIndex]) >= 0;

        private int MatchScore(
            JsonElement a,
            JsonElement b
        )
        {
            var score = 0;
            foreach (var child in _immutable)
            {
                var proposed = b.MemberOrDefault(child.Name);
                var previous = a.MemberOrDefault(child.Name);
                if (proposed.ValueKind == JsonValueKind.Undefined
                    || ScimScalarComparison.IsUnassigned(previous))
                {
                    continue;
                }

                if (!ScimReplacement.Equal(child, previous, proposed, _evaluator))
                {
                    return -1;
                }

                score++;
            }

            return score;
        }

        private bool SameProtected(
            JsonElement a,
            JsonElement b
        ) => _protectedFields.All(child =>
        {
            var left = a.MemberOrDefault(child.Name);
            var right = b.MemberOrDefault(child.Name);

            return left.ValueKind == JsonValueKind.Undefined || right.ValueKind == JsonValueKind.Undefined
                ? left.ValueKind == right.ValueKind
                : JsonElement.DeepEquals(left, right);
        });
    }
}
