namespace Doka.Scim.Protocol.Resources;

public static partial class ScimResourceInputValidator
{
    private sealed partial class Binder
    {
        internal JsonNode? BindValue(
            ScimSchemaDefinition schema,
            ScimAttributeDefinition attribute,
            JsonElement source,
            string pointer,
            bool protectedValue
        )
        {
            if (source.ValueKind == JsonValueKind.Null)
            {
                if (attribute.Required
                    && !ScimDeviceSchemas.IsExplicitNullMarker(schema, attribute))
                {
                    throw ScimJsonInput.Invalid();
                }

                return null;
            }

            if (ScimDeviceSchemas.IsExplicitNullMarker(schema, attribute))
            {
                throw ScimJsonInput.Invalid();
            }

            if (!attribute.MultiValued)
            {
                return BindElement(schema, attribute, source, pointer, protectedValue, out _);
            }

            if (source.ValueKind != JsonValueKind.Array
                || (source.GetArrayLength() == 0 && attribute.Required))
            {
                throw ScimJsonInput.Invalid();
            }

            var result = new JsonArray();
            var hasPrimary = false;
            foreach (var item in source.EnumerateArray())
            {
                var element = BindElement(
                    schema,
                    attribute,
                    item,
                    Append(pointer, result.Count.ToString(CultureInfo.InvariantCulture)),
                    protectedValue,
                    out var primary);

                if (primary)
                {
                    if (hasPrimary)
                    {
                        throw ScimJsonInput.Invalid();
                    }

                    hasPrimary = true;
                }

                result.Add(element);
            }

            if ((_preserveServerFields && (_hasProtectedValue is null || !HasPrivateListComponent(attribute)))
                || !ScimMultiValueIdentity.HasServerAssignedKey(schema.Id, attribute))
            {
                // WHY: Two spellings of one global number become the same canonical value, so the pairs are
                // compared after the phone numbers were canonicalized.
                ScimMultiValueIdentity.Validate(
                    schema.Id,
                    attribute,
                    _canonicalValues && ScimPhoneNumber.IsPhoneNumbers(schema, attribute)
                        ? JsonSerializer.SerializeToElement(result)
                        : source,
                    _evaluator);
            }

            return result;
        }

        private JsonNode BindElement(
            ScimSchemaDefinition schema,
            ScimAttributeDefinition attribute,
            JsonElement source,
            string pointer,
            bool protectedValue,
            out bool primary
        )
        {
            if (attribute.Type == ScimAttributeType.Complex)
            {
                return BindObject(
                    schema,
                    attribute,
                    source,
                    pointer,
                    false,
                    protectedValue,
                    out primary);
            }

            primary = false;
            if (!ScimPrimitiveValue.IsValidAssignment(schema, attribute, source, pointer))
            {
                throw ScimJsonInput.Invalid();
            }

            if (attribute.Type == ScimAttributeType.Reference
                && _assignedReferences is not null)
            {
                _ = _assignedReferences.GetAssignedKey(source.GetRequiredString(), attribute);
            }

            if (source.ValueKind == JsonValueKind.String
                && source.ValueEquals("")
                && (pointer == "/externalId" || (schema.Id == ScimIdentitySchemas.User.Id && pointer == "/userName")))
            {
                throw ScimJsonInput.Invalid();
            }

            if (_canonicalValues
                && source.ValueKind == JsonValueKind.String
                && ScimIdentityLocale.IsEmailValue(schema, attribute))
            {
                return JsonValue.Create(ScimIdentityLocale.CanonicalEmail(source.GetRequiredString()));
            }

            if (_canonicalValues
                && source.ValueKind == JsonValueKind.String
                && ScimIdentityLocale.IsInstantMessagingValue(schema, attribute)
                && source.GetString() is { } address)
            {
                return JsonValue.Create(ScimIdentityLocale.CanonicalInstantMessaging(address));
            }

            if (_canonicalValues
                && source.ValueKind == JsonValueKind.String
                && source.GetString() is { } text)
            {
                var canonical = attribute.Type == ScimAttributeType.Reference
                    ? ScimValueCanonicalForm.Reference(text)
                    : ScimValueCanonicalForm.Type(attribute, text);

                if (!string.Equals(canonical, text, StringComparison.Ordinal))
                {
                    return JsonValue.Create(canonical);
                }
            }

            if (source.ValueKind == JsonValueKind.String
                && schema.Id == ScimIdentitySchemas.User.Id
                && attribute.Name is ScimAttributeNames.Country
                    or ScimAttributeNames.PreferredLanguage
                    or ScimAttributeNames.Locale
                    or ScimAttributeNames.Timezone)
            {
                return JsonValue.Create(ScimIdentityLocale.Validate(schema, attribute, source.GetRequiredString()));
            }

            return JsonValue.Create(source.Clone())
                ?? throw new InvalidOperationException("A validated primitive value cannot be a JSON null.");
        }

        private static void CheckIgnoredChildren(
            ScimAttributeDefinition attribute,
            JsonElement source
        )
        {
            if (attribute.Type != ScimAttributeType.Complex)
            {
                return;
            }

            if (source.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in source.EnumerateArray())
                {
                    CheckIgnoredObject(attribute, item);
                }
            }
            else
            {
                CheckIgnoredObject(attribute, source);
            }
        }

        private static void CheckIgnoredObject(
            ScimAttributeDefinition parent,
            JsonElement source
        )
        {
            if (source.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in source.EnumerateObject())
            {
                if (parent.TryGetSubAttribute(item.Name, out var child))
                {
                    RegisterOnce(seen, child.Name);
                    CheckIgnoredChildren(child, item.Value);
                }
            }
        }

        private static void RegisterOnce(
            HashSet<string> seen,
            string canonicalName
        )
        {
            if (!seen.Add(canonicalName))
            {
                throw ScimJsonInput.Duplicate();
            }
        }

        private static string Append(
            string pointer,
            string segment
        ) => pointer
            + "/"
            + segment
                .Replace("~", "~0", StringComparison.Ordinal)
                .Replace("/", "~1", StringComparison.Ordinal);
    }
}
