namespace Doka.Scim.Protocol.Resources;

public static partial class ScimResourceInputValidator
{
    /// <summary>Checks one resource state for missing required values and invalid server values.</summary>
    /// <remarks>
    ///     WHY: A readonly struct: the state only reaches directly called members and no delegate captures it, so it
    ///     stays off the heap as the former local function did.
    /// </remarks>
    private readonly struct ServerValueInspection
    {
        private readonly Binder? _binder;
        private readonly ScimFilterEvaluator? _evaluator;
        private readonly Func<string, bool> _hasProtectedValue;

        internal ServerValueInspection(
            Binder? binder,
            ScimFilterEvaluator? evaluator,
            Func<string, bool> hasProtectedValue
        )
        {
            _binder = binder;
            _evaluator = evaluator;
            _hasProtectedValue = hasProtectedValue;
        }

        internal bool Missing(
            ScimSchemaDefinition schema,
            ImmutableArray<ScimAttributeDefinition> fields,
            JsonElement owner,
            string prefix,
            bool root
        )
        {
            foreach (var field in fields)
            {
                if (root && ScimCoreAttributes.Common.TryGet(field.Name, out _))
                {
                    continue;
                }

                var pointer = prefix + "/" + field.Name;
                JsonElement value = default;
                if (owner.ValueKind == JsonValueKind.Object)
                {
                    owner.TryGetProperty(field.Name, out value);
                }

                if (ScimScalarComparison.IsUnassigned(value))
                {
                    if (field.Required
                        && (_evaluator is not null || field.Mutability == ScimMutability.ReadOnly)
                        && !(field.RequiresProtectedStorage && _hasProtectedValue(pointer)))
                    {
                        return true;
                    }

                    continue;
                }

                CheckAssigned(schema, field, value, pointer);
                if (field.Type == ScimAttributeType.Complex
                    && NestedMissing(schema, field, value, pointer))
                {
                    return true;
                }
            }

            return false;
        }

        private void CheckAssigned(
            ScimSchemaDefinition schema,
            ScimAttributeDefinition field,
            JsonElement value,
            string pointer
        )
        {
            if (_evaluator is not null
                && field is { MultiValued: true, Type: ScimAttributeType.Complex }
                && !HasPrivateListComponent(field))
            {
                ValidateAssignedList(schema.Id, field, value, _evaluator);
            }

            if (_binder is null
                || field.Mutability != ScimMutability.ReadOnly)
            {
                return;
            }

            try
            {
                _ = _binder.BindValue(schema, field, value, pointer, true);
            }
            catch (ScimProtocolException)
            {
                throw InvalidServerValues();
            }
        }

        private bool NestedMissing(
            ScimSchemaDefinition schema,
            ScimAttributeDefinition field,
            JsonElement value,
            string pointer
        )
        {
            if (!field.MultiValued)
            {
                return Missing(schema, field.SubAttributes, value, pointer, false);
            }

            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                if (Missing(
                    schema,
                    field.SubAttributes,
                    item,
                    pointer + "/" + index++.ToString(CultureInfo.InvariantCulture),
                    false))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
