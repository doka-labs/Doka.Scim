namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimAttributeRepository
{
    internal static async Task<JsonObject?> ReadAsync(
        DbContext db,
        ScimProvisioningScope scope,
        string id,
        ScimResourceTypeDefinition type,
        string[]? permitted,
        CancellationToken cancellationToken
    )
    {
        db
            .GetService<ScimCreateSession>()
            .ThrowIfQuarantined();

        var key = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id);
        var endpointKey = ScimIdentityReservation.KeyFor(type.Name, type.BaseSchema.Id, type.Endpoint);
        var records = db
            .Set<ScimAttributeRecord>()
            .AsNoTracking();

        if (permitted is not null)
        {
            records = records.Where(record => permitted.Contains(record.FieldKey));
        }

        var query = from resource in db
                .Set<ScimResourceRecord>()
                .AsNoTracking()
            where resource.StorageKey == key
                && resource.TenantId == scope.TenantId
                && resource.SourceId == scope.SourceId
                && resource.Id == id
                && resource.EndpointKey == endpointKey
            join record in records on resource.StorageKey equals record.StorageKey into attributes
            from attribute in attributes.DefaultIfEmpty()
            orderby attribute.NodeNumber
            select attribute;

        return await ReadBodyAsync(type, query.AsAsyncEnumerable(), cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async Task<JsonObject?> ReadBodyAsync(
        ScimResourceTypeDefinition type,
        IAsyncEnumerable<ScimAttributeRecord?> records,
        CancellationToken cancellationToken
    )
    {
        BodyBuilder? builder = null;
        await foreach (var row in records
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            builder ??= new BodyBuilder(type);
            if (row is not null)
            {
                builder.Add(row);
            }
        }

        return builder?.Body;
    }

    internal static JsonObject EmptyBody(
        ScimResourceTypeDefinition type
    ) => new() { [ScimAttributeNames.Schemas] = new JsonArray(type.BaseSchema.Id) };

    private static JsonNode? ReadValue(
        ScimAttributeRecord row,
        ScimSchemaDefinition schema,
        ScimAttributeDefinition field
    ) => field.Type switch
    {
        ScimAttributeType.Text => JsonValue.Create(row.ReadText()),
        ScimAttributeType.Boolean when row.BooleanValue.HasValue => JsonValue.Create(row.BooleanValue.Value),
        ScimAttributeType.Reference when row.ReferenceValue is not null => JsonValue.Create(row.ReferenceValue),
        ScimAttributeType.Binary when row.BinaryValue is not null => JsonValue.Create(
            ScimBinaryValue.Encode(field, row.BinaryValue)),
        ScimAttributeType.WholeNumber when ScimDeviceSchemas.IsExplicitNullMarker(schema, field)
            && row.NumberLexeme is null => null,
        ScimAttributeType.WholeNumber or ScimAttributeType.FractionalNumber when row.NumberLexeme is not null =>
            JsonNode.Parse(row.NumberLexeme),
        ScimAttributeType.DateTime when row.DateTimeLexeme is not null => JsonValue.Create(row.DateTimeLexeme),
        ScimAttributeType.Complex => new JsonObject(),
        _ => throw UnknownField(),
    };

    internal sealed class BodyBuilder
    {
        private readonly
            Dictionary<int, (ScimSchemaDefinition Schema, JsonObject Object, ScimAttributeDefinition? Field, string Path
                )> _containers = [];

        private readonly ScimResourceTypeDefinition _type;

        public BodyBuilder(
            ScimResourceTypeDefinition type
        )
        {
            _type = type;
            Body = EmptyBody(type);
        }

        internal JsonObject Body { get; }

        internal void Add(
            ScimAttributeRecord row
        )
        {
            if (row.ParentNumber is not { } parentNumber)
            {
                var schema = FindSchema(_type, row.SchemaId);
                if (row.DataType is not null
                    || row.AttributePath.Length != 0)
                {
                    throw UnknownField();
                }

                var container = Body;
                if (schema != _type.BaseSchema)
                {
                    Body
                        .RequiredMember(ScimAttributeNames.Schemas)
                        .AsArray()
                        .Add(schema.Id);

                    container = new JsonObject();
                    Body.Add(schema.Id, container);
                }

                _containers.Add(row.NodeNumber, (schema, container, null, ""));

                return;
            }

            var parent = _containers[parentNumber];
            if (row.DataType is null)
            {
                if (parent.Field is not null
                    || !ScimDeviceSchemas.TryGetBlePairingMethod(parent.Schema, row.SchemaId, out var method))
                {
                    throw UnknownField();
                }

                var obj = new JsonObject();
                parent.Object.Add(method.Id, obj);
                _containers.Add(row.NodeNumber, (method, obj, null, ""));

                return;
            }

            var name = row.AttributePath[(row.AttributePath.LastIndexOf('.') + 1)..];
            var exists = parent.Field is null
                ? parent.Schema.TryGetAttribute(name, out var field)
                : parent.Field.TryGetSubAttribute(name, out field);

            if (!exists
                || field is null
                || row.SchemaId != parent.Schema.Id
                || field.Type != row.DataType
                || field.RequiresProtectedStorage
                || row.AttributePath
                != (parent.Field is null
                    ? field.Name
                    : parent.Path + "." + field.Name))
            {
                throw UnknownField();
            }

            var value = ReadValue(row, parent.Schema, field);
            if (field.MultiValued)
            {
                if (parent.Object[field.Name] is not JsonArray list)
                {
                    list = [];
                    parent.Object.Add(field.Name, list);
                }

                if (row.Position != list.Count)
                {
                    throw UnknownField();
                }

                list.Add(value);
            }
            else
            {
                parent.Object.Add(field.Name, value);
            }

            if (value is JsonObject complex)
            {
                _containers.Add(row.NodeNumber, (parent.Schema, complex, field, row.AttributePath));
            }
        }
    }
}
