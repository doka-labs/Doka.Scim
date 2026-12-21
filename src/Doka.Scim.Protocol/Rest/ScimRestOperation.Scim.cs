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
            ? throw new ScimProtocolException(ScimHttpStatusCodes.Conflict, null, "The key matches several records.")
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
    private static Task<ScimResourceOperationOutcome> RunAsync(
        ScimRestRequest request,
        ScimResourceTypeDefinition type,
        string method,
        string? id,
        byte[]? body,
        CancellationToken cancellationToken,
        string[]? include = null,
        ScimConditionFields? conditions = null,
        string? creationClaim = null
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
        };

        return ScimResourceOperation.ExecuteAsync(request.Context(method), operation, cancellationToken);
    }

    /// <summary>
    ///     Answers with the customer record of the resource a SCIM operation returned, and with the entity tag of
    ///     that record.
    /// </summary>
    private static async Task<ScimRestOutcome> AnswerAsync(
        ScimRestRequest request,
        int status,
        ScimResourceOperationOutcome outcome,
        CancellationToken cancellationToken
    )
    {
        var resource = ScimChannelDocument.Read(outcome);
        var record = new JsonObject();
        request.Resource.Map.Render(resource, record);
        ScimImportMap.Place(record, request.Resource.KeyField, request.Key);
        if (!request.Resource.MemberKeysField.IsEmpty)
        {
            var keys = await MemberKeysAsync(request, resource, cancellationToken)
                .ConfigureAwait(false);

            ScimImportMap.Place(record, request.Resource.MemberKeysField, keys);
        }

        var body = JsonSerializer.SerializeToUtf8Bytes(record);

        return new ScimRestOutcome
        {
            Status = status,
            Body = body,
            EntityTag = EntityTag(body),
            LastModified = LastModifiedToSend(request, outcome.LastModified),
        };
    }

    /// <summary>
    ///     Resolves the members a Group record sets into the SCIM members of the users their keys select, or returns
    ///     null when the document leaves the members as they are.
    /// </summary>
    private static async Task<JsonArray?> ReadMembersAsync(
        ScimRestRequest request,
        JsonElement document,
        bool replacement,
        CancellationToken cancellationToken
    )
    {
        var field = request.Resource.MemberKeysField;
        if (field.IsEmpty)
        {
            return null;
        }

        var effect = ScimMergePatch.Read(document, field, out var value, true);
        if (effect == ScimMergePatch.Effect.Kept
            && !replacement)
        {
            return null;
        }

        var members = new JsonArray();
        if (effect != ScimMergePatch.Effect.Set)
        {
            return members;
        }

        if (value.ValueKind != JsonValueKind.Array
            || value
                .EnumerateArray()
                .Any(key => key.ValueKind != JsonValueKind.String))
        {
            throw Invalid("The member keys must be a list of strings.");
        }

        var users = request.Channel.Users
            ?? throw new InvalidOperationException("Member keys resolve through the user collection.");

        foreach (var key in value.EnumerateArray())
        {
            var id = await ResolveAsync(request, users, key.GetString() ?? string.Empty, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("A member key matches no user.");

            members.Add(new JsonObject { [ScimAttributeNames.Value] = id });
        }

        return members;
    }

    /// <summary>
    ///     Reads the members of a Group that the customer format cannot name, such as nested groups, so that a change
    ///     of the member keys keeps them like any other field the channel does not see.
    /// </summary>
    private static async Task<(JsonNode[] Members, string ScimTag)> HiddenMembersAsync(
        ScimRestRequest request,
        string id,
        CancellationToken cancellationToken
    )
    {
        // WHY: The entity tag depends on the selected representation; only the full one binds the write.
        var outcome = await RunAsync(request, request.Resource.Type, ScimHttpMethods.Get, id, null, cancellationToken)
            .ConfigureAwait(false);

        var members = (ScimChannelDocument
                    .Read(outcome)[ScimAttributeNames.Members] as JsonArray
                ?? [])
            .OfType<JsonObject>()
            .Where(member => !IsUser(member))
            .Select(member => member.DeepClone())
            .ToArray();

        return (members,
            outcome.Representation?.EntityTag
            ?? throw new InvalidOperationException("A read returns the representation it rendered."));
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
            .Select(member => member[ScimAttributeNames.Value]
                ?.GetValue<string>())
            .OfType<string>()
            .ToArray();

        foreach (var id in members)
        {
            var outcome = await RunAsync(
                    request,
                    users.Type,
                    ScimHttpMethods.Get,
                    id,
                    null,
                    cancellationToken,
                    [users.Key.Path])
                .ConfigureAwait(false);

            if (users.Key.Read(ScimChannelDocument.Read(outcome), users.Type) is { } key)
            {
                keys.Add(key);
            }
        }

        return keys;
    }
}
