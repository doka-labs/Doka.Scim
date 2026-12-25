namespace Doka.Scim.ReferenceHost;

internal sealed partial class ReferenceAccess
{
    private sealed class Client
    {
        private readonly Dictionary<string, HashSet<string>> _read;
        private readonly Dictionary<string, HashSet<string>> _write;

        internal Client(
            IConfigurationSection section,
            IReadOnlyList<ScimResourceTypeDefinition> catalog
        )
        {
            Subject = Required(section, "Subject");
            Tenant = Required(section, "Tenant");
            Source = Required(section, "Source");
            CompatibilityProfile = ReadCompatibilityProfile(section);
            Kind = section["Kind"] switch
            {
                null or "Scim" => ScimChannelKind.Scim,
                "Rest" => ScimChannelKind.Rest,
                _ => throw new InvalidOperationException(
                    section.GetSection("Kind")
                        .Path
                    + " expects Scim or Rest."),
            };

            _read = ReadFields(section, "Read");
            _write = ReadFields(section, "Write");
            Rank = ReadRank(section);
            Operations = ReadList(section, "Operations");
            if (!Operations.IsSubsetOf(Enum.GetNames<ScimProvisioningOperation>()))
            {
                throw new InvalidOperationException(
                    section.GetSection("Operations")
                        .Path
                    + " contains an unknown operation name.");
            }

            ResourceTypes = ReadResourceTypes(section, catalog);
            var user = ScimIdentitySchemas.User.Id;
            ManagerDisplayTargets = new ScimManagerDisplayTargets(
                Operations.Contains(nameof(ScimProvisioningOperation.Read))
                && ResourceTypes.Any(type => type.Name == "User" && type.BaseSchema.Id == user)
                && CanReadSchema(user)
                && CanRead(user, "schemas")
                && CanRead(user, "id")
                && CanRead(user, "displayName")
                    ? null
                    : []);

            WriteScope = ReadWriteScope(section);
            PolicyRevision = ComputePolicyRevision(catalog.Count);
        }

        internal string Subject { get; }
        internal string Tenant { get; }
        internal string Source { get; }

        /// <summary>Gets the rank of every field the client writes, or null for a field it writes alone.</summary>
        private int? Rank { get; }

        internal ScimCompatibilityProfile CompatibilityProfile { get; }

        /// <summary>Gets whether the client calls SCIM or the REST channel in the customer record format.</summary>
        internal ScimChannelKind Kind { get; }

        internal string PolicyRevision { get; }
        internal HashSet<string> Operations { get; }
        internal ScimManagerDisplayTargets ManagerDisplayTargets { get; }
        internal string? WriteScope { get; }
        internal IReadOnlyList<ScimResourceTypeDefinition> ResourceTypes { get; }

        /// <summary>
        ///     Declares the client as a channel: the token issuer and its subject select it, its operations gate the
        ///     requests, and its read and write lists grant the fields of each resource type it may use.
        /// </summary>
        internal ScimChannel ToChannel(
            string issuer
        )
        {
            var operations = ScimChannelOperations.Bulk;
            foreach (var operation in Operations)
            {
                operations |= operation switch
                {
                    nameof(ScimProvisioningOperation.Read) or nameof(ScimProvisioningOperation.Search) =>
                        ScimChannelOperations.Read,
                    nameof(ScimProvisioningOperation.Create) => ScimChannelOperations.Create,
                    nameof(ScimProvisioningOperation.Replace) => ScimChannelOperations.Replace,
                    nameof(ScimProvisioningOperation.Patch) => ScimChannelOperations.Patch,
                    _ => ScimChannelOperations.Delete,
                };
            }

            return new ScimChannel(
                Subject,
                Kind,
                operations,
                [ScimChannelCallerMatch.ByIssuer(issuer, "sub", Subject)],
                ResourceTypes
                    .Select(Grant)
                    .ToList())
            {
                TenantId = Tenant,
                CompatibilityProfile = CompatibilityProfile,
            };
        }

        private ScimChannelResourceGrant Grant(
            ScimResourceTypeDefinition type
        )
        {
            var write = Paths(_write, type);

            return new ScimChannelResourceGrant(
                type.Name,
                Paths(_read, type),
                write,
                Rank is { } rank
                    ? write.ToDictionary(path => path, _ => rank, StringComparer.Ordinal)
                    : null);
        }

        // WHY: The id, schemas and meta of a resource are readable for every channel that reads, and a client list
        // also names discovery schemas, which the discovery resolver applies; only attributes of the type remain.
        private static List<string> Paths(
            Dictionary<string, HashSet<string>> grants,
            ScimResourceTypeDefinition type
        ) => grants
            .Where(schema => schema.Key == type.BaseSchema.Id
                || type.Extensions.Any(extension => extension.Schema.Id == schema.Key))
            .SelectMany(schema => schema
                .Value
                .Where(path => !IsImplicit(path))
                .Select(path => schema.Key == type.BaseSchema.Id
                    ? path
                    : schema.Key + ":" + path))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToList();

        private static bool IsImplicit(
            string path
        ) => path
            .Split('.')[0]
            .ToLowerInvariant() is "id" or "schemas" or "meta";

        internal bool HasWriteScope(
            ClaimsPrincipal caller
        )
        {
            if (WriteScope is null)
            {
                return true;
            }

            if (caller.Identity is not ClaimsIdentity { IsAuthenticated: true } identity)
            {
                return false;
            }

            using var claims = identity
                .Claims
                .Where(claim => claim.Type == "scope")
                .GetEnumerator();

            if (!claims.MoveNext())
            {
                return false;
            }

            var claim = claims.Current;
            if (claims.MoveNext()
                || claim.ValueType != ClaimValueTypes.String)
            {
                return false;
            }

            var granted = false;
            var value = claim.Value.AsSpan();
            foreach (var range in value.Split(' '))
            {
                var scope = value[range];
                if (scope.IsEmpty)
                {
                    return false;
                }

                foreach (var character in scope)
                {
                    if (!IsScopeCharacter(character))
                    {
                        return false;
                    }
                }

                granted |= scope.SequenceEqual(WriteScope);
            }

            return granted;
        }

        private static ScimCompatibilityProfile ReadCompatibilityProfile(
            IConfiguration section
        ) => section["CompatibilityProfile"] switch
        {
            null or "Default" => ScimCompatibilityProfile.Default,
            "Entra" => ScimCompatibilityProfile.Entra,
            "Okta" => ScimCompatibilityProfile.Okta,
            _ => throw new InvalidOperationException("Expected Default, Entra or Okta for CompatibilityProfile."),
        };

        private static IReadOnlyList<ScimResourceTypeDefinition> ReadResourceTypes(
            IConfigurationSection section,
            IReadOnlyList<ScimResourceTypeDefinition> catalog
        )
        {
            var typeSection = section
                .GetChildren()
                .FirstOrDefault(child => child.Key.Equals("ResourceTypes", StringComparison.OrdinalIgnoreCase));

            if (typeSection is null)
            {
                return catalog;
            }

            var names = typeSection.Get<string[]>();
            if (typeSection.Value is not null
                || names is null
                || names.Any(name => catalog.All(type => type.Name != name)))
            {
                throw new InvalidOperationException(
                    typeSection.Path + " requires an array of registered resource type names.");
            }

            return catalog
                .Where(type => names.Contains(type.Name, StringComparer.Ordinal))
                .ToArray();
        }

        private static int? ReadRank(
            IConfiguration section
        ) => section["Rank"] is { } text
            ? int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var rank)
                ? rank
                : throw new InvalidOperationException("Rank must be a non-negative whole number.")
            : null;

        private static string? ReadWriteScope(
            IConfiguration section
        )
        {
            var writeScope = section["WriteScope"];
            if (writeScope is not null
                && (writeScope.Length == 0 || !writeScope.All(IsScopeCharacter)))
            {
                throw new InvalidOperationException("WriteScope must be one OAuth scope token.");
            }

            return writeScope;
        }

        private string ComputePolicyRevision(
            int mountedTypes
        )
        {
            var revision = Convert.ToHexString(
                SHA256.HashData(
                    JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            Subject,
                            Tenant,
                            Source,
                            CompatibilityProfile,
                            Read = RevisionFields(_read),
                            Write = RevisionFields(_write),
                            Operations = Operations.Order(StringComparer.Ordinal),
                        })));

            if (ResourceTypes.Count != mountedTypes)
            {
                revision = Convert.ToHexString(
                    SHA256.HashData(
                        JsonSerializer.SerializeToUtf8Bytes(
                            new
                            {
                                PolicyRevision = revision,
                                ResourceTypes = ResourceTypes.Select(type => type.Name),
                            })));
            }

            if (WriteScope is not null)
            {
                revision = Convert.ToHexString(
                    SHA256.HashData(
                        JsonSerializer.SerializeToUtf8Bytes(
                            new
                            {
                                PolicyRevision = revision,
                                WriteScope,
                            })));
            }

            return revision;
        }

        private static bool IsScopeCharacter(
            char value
        ) => value is '!' or >= '#' and <= '[' or >= ']' and <= '~';

        internal bool CanRead(
            string schema,
            string path
        ) => _read.TryGetValue(schema, out var fields) && fields.Contains(path);

        internal bool CanWrite(
            string schema,
            string path
        ) => _write.TryGetValue(schema, out var fields) && fields.Contains(path);

        internal bool CanReadSchema(
            string schema
        ) => _read.ContainsKey(schema);

        private static string Required(
            IConfiguration section,
            string name
        ) => section[name] is { Length: > 0 } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException("Missing client setting " + name);

        private static HashSet<string> ReadList(
            IConfiguration section,
            string name
        ) => (section
                .GetSection(name)
                .Get<string[]>()
            ?? []).ToHashSet(StringComparer.Ordinal);

        private static IEnumerable<string> RevisionFields(
            Dictionary<string, HashSet<string>> schemas
        ) => schemas
            .SelectMany(schema => schema.Value.Select(path => schema.Key + ":" + path.ToUpperInvariant()))
            .Order(StringComparer.Ordinal);

        private static Dictionary<string, HashSet<string>> ReadFields(
            IConfiguration section,
            string name
        )
        {
            var schemas = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var grant in ReadList(section, name))
            {
                var separator = grant.LastIndexOf(':');
                if (separator <= 0)
                {
                    throw new InvalidOperationException("Expected a schema-qualified field in " + name);
                }

                var path = grant[(separator + 1)..];
                if (!path
                    .Split('.')
                    .All(segment
                        => ScimAttributeName.IsValid(segment)
                        || segment.Equals("$ref", StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidOperationException("Invalid field path in " + name);
                }

                var schema = grant[..separator];
                if (!schemas.TryGetValue(schema, out var fields))
                {
                    schemas.Add(schema, fields = new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                }

                fields.Add(path);
            }

            return schemas;
        }
    }
}
