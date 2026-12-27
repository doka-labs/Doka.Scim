namespace Doka.Scim.Protocol.Rest;

internal static partial class ScimRestOperation
{
    /// <summary>Creates the record of a POST unless its key already selects a resource.</summary>
    /// <remarks>
    ///     WHY: A POST on an existing key fails with 409 whatever its conditions say, and a request that fails without
    ///     its conditions ignores them. They are evaluated only for a key of no record.
    ///     https://www.rfc-editor.org/rfc/rfc9110#section-13.2.1
    /// </remarks>
    private static async Task<ScimRestOutcome> CreateAsync(
        ScimRestRequest request,
        CancellationToken cancellationToken
    )
    {
        var id = await ResolveAsync(request, request.Resource, request.Key, cancellationToken)
            .ConfigureAwait(false);

        if (id is not null)
        {
            throw Exists();
        }

        await CheckConditionsAsync(request, null, false, cancellationToken)
            .ConfigureAwait(false);

        var body = await request
            .BodyAsync(cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await CreateRecordAsync(request, body, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (IsUniqueness(error))
        {
            // WHY: A concurrent creation of the same key won the claim; the POST answers as if it had found that
            // record before it created.
            var winner = await ResolveAsync(request, request.Resource, request.Key, cancellationToken)
                .ConfigureAwait(false);

            if (winner is null)
            {
                throw;
            }

            throw Exists();
        }
    }

    /// <summary>
    ///     Creates the record of a PUT whose key selected nothing, or replaces the record that a concurrent creation
    ///     of the same key stored first.
    /// </summary>
    private static async Task<ScimRestOutcome> CreateOrReplaceAsync(
        ScimRestRequest request,
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await CreateRecordAsync(request, body, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (IsUniqueness(error))
        {
            var winner = await ResolveAsync(request, request.Resource, request.Key, cancellationToken)
                .ConfigureAwait(false);

            if (winner is null)
            {
                throw;
            }

            var access = await AuthorizeAsync(request, ScimHttpMethods.Put, winner, cancellationToken)
                .ConfigureAwait(false);

            var bound = await CheckConditionsAsync(request, winner, access.RequireIfMatch, cancellationToken)
                .ConfigureAwait(false);

            return await ChangeAsync(request, new Change(winner, bound, true, access), body, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Creates the record of a body.</summary>
    private static async Task<ScimRestOutcome> CreateRecordAsync(
        ScimRestRequest request,
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken
    )
    {
        using var record = ReadRecord(body, false);
        try
        {
            return await CreateRecordAsync(
                    request,
                    ScimJsonInput.ValidateImportObject(record.RootElement),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (IsInvalidRow(error))
        {
            throw ScimRestProblemException.InvalidRow(error.Message, error.ScimType);
        }
    }

    private static async Task<ScimRestOutcome> CreateRecordAsync(
        ScimRestRequest request,
        JsonElement root,
        CancellationToken cancellationToken
    )
    {
        var resource = request.Resource;
        CheckKey(request, root, true);
        resource.Shape.Require(root);
        var created = resource.Map.CreateResource(root, true);
        resource.Key.Set(created, resource.Type, request.Key);
        var (members, memberKeys) = await ReadMembersAsync(request, root, true, cancellationToken)
            .ConfigureAwait(false);

        if (members is not null)
        {
            created[ScimAttributeNames.Members] = members;
        }

        // WHY: The claim makes the store refuse a second creation of the same key, which the key search before the
        // creation cannot prevent while both creations run.
        var outcome = await RunAsync(
                request,
                resource.Type,
                ScimHttpMethods.Post,
                null,
                JsonSerializer.SerializeToUtf8Bytes(created),
                cancellationToken,
                creationClaim: JsonSerializer.Serialize(
                    new[] { resource.Type.Endpoint, resource.Key.Path, request.Key }),
                keys: Binding(request, null, memberKeys))
            .ConfigureAwait(false);

        return await AnswerAsync(request, ScimHttpStatusCodes.Created, outcome, cancellationToken)
            .ConfigureAwait(false);
    }

    private static bool IsUniqueness(
        ScimProtocolException error
    ) => error is { Status: ScimHttpStatusCodes.Conflict, ScimType: ScimErrorKeywords.Uniqueness };

    private static ScimProtocolException Exists() => new(
        ScimHttpStatusCodes.Conflict,
        ScimErrorKeywords.Uniqueness,
        "A record with this key exists.");
}
