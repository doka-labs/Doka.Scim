namespace Doka.Scim.Protocol.Rest;

internal static partial class ScimRestOperation
{
    private const string MediaType = "application/scim+json";

    /// <summary>
    ///     Resolves a customer key through a SCIM search with <c>eq</c> on the key attribute, and returns the id of
    ///     the one match, or null when nothing matches.
    /// </summary>
    private static async Task<string?> ResolveAsync(
        ScimRestRequest request,
        ScimRestResource resource,
        string key,
        CancellationToken cancellationToken
    )
    {
        var match = await ScimChannelSearch
            .FindAsync(request.Calls(), resource.Type, resource.Key, key, cancellationToken)
            .ConfigureAwait(false);

        return match.Ambiguous
            ? throw ScimRestProblemException.AmbiguousKey()
            : match.Id;
    }

    /// <summary>Requires the grant of the SCIM method on the addressed resource, or on a creation.</summary>
    private static Task<ScimProvisioningAccess> AuthorizeAsync(
        ScimRestRequest request,
        string method,
        string? id,
        CancellationToken cancellationToken
    )
    {
        var context = request.Context(method);

        return ScimResourceOperation.AuthorizeAsync(
            context.Services,
            context.Caller,
            context.ChannelId,
            ScimChannelKind.Rest,
            request.Resource.Type,
            method,
            id,
            cancellationToken);
    }

    /// <summary>Runs one SCIM operation on a resource for the request.</summary>
    private static async Task<ScimResourceOperationOutcome> RunAsync(
        ScimRestRequest request,
        ScimResourceTypeDefinition type,
        string method,
        string? id,
        byte[]? body,
        CancellationToken cancellationToken,
        string[]? include = null,
        ScimConditionFields? conditions = null,
        string? creationClaim = null,
        ScimKeptValues? kept = null,
        ScimKeyBinding? keys = null
    )
    {
        var operation = new ScimResourceOperationRequest
        {
            Type = type,
            Id = id,
            MediaType = MediaType,
            Conditions = conditions ?? ScimConditionFields.None,
            Admission = request.Admission(),
            BodyLimits = request.BodyLimits,
            ReadSelection = () => (include, null),
            ReadBodyAsync = _ => Task.FromResult<ReadOnlyMemory<byte>>(body),
            ResponseStarted = request.ResponseStarted,
            CreationClaim = creationClaim,
            KeptValues = kept,
            KeyBinding = keys,
        };

        if (method == ScimHttpMethods.Get)
        {
            return await ScimResourceOperation
                .ExecuteAsync(request.Context(method), operation, cancellationToken)
                .ConfigureAwait(false);
        }

        request.BeginWrite(method, id);
        ScimResourceOperationOutcome outcome;
        try
        {
            outcome = await ScimResourceOperation
                .ExecuteAsync(request.Context(method), operation, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimKeyBindingException error) when (!IsUniqueness(error))
        {
            throw error.Ambiguous
                ? ScimRestProblemException.AmbiguousKey()
                : Moved(request);
        }

        request.CompleteWrite(outcome.Write?.Id);

        return outcome;
    }

    /// <summary>Answers a change whose key selects another record or none by the time it takes effect.</summary>
    /// <remarks>
    ///     WHY: The key addresses the record, so the record the client named in If-Match is no longer the one at this
    ///     address and that condition is false. Without it the write lost to a concurrent change.
    ///     https://www.rfc-editor.org/rfc/rfc9110#section-13.1.1
    /// </remarks>
    private static ScimProtocolException Moved(
        ScimRestRequest request
    ) => request.Conditions.IfMatch is null
        ? ScimRestProblemException.ConcurrentChange()
        : new ScimProtocolException(
            ScimHttpStatusCodes.PreconditionFailed,
            null,
            "A request precondition was not met.");

    /// <summary>Binds a write to the key of its record and to the keys of the members it sets.</summary>
    private static ScimKeyBinding Binding(
        ScimRestRequest request,
        string? id,
        IReadOnlyList<ScimKeyExpectation> members
    ) => new(
        members
            .Prepend(new ScimKeyExpectation(request.Resource.Type, request.Resource.Key, request.Key, id))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());

    /// <summary>
    ///     Answers with the customer record of the resource a SCIM operation returned, and with the entity tag of
    ///     that record.
    /// </summary>
    private static async Task<ScimRestOutcome> AnswerAsync(
        ScimRestRequest request,
        int status,
        ScimResourceOperationOutcome outcome,
        CancellationToken cancellationToken,
        string? key = null
    )
    {
        var resource = ScimChannelDocument.Read(outcome);
        var record = await RecordAsync(
                request,
                resource,
                key ?? request.Key,
                outcome.CanReadField
                ?? throw new InvalidOperationException("A representation names the fields its caller reads."),
                cancellationToken)
            .ConfigureAwait(false);

        var body = JsonSerializer.SerializeToUtf8Bytes(record);

        return new ScimRestOutcome
        {
            Status = status,
            ResourceId = resource[ScimAttributeNames.Id]
                ?.GetValue<string>(),
            Body = body,
            EntityTag = EntityTag(body),
            LastModified = LastModifiedToSend(request, outcome.LastModified),
        };
    }

    /// <summary>
    ///     Renders the customer record of a SCIM resource: the mapped fields, the key and the keys of the user
    ///     members of a Group whose members the channel may read.
    /// </summary>
    /// <param name="request">The request the record answers.</param>
    /// <param name="resource">The SCIM resource.</param>
    /// <param name="key">The key of the record, or null when the resource has no text key.</param>
    /// <param name="canReadField">The fields the channel may read, by schema and attribute path.</param>
    /// <param name="cancellationToken">Cancels the reads of the member keys.</param>
    private static async Task<JsonObject> RecordAsync(
        ScimRestRequest request,
        JsonObject resource,
        string? key,
        Func<string, string, bool> canReadField,
        CancellationToken cancellationToken
    )
    {
        var record = new JsonObject();
        request.Resource.Map.Render(resource, record);
        if (key is not null)
        {
            ScimImportMap.Place(record, request.Resource.KeyField, key);
        }

        // WHY: An empty list would claim that the Group has no members.
        if (!request.Resource.MemberKeysField.IsEmpty
            && canReadField(request.Resource.Type.BaseSchema.Id, ScimAttributeNames.Members))
        {
            var keys = await MemberKeysAsync(request, resource, cancellationToken)
                .ConfigureAwait(false);

            ScimImportMap.Place(record, request.Resource.MemberKeysField, keys);
        }

        return record;
    }

    /// <summary>
    ///     Resolves the members a Group record sets into the SCIM members of the users their keys select, or returns
    ///     no list when the document leaves the members as they are, together with the keys that selected them.
    /// </summary>
    private static async Task<(JsonArray? List, IReadOnlyList<ScimKeyExpectation> Keys)> ReadMembersAsync(
        ScimRestRequest request,
        JsonElement document,
        bool replacement,
        CancellationToken cancellationToken
    )
    {
        var field = request.Resource.MemberKeysField;
        if (field.IsEmpty)
        {
            return (null, []);
        }

        var effect = ScimMergePatch.Read(document, field, out var value, true);
        if (effect == ScimMergePatch.Effect.Kept
            && !replacement)
        {
            return (null, []);
        }

        var members = new JsonArray();
        if (effect != ScimMergePatch.Effect.Set)
        {
            return (members, []);
        }

        if (value.ValueKind != JsonValueKind.Array
            || value
                .EnumerateArray()
                .Any(key => key.ValueKind != JsonValueKind.String))
        {
            throw ScimRestProblemException.InvalidRow("The member keys must be a list of strings.");
        }

        var users = request.Channel.Users
            ?? throw new InvalidOperationException("Member keys resolve through the user collection.");

        List<ScimKeyExpectation> keys = [];
        foreach (var item in value.EnumerateArray())
        {
            var key = item.GetString() ?? string.Empty;
            var id = await ResolveAsync(request, users, key, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw ScimRestProblemException.MissingMember();

            members.Add(new JsonObject { [ScimAttributeNames.Value] = id });
            keys.Add(new ScimKeyExpectation(users.Type, users.Key, key, id));
        }

        return (members, keys);
    }

    /// <summary>Reads the stored resource as the channel sees it, with the entity tag of that representation.</summary>
    private static async Task<Stored> ReadStoredAsync(
        ScimRestRequest request,
        string id,
        CancellationToken cancellationToken
    )
    {
        // WHY: The entity tag depends on the selected representation; only the full one binds the write.
        var outcome = await RunAsync(request, request.Resource.Type, ScimHttpMethods.Get, id, null, cancellationToken)
            .ConfigureAwait(false);

        return new Stored(
            ScimChannelDocument.Read(outcome),
            outcome.Representation?.EntityTag
            ?? throw new InvalidOperationException("A read returns the representation it rendered."));
    }

    /// <summary>
    ///     Reads the stored resource a replacement carries over: the full representation, which binds the write, and
    ///     the attributes the schema returns only on request, which that representation lacks.
    /// </summary>
    /// <remarks>
    ///     WHY: A write to an attribute the channel reads changes the version of its full representation (ADR
    ///     D-056), so a change between the two reads makes the write bound to the first one fail.
    /// </remarks>
    private static async Task<Stored> ReadReplacedAsync(
        ScimRestRequest request,
        string id,
        Func<string, string, bool> canReadField,
        CancellationToken cancellationToken
    )
    {
        var stored = await ReadStoredAsync(request, id, cancellationToken)
            .ConfigureAwait(false);

        var requested = RequestOnlyPaths(request.Resource.Type, canReadField);
        if (requested.Length == 0)
        {
            return stored;
        }

        var outcome = await RunAsync(
                request,
                request.Resource.Type,
                ScimHttpMethods.Get,
                id,
                null,
                cancellationToken,
                requested)
            .ConfigureAwait(false);

        ScimImportMap.Merge(stored.Resource, ScimChannelDocument.Read(outcome));

        return stored;
    }

    /// <summary>Lists the attributes the schemas return only on request and the channel can read.</summary>
    private static string[] RequestOnlyPaths(
        ScimResourceTypeDefinition type,
        Func<string, string, bool> canReadField
    )
    {
        List<string> paths = [];
        foreach (var schema in type
            .Extensions
            .Select(extension => extension.Schema)
            .Prepend(type.BaseSchema))
        {
            var prefix = schema == type.BaseSchema
                ? string.Empty
                : schema.Id + ":";

            foreach (var attribute in schema.Attributes.Where(attribute => canReadField(schema.Id, attribute.Name)))
            {
                if (attribute.Returned == ScimReturned.Request)
                {
                    paths.Add(prefix + attribute.Name);

                    continue;
                }

                paths.AddRange(
                    attribute
                        .SubAttributes
                        .Where(sub => sub.Returned == ScimReturned.Request
                            && canReadField(schema.Id, attribute.Name + "." + sub.Name))
                        .Select(sub => prefix + attribute.Name + "." + sub.Name));
            }
        }

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return paths.ToArray();
    }

    /// <summary>
    ///     Gets the members of a Group that the customer format cannot name, such as nested groups, so that a change
    ///     of the member keys keeps them like any other field the channel does not see.
    /// </summary>
    private static JsonNode[] HiddenMembers(
        JsonObject group
    ) => (group[ScimAttributeNames.Members] as JsonArray ?? [])
        .OfType<JsonObject>()
        .Where(member => !IsUser(member))
        .Select(member => member.DeepClone())
        .ToArray();

    /// <summary>
    ///     Gets the stored values a change leaves alone, including those the channel may write but not read: the
    ///     members the format cannot name and, for a replacement, every attribute outside the record format. A merge
    ///     patch that changes an identifier also drops the <c>$ref</c> beside it.
    /// </summary>
    private static ScimKeptValues Kept(
        ScimRestResource resource,
        bool replacement
    )
    {
        if (!replacement)
        {
            return ScimKeptValues.Patch(resource.Map.ReferencesByValue, member => !IsUser(member));
        }

        var written = resource.Map.Targets.Append(resource.Key.Field);

        return ScimKeptValues.Outside(
            resource.MemberKeysField.IsEmpty
                ? written
                : written.Append((resource.Type.BaseSchema.Id, ScimAttributeNames.Members)),
            member => !IsUser(member));
    }

    private static bool IsUser(
        JsonObject member
    ) => member[ScimAttributeNames.Type]
        ?.GetValue<string>() is null or "User";

    /// <summary>Reads the customer keys of the user members of a Group.</summary>
    private static async Task<JsonArray> MemberKeysAsync(
        ScimRestRequest request,
        JsonObject group,
        CancellationToken cancellationToken
    )
    {
        var keys = new JsonArray();
        var users = request.Channel.Users
            ?? throw new InvalidOperationException("Member keys resolve through the user collection.");

        var members = (group[ScimAttributeNames.Members] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Where(IsUser)
            .Select(member => (Id: member[ScimAttributeNames.Value]
                ?.GetValue<string>(), Typed: member[ScimAttributeNames.Type] is not null))
            .ToArray();

        foreach (var (id, typed) in members)
        {
            if (id is null)
            {
                continue;
            }

            ScimResourceOperationOutcome outcome;
            try
            {
                outcome = await RunAsync(
                        request,
                        users.Type,
                        ScimHttpMethods.Get,
                        id,
                        null,
                        cancellationToken,
                        [users.Key.Path])
                    .ConfigureAwait(false);
            }
            catch (ScimProtocolException error) when (!typed && error.Status == ScimHttpStatusCodes.NotFound)
            {
                // WHY: A member whose type the channel may not read can be a nested group, which has no user key.
                continue;
            }

            if (users.Key.Read(ScimChannelDocument.Read(outcome), users.Type) is { } key)
            {
                keys.Add(key);
            }
        }

        return keys;
    }

    /// <summary>A stored resource as the channel sees it and the SCIM entity tag of that representation.</summary>
    private sealed record Stored(
        JsonObject Resource,
        string ScimTag
    );
}
