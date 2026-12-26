namespace Doka.Scim.Protocol.Resources;

public static partial class ScimResourceInputValidator
{
    internal static HashSet<string> NewServerValuePaths(
        ScimResourceTypeDefinition type,
        JsonElement before,
        JsonElement after,
        ScimPatchResult? patch,
        ScimFilterEvaluator evaluator
    )
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var scan = new ServerOwnerScan(result, patch, evaluator);
        scan.Scan(type.BaseSchema, before, after, "", true, false);
        foreach (var extension in type.Extensions)
        {
            var id = extension.Schema.Id;
            if (after
                .GetProperty(ScimAttributeNames.Schemas)
                .EnumerateArray()
                .All(item => !item.ValueEquals(id)))
            {
                continue;
            }

            var oldDeclared = before
                .GetProperty(ScimAttributeNames.Schemas)
                .EnumerateArray()
                .Any(item => item.ValueEquals(id));

            before.TryGetProperty(id, out var old);
            after.TryGetProperty(id, out var next);
            scan.Scan(extension.Schema, old, next, "/" + ScimJsonPointer.Escape(id), false, !oldDeclared);
        }

        return result;
    }

    /// <summary>Collects the read-only member paths of owners that a write creates.</summary>
    /// <remarks>
    ///     WHY: A readonly struct: the state only reaches directly called members and no delegate captures it, so it
    ///     stays off the heap as the former local functions did.
    /// </remarks>
    private readonly struct ServerOwnerScan
    {
        private readonly ScimFilterEvaluator _evaluator;
        private readonly ScimPatchResult? _patch;
        private readonly HashSet<string> _result;

        internal ServerOwnerScan(
            HashSet<string> result,
            ScimPatchResult? patch,
            ScimFilterEvaluator evaluator
        )
        {
            _result = result;
            _patch = patch;
            _evaluator = evaluator;
        }

        internal void Scan(
            ScimSchemaDefinition schema,
            JsonElement old,
            JsonElement next,
            string prefix,
            bool root,
            bool newNamespace
        )
        {
            if (!IsCustomSchema(schema))
            {
                return;
            }

            foreach (var field in schema.Attributes)
            {
                if (root && ScimCoreAttributes.Common.TryGet(field.Name, out _))
                {
                    continue;
                }

                var location = prefix + "/" + field.Name;
                if (newNamespace && field.Mutability == ScimMutability.ReadOnly)
                {
                    _result.Add(location);
                }

                if (field.Type != ScimAttributeType.Complex
                    || field.SubAttributes.All(part => part.Mutability != ScimMutability.ReadOnly)
                    || next.ValueKind != JsonValueKind.Object
                    || !next.TryGetProperty(field.Name, out var current))
                {
                    continue;
                }

                JsonElement previous = default;
                if (old.ValueKind == JsonValueKind.Object)
                {
                    old.TryGetProperty(field.Name, out previous);
                }

                ScanOwner(field, location, previous, current);
            }
        }

        private void ScanOwner(
            ScimAttributeDefinition field,
            string location,
            JsonElement previous,
            JsonElement current
        )
        {
            if (!field.MultiValued)
            {
                if (current.ValueKind == JsonValueKind.Object
                    && (previous.ValueKind != JsonValueKind.Object
                        || (_patch is not null && _patch.RetainedOwner(location) is null)))
                {
                    AddChildren(field, location);
                }

                return;
            }

            if (current.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            var retained = RetainedEntries(field, location, previous, current);
            for (var index = 0; index < current.GetArrayLength(); index++)
            {
                if (!retained.Contains(index))
                {
                    AddChildren(field, location + "/" + index.ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        private HashSet<int> RetainedEntries(
            ScimAttributeDefinition field,
            string location,
            JsonElement previous,
            JsonElement current
        )
        {
            HashSet<int> retained = [];
            if (previous.ValueKind != JsonValueKind.Array)
            {
                return retained;
            }

            if (_patch is null)
            {
                var matches = ScimReplacementOwners.Resolve(field, previous, current, _evaluator);
                for (var index = 0; index < matches.Length; index++)
                {
                    if (matches[index].HasValue)
                    {
                        retained.Add(index);
                    }
                }

                return retained;
            }

            for (var index = 0; index < previous.GetArrayLength(); index++)
            {
                var path = location + "/" + index.ToString(CultureInfo.InvariantCulture);
                var surviving = _patch.RetainedOwner(path);
                if (surviving is not null
                    && surviving.StartsWith(location + "/", StringComparison.Ordinal)
                    && ScimJsonInput.TryParseArrayIndex(surviving.AsSpan(location.Length + 1), out var position))
                {
                    retained.Add(position);
                }
            }

            return retained;
        }

        private void AddChildren(
            ScimAttributeDefinition field,
            string owner
        )
        {
            foreach (var child in field.SubAttributes)
            {
                if (child.Mutability == ScimMutability.ReadOnly)
                {
                    _result.Add(owner + "/" + child.Name);
                }
            }
        }
    }
}
