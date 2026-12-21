namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR identity for an activated custom attribute uniqueness rule in a host EF model.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
[PrimaryKey(nameof(PolicyKey))]
public sealed class ScimUniquePolicy : IScimStorageMetadata
{
    internal const string TableSuffix = "ScimUniquePolicies";

    internal ScimUniquePolicy(
        string policyKey,
        string schemaScope,
        string schemaId,
        string path,
        string shape,
        ScimUniqueness mode
    )
    {
        PolicyKey = policyKey;
        SchemaScope = schemaScope;
        SchemaId = schemaId;
        Path = path;
        Shape = shape;
        Mode = mode;
    }

    internal string PolicyKey { get; init; }
    internal string SchemaScope { get; init; }
    internal string SchemaId { get; init; }
    internal string Path { get; init; }
    internal string Shape { get; init; }
    internal ScimUniqueness Mode { get; init; }

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        var entity = builder.RequiredEntity(typeof(ScimUniquePolicy), fromDataAnnotation: true);
        entity.ToTable(prefix + TableSuffix, fromDataAnnotation: true);
        foreach (var name in new[] { nameof(PolicyKey), nameof(SchemaScope), nameof(Shape) })
        {
            var property = entity.RequiredProperty(typeof(ScimUniquePolicy).GetStorageProperty(name));
            property.IsRequired(true);
            property.HasMaxLength(64);
            property.IsUnicode(false);
            property.IsFixedLength(true);
            property.ValueGenerated(ValueGenerated.Never);
        }

        var row = (IMutableEntityType)entity.Metadata;
        row.SetPrimaryKey([row.GetProperty(nameof(PolicyKey))]);
        entity.HasIndex([nameof(SchemaScope)]);
    }

    internal static bool IsCustom(
        string id
    ) => !ScimResourceCatalog.Standard.Schemas.TryResolveSchemaPrefix(id, out _);

    internal static string ScopeKey(
        string inventory,
        string schema
    ) => ScimIdentityReservation.KeyFor(inventory, schema, "unique-policy-v1");

    internal static (ScimAttributeDefinition Field, bool Private, string Shape) Describe(
        ScimSchemaDefinition schema,
        string path
    )
    {
        var parts = path.Split('.');
        if (parts.Length is < 1 or > 2
            || !schema.TryGetAttribute(parts[0], out var root)
            || parts[0] != root.Name)
        {
            throw new InvalidOperationException("The activated SCIM attribute descriptor is unavailable.");
        }

        var field = root;
        if (parts.Length == 2
            && (!root.TryGetSubAttribute(parts[1], out field) || parts[1] != field.Name))
        {
            throw new InvalidOperationException("The activated SCIM subattribute descriptor is unavailable.");
        }

        var shape = JsonSerializer.Serialize(
            new
            {
                field.Type,
                field.CaseExact,
                field.MultiValued,
                ParentList = root.MultiValued,
                Private = root.RequiresProtectedStorage || field.RequiresProtectedStorage,
                ReferenceTypes = field.ReferenceTypes.Order(StringComparer.Ordinal),
            });

        return (field, root.RequiresProtectedStorage || field.RequiresProtectedStorage,
            ScimIdentityReservation.KeyFor(schema.Id, path, shape));
    }

    internal static async Task ValidateWriterAsync(
        DbContext db,
        string inventory,
        ScimResourceTypeDefinition type,
        CancellationToken cancellationToken
    )
    {
        var schemas = type
            .Extensions
            .Select(entry => entry.Schema)
            .Prepend(type.BaseSchema)
            .Where(schema => IsCustom(schema.Id))
            .ToDictionary(schema => schema.Id, StringComparer.Ordinal);

        if (schemas.Count == 0)
        {
            return;
        }

        // WHY: An activation locks the inventory row exclusively before it scans the stored values. The shared lock
        // makes this writer either commit before that scan or wait and then read the activated policy. The policies
        // are read as a locking read because the snapshot of this transaction can predate the activation.
        await ScimRowLocking
            .Shared(
                db,
                db
                    .Set<ScimJournalInventory>()
                    .Where(row => row.Id == inventory))
            .Select(row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var keys = schemas
            .Keys
            .SelectMany(id => new[] { ScopeKey(inventory, id), ScopeKey(string.Empty, id) })
            .ToArray();

        var policies = await ScimRowLocking
            .Shared(
                db,
                db
                    .Set<ScimUniquePolicy>()
                    .Where(row => keys.Contains(row.SchemaScope)))
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var rule in policies)
        {
            if (rule.Mode == ScimUniqueness.Server
                && policies.Any(other
                    => other.Mode == ScimUniqueness.Global
                    && other.SchemaId == rule.SchemaId
                    && other.Path == rule.Path))
            {
                continue;
            }

            try
            {
                var current = Describe(schemas[rule.SchemaId], rule.Path);
                if (current.Shape == rule.Shape
                    && current.Field.Uniqueness == rule.Mode)
                {
                    continue;
                }
            }
            catch (InvalidOperationException)
            {
                throw StaleWriter();
            }

            throw StaleWriter();
        }
    }

    private static ScimProtocolException StaleWriter() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The active uniqueness policy requires an updated SCIM schema.");
}
