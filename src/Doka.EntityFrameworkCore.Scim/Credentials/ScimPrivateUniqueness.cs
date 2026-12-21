namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimPrivateUniqueness
{
    internal static bool ProtectedTree(
        ScimAttributeDefinition field
    ) => field.RequiresProtectedStorage || field.SubAttributes.Any(child => child.RequiresProtectedStorage);

    internal static HashSet<string> Prepare(
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        ScimResourceTypeDefinition type,
        JsonElement ordinary,
        Dictionary<string, JsonElement> privateValues,
        IScimPrivateUniquenessAuthority? authority,
        string? onlySchema = null,
        string? onlyPath = null
    )
    {
        var declarations = UniqueDeclarations(type);
        var claims = new HashSet<string>(StringComparer.Ordinal);
        if (declarations.Length == 0)
        {
            return claims;
        }

        var document = WithPrivateValues(ordinary, privateValues);
        var collector = new ClaimCollector(
            claims,
            authority,
            ScimTypedScalarPredicate.References(scope.ServiceBase, type, scope.EffectiveReferenceTypes),
            resource,
            onlySchema,
            onlyPath);

        foreach (var (schema, field) in declarations)
        {
            var container = schema == type.BaseSchema
                ? document
                : document[schema.Id] as JsonObject;

            if (container?[field.Name] is not { } member)
            {
                continue;
            }

            foreach (var entry in Elements(member))
            {
                if (field.Uniqueness != ScimUniqueness.None)
                {
                    collector.Claim(schema.Id, field, field.Name, entry);
                }

                foreach (var child in field.SubAttributes)
                {
                    if (child.Uniqueness == ScimUniqueness.None
                        || !(field.RequiresProtectedStorage || child.RequiresProtectedStorage)
                        || entry is not JsonObject obj
                        || obj[child.Name] is not { } nested)
                    {
                        continue;
                    }

                    foreach (var element in Elements(nested))
                    {
                        collector.Claim(schema.Id, child, field.Name + "." + child.Name, element);
                    }
                }
            }
        }

        return claims;
    }

    private static (ScimSchemaDefinition Schema, ScimAttributeDefinition Field)[] UniqueDeclarations(
        ScimResourceTypeDefinition type
    ) => type
        .Extensions
        .Select(item => item.Schema)
        .Prepend(type.BaseSchema)
        .SelectMany(schema => schema.Attributes.Select(field => (Schema: schema, Field: field)))
        .Where(item => ProtectedTree(item.Field)
            && (item.Field.Uniqueness != ScimUniqueness.None
                || item.Field.SubAttributes.Any(child => child.Uniqueness != ScimUniqueness.None)))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static JsonObject WithPrivateValues(
        JsonElement ordinary,
        Dictionary<string, JsonElement> privateValues
    )
    {
        var document = ScimJsonValues.Required<JsonObject>(ordinary);
        foreach (var (location, value) in privateValues)
        {
            var segments = location[1..]
                .Split('/')
                .Select(segment => segment
                    .Replace("~1", "/", StringComparison.Ordinal)
                    .Replace("~0", "~", StringComparison.Ordinal))
                .ToArray();

            JsonNode? parent = document;
            foreach (var name in segments.AsSpan(0, segments.Length - 1))
            {
                parent = parent is JsonArray list
                    ? list[int.Parse(name, CultureInfo.InvariantCulture)]
                    : parent?[name];
            }

            if (parent is not JsonObject target)
            {
                throw Unavailable();
            }

            target[segments[^1]] = value.Deserialize<JsonNode>();
        }

        return document;
    }

    private static IEnumerable<JsonNode> Elements(
        JsonNode member
    ) => member is JsonArray list
        ? list.OfType<JsonNode>()
        : [member];

    private static string Compare(
        ScimAttributeDefinition field,
        JsonNode node,
        ScimReferenceComparison references
    )
    {
        var value = JsonSerializer.SerializeToElement(node);

        return field.Type switch
        {
            ScimAttributeType.Text => ScimStringComparison.GetKey(value.GetRequiredString(), field.CaseExact == true),
            ScimAttributeType.Reference => references.GetKey(value.GetRequiredString(), field),
            ScimAttributeType.WholeNumber or ScimAttributeType.FractionalNumber => Convert.ToHexString(
                ScimOrderedValues.ForNumber(value.GetRawText())),
            _ => throw Unavailable(),
        };
    }

    private static ScimProtocolException Unavailable() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "Private attribute uniqueness requires a qualified authority.");

    /// <summary>Turns each selected unique private value into an authority-keyed claim without retaining the
    /// value.</summary>
    private readonly struct ClaimCollector
    {
        private readonly IScimPrivateUniquenessAuthority? _authority;
        private readonly HashSet<string> _claims;
        private readonly string? _onlyPath;
        private readonly string? _onlySchema;
        private readonly ScimReferenceComparison _references;
        private readonly ScimResourceRecord _resource;

        internal ClaimCollector(
            HashSet<string> claims,
            IScimPrivateUniquenessAuthority? authority,
            ScimReferenceComparison references,
            ScimResourceRecord resource,
            string? onlySchema,
            string? onlyPath
        )
        {
            _claims = claims;
            _authority = authority;
            _references = references;
            _resource = resource;
            _onlySchema = onlySchema;
            _onlyPath = onlyPath;
        }

        internal void Claim(
            string schema,
            ScimAttributeDefinition field,
            string path,
            JsonNode value
        )
        {
            if (_onlySchema is not null
                && (schema != _onlySchema || path != _onlyPath))
            {
                return;
            }

            if (_authority is null)
            {
                throw Unavailable();
            }

            var canonical = Compare(field, value, _references);
            var domain = field.Uniqueness == ScimUniqueness.Global
                ? ScimUniquenessValues.Global
                : _resource.InventoryDigest;

            var descriptor = ScimIdentityReservation.KeyFor(schema, path, field.Type.ToString());
            var valueDigest = ScimIdentityReservation.KeyFor(descriptor, ScimAttributeNames.Value, canonical);
            var commitment = Convert.FromHexString(
                ScimIdentityReservation.KeyFor("private-uniqueness-v1", domain, valueDigest));

            byte[]? tag = null;
            try
            {
                tag = _authority.CreateTag(commitment);
                if (tag is not { Length: 32 }
                    || CryptographicOperations.FixedTimeEquals(tag, commitment))
                {
                    throw Unavailable();
                }

                _claims.Add(ScimIdentityReservation.KeyFor("private-claim-v1", string.Empty, Convert.ToHexString(tag)));
            }

            // WHY: Key-derivation and host exceptions can carry credential material in their messages or inner
            // exceptions, so every failure is replaced by the generic unavailable error.
            catch
            {
                throw Unavailable();
            }
            finally
            {
                if (tag is not null)
                {
                    CryptographicOperations.ZeroMemory(tag);
                }

                CryptographicOperations.ZeroMemory(commitment);
            }
        }
    }
}
