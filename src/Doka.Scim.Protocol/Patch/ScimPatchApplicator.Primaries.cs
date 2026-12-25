namespace Doka.Scim.Protocol.Patch;

public static partial class ScimPatchApplicator
{
    internal sealed partial class Draft
    {
        private void PromotePrimary(
            string schemaId,
            ScimAttributeDefinition list,
            JsonArray entries,
            List<JsonObject> selected,
            string listPath
        )
        {
            SetPrimary(list, entries, selected);
            if (selected.Count != 1
                || !list.TryGetSubAttribute(ScimAttributeNames.Primary, out var primary)
                || !IsSeparate(primary))
            {
                return;
            }

            var suffix = "/" + ScimJsonPointer.Escape(primary.Name);
            for (var index = 0; index < entries.Count; index++)
            {
                if (entries[index] is not JsonObject owner
                    || ReferenceEquals(owner, selected[0]))
                {
                    continue;
                }

                var itemPath = listPath + "/" + index.ToString(CultureInfo.InvariantCulture);
                if (!CurrentPrimary(owner, itemPath + suffix))
                {
                    continue;
                }

                if (primary.Mutability is ScimMutability.Immutable or ScimMutability.ReadOnly
                    || list.Mutability == ScimMutability.Immutable)
                {
                    throw Mutability();
                }

                ApplyField(
                    schemaId,
                    owner,
                    primary,
                    ScimPatchAction.Replace,
                    JsonSerializer.SerializeToElement(false),
                    itemPath);
            }
        }

        private bool CurrentPrimary(
            JsonObject owner,
            string pointer
        )
        {
            if (_primaryOverrides is not null
                && _primaryOverrides.TryGetValue(owner, out var requested))
            {
                return requested;
            }

            // WHY: A separate primary is private input nested in a list, which makes the draft track owners.
            var owners = _owners ?? throw new InvalidOperationException("A separate primary requires owner tracking.");

            var original = owners.Original(owner, pointer);
            if (original is null
                || _hasStoredWriteOnlyValue?.Invoke(original) == false)
            {
                return false;
            }

            return _storedPrimary?.Invoke(original)
                ?? throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "The protected primary state is unavailable.");
        }

        internal static void SetPrimary(
            ScimAttributeDefinition list,
            JsonArray entries,
            List<JsonObject> selected
        )
        {
            if (selected.Count > 1)
            {
                throw InvalidValue();
            }

            if (selected.Count == 1
                && list.TryGetSubAttribute(ScimAttributeNames.Primary, out var primary))
            {
                foreach (var entry in entries.OfType<JsonObject>())
                {
                    if (!ReferenceEquals(entry, selected[0])
                        && IsTrue(entry[primary.Name]))
                    {
                        if (primary.Mutability is ScimMutability.Immutable or ScimMutability.ReadOnly)
                        {
                            throw Mutability();
                        }

                        entry[primary.Name] = false;
                    }
                }
            }
        }

        private static bool IsPrimary(
            ScimAttributeDefinition field
        ) => field.Type == ScimAttributeType.Boolean
            && field.Name.Equals(ScimAttributeNames.Primary, StringComparison.OrdinalIgnoreCase);

        private static bool IsTrue(
            JsonNode? node
        ) => node is JsonValue value && value.TryGetValue<bool>(out var result) && result;
    }
}
