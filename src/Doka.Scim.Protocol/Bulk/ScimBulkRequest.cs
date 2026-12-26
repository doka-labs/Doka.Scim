namespace Doka.Scim.Protocol.Bulk;

/// <summary>A bounded RFC 7644 BulkRequest, detached from its transport.</summary>
[PublicAPI]
public sealed class ScimBulkRequest
{
    private ScimBulkRequest(
        ImmutableArray<Entry> entries,
        int? failOnErrors,
        int maximumJsonDepth
    )
    {
        Entries = entries;
        MaximumJsonDepth = maximumJsonDepth;
        FailOnErrors = failOnErrors;
    }

    private Func<string, string> AllocateId { get; init; } = _ => ScimResourceIdAllocator.CreateUuidV4();

    internal ImmutableArray<Entry> Entries { get; }
    internal int MaximumJsonDepth { get; }

    /// <summary>Gets the client profile of the channel; it decides which PATCH forms may name a reference.</summary>
    internal ScimCompatibilityProfile Profile { get; private init; }

    internal int? FailOnErrors { get; }

    /// <summary>
    ///     Binds trusted provider allocation for permanent subjects of cyclic or asynchronously accepted POST
    ///     operations.
    /// </summary>
    public ScimBulkRequest WithInventory(
        ScimResourceIdAllocator allocator,
        string tenant,
        string source
    )
    {
        ArgumentNullException.ThrowIfNull(allocator);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenant);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);

        return new ScimBulkRequest(Entries, FailOnErrors, MaximumJsonDepth)
        {
            AllocateId = type => allocator.Allocate(tenant, source, type),
            Profile = Profile,
        };
    }

    /// <summary>
    ///     Returns the registered create routes whose subjects must be authorized before consulting a host allocator.
    /// </summary>
    public IReadOnlyList<ScimResourceTypeDefinition> CreateTargets(
        IReadOnlyList<ScimResourceTypeDefinition> types
    )
    {
        ArgumentNullException.ThrowIfNull(types);
        var paths = Entries
            .Select(entry => entry is { Method: ScimHttpMethods.Post, Path: { } path } && IsServicePath(path)
                ? path
                : null)
            .OfType<string>()
            .Select(ScimReferenceUri.NormalizePathEscapes)
            .ToHashSet(StringComparer.Ordinal);

        return types
            .Where(type => paths.Contains(type.EndpointComparisonPath))
            .ToArray();
    }

    internal ScimBulkRequest WithBoundEntries(
        ImmutableArray<Entry> entries
    ) => new(entries, FailOnErrors, MaximumJsonDepth)
    {
        AllocateId = AllocateId,
        Profile = Profile,
    };

    internal ScimBulkRequest WithProfile(
        ScimCompatibilityProfile profile
    ) => new(Entries, FailOnErrors, MaximumJsonDepth)
    {
        AllocateId = AllocateId,
        Profile = profile,
    };

    internal static bool IsServicePath(
        string path
    ) => !path.StartsWith("//", StringComparison.Ordinal) && ScimReferenceUri.IsAbsolutePath(path, allowUnicode: true);

    internal static bool IsSubjectPath(
        string? path
    ) => path is not null
        && IsServicePath(path)
        && ScimReferenceUri
            .NormalizePathEscapes(path)
            .Equals("/Me", StringComparison.OrdinalIgnoreCase);

    internal static ScimResourceTypeDefinition? ResolveTarget(
        string? method,
        string path,
        IReadOnlyList<ScimResourceTypeDefinition> types,
        out int lastSlash
    )
    {
        lastSlash = path.LastIndexOf('/');
        if (lastSlash < 0)
        {
            return null;
        }

        return ScimServiceBase.ResolveCollection(
            method == ScimHttpMethods.Post
                ? path
                : path[..lastSlash],
            types);
    }

    internal string Allocate(
        string type
    ) => AllocateId(type);

    private static ScimProtocolException TooManyOperations(
        int limit
    ) => new(
        ScimHttpStatusCodes.ContentTooLarge,
        null,
        FormattableString.Invariant($"The Bulk request exceeds {limit} operations."));

    /// <summary>Checks the full envelope and both configured limits before any operation may take effect.</summary>
    public static ScimBulkRequest Parse(
        ReadOnlyMemory<byte> utf8,
        int maxOperations = 1000,
        int maxPayloadBytes = 10485760,
        int maxDepth = 64
    ) => Parse(utf8, maxOperations, maxPayloadBytes, maxDepth, ScimPatchParser.DefaultMaximumOperations);

    /// <summary>Checks the Bulk envelope and the independent operation limit of each embedded PATCH.</summary>
    internal static ScimBulkRequest Parse(
        ReadOnlyMemory<byte> utf8,
        int maxOperations,
        int maxPayloadBytes,
        int maxDepth,
        int maximumPatchOperations
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPatchOperations);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOperations);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPayloadBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDepth);
        if (utf8.Length > maxPayloadBytes)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ContentTooLarge,
                null,
                FormattableString.Invariant($"The Bulk payload exceeds {maxPayloadBytes} bytes."));
        }

        try
        {
            using var document = ReadEnvelope(utf8, maxDepth, maxOperations, resolveDuplicates: false);
            var fields = Fields(document.RootElement, out var duplicate);
            if (duplicate)
            {
                throw ScimJsonInput.Duplicate();
            }

            if (!fields.TryGetValue(ScimAttributeNames.Schemas, out var schemas)
                || schemas.ValueKind != JsonValueKind.Array
                || schemas.GetArrayLength() != 1
                || schemas[0].ValueKind != JsonValueKind.String
                || !ScimUrnEquivalence.AreEquivalent(
                    schemas[0]
                        .GetString(),
                    ScimMessageUris.BulkRequest)
                || !fields.TryGetValue(ScimMessageMembers.Operations, out var operations)
                || operations.ValueKind != JsonValueKind.Array
                || operations.GetArrayLength() == 0)
            {
                throw Invalid();
            }

            int? threshold = null;
            if (fields.TryGetValue(ScimMessageMembers.FailOnErrors, out var count))
            {
                threshold = ScimJsonInput.NonnegativeLimit(count) ?? throw Invalid();
            }

            var entries = ImmutableArray.CreateBuilder<Entry>(operations.GetArrayLength());
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var operation in operations.EnumerateArray())
            {
                var entry = ParseEntry(operation, maximumPatchOperations);
                if (entry.BulkId is { } id
                    && !ids.Add(id))
                {
                    throw Invalid();
                }

                entries.Add(entry);
            }

            return new ScimBulkRequest(entries.MoveToImmutable(), threshold, maxDepth);
        }
        catch (JsonException)
        {
            throw Invalid();
        }
        catch (InvalidOperationException)
        {
            throw Invalid();
        }
    }

    internal static JsonDocument ReadEnvelope(
        ReadOnlyMemory<byte> utf8,
        int maxDepth,
        int maxOperations,
        bool resolveDuplicates
    )
    {
        bool operationArray = false, operationsName = false;
        var declared = 0;

        void Observe(
            in Utf8JsonReader reader
        )
        {
            if (reader.CurrentDepth == 1)
            {
                operationArray = operationsName && reader.TokenType == JsonTokenType.StartArray;

                // WHY: GetString only decodes the current token; running it on the defensive copy of the in
                // parameter leaves the parser's reader untouched and happens only for top-level member names.
                // ReSharper disable once PossiblyImpureMethodCallOnReadonlyVariable
                operationsName = reader.TokenType == JsonTokenType.PropertyName
                    && string.Equals(
                        reader.GetString(),
                        ScimMessageMembers.Operations,
                        StringComparison.OrdinalIgnoreCase);
            }
            else if (operationArray
                && reader.CurrentDepth == 2
                && reader.TokenType is not (JsonTokenType.EndArray or JsonTokenType.EndObject))
            {
                if (++declared > maxOperations
                    && !resolveDuplicates)
                {
                    throw TooManyOperations(maxOperations);
                }
            }
        }

        var validated = ScimJsonInput.Validate(
            utf8,
            maxDepth,
            Observe,
            depth => !resolveDuplicates && (!operationArray || depth < 2));

        if (declared > maxOperations)
        {
            throw TooManyOperations(maxOperations);
        }

        return ScimJsonInput.ParseValidated(validated, maxDepth);
    }

    private static Entry ParseEntry(
        JsonElement operation,
        int maximumPatchOperations
    )
    {
        string? method = null, path = null, id = null;
        try
        {
            var fields = Fields(operation, out var duplicate);
            method = Text(fields, ScimMessageMembers.Method);
            path = Text(fields, ScimMessageMembers.Path);
            id = Text(fields, ScimMessageMembers.BulkId);
            if (duplicate)
            {
                throw ScimJsonInput.Duplicate();
            }

            var hasData = fields.TryGetValue(ScimMessageMembers.Data, out var data);
            if (path is null
                || method is not (ScimHttpMethods.Post
                    or ScimHttpMethods.Put
                    or ScimHttpMethods.Patch
                    or ScimHttpMethods.Delete)
                || (id is null && fields.ContainsKey(ScimMessageMembers.BulkId))
                || (method == ScimHttpMethods.Post && string.IsNullOrEmpty(id))
                || (method != ScimHttpMethods.Delete && (!hasData || data.ValueKind != JsonValueKind.Object)))
            {
                throw Invalid();
            }

            fields.TryGetValue(ScimMessageMembers.Version, out var versionValue);
            var version = ScimEntityTagCondition.ParseBulk(method, versionValue) is null
                ? null
                : versionValue.GetString();

            if (method == ScimHttpMethods.Patch
                && ScimJsonInput.CountOperations(data) > maximumPatchOperations)
            {
                throw ScimPatchParser.CountLimit();
            }

            // WHY: Validate every token, even in ignored DELETE data and extension fields, before dispatch.
            ScimJsonInput.ValidateTokens(operation, int.MaxValue);

            return new Entry(
                method,
                id,
                path,
                hasData && method != ScimHttpMethods.Delete
                    ? data.Clone()
                    : null,
                version,
                null);
        }
        catch (ScimProtocolException error)
        {
            return new Entry(method, id, path, null, null, error);
        }
    }

    private static string? Text(
        Dictionary<string, JsonElement> fields,
        string name
    ) => fields.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String
        ? value.GetString()
        : null;

    private static Dictionary<string, JsonElement> Fields(
        JsonElement item,
        out bool duplicate
    )
    {
        duplicate = false;
        if (item.ValueKind != JsonValueKind.Object)
        {
            throw Invalid();
        }

        var fields = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in item.EnumerateObject())
        {
            if (!fields.TryAdd(field.Name, field.Value))
            {
                duplicate = true;
                fields[field.Name] = default;
            }
        }

        return fields;
    }

    internal static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidSyntax,
        "The Bulk request or operation is invalid.");

    internal sealed record Entry(
        string? Method,
        string? BulkId,
        string? Path,
        JsonElement? Data,
        string? Version,
        ScimProtocolException? Error
    )
    {
        internal bool IsSubjectAlias { get; init; }
        public override string ToString() => nameof(Entry);
    }
}
