namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     Runs one REST request on a record addressed by its customer key through the SCIM operations, without
///     depending on a transport.
/// </summary>
/// <remarks>
///     The key resolves through a SCIM search with <c>eq</c>: one match selects the resource, no match creates it
///     where the method creates and is 404 otherwise, several matches are 409.
/// </remarks>
internal static partial class ScimRestOperation
{
    /// <summary>Runs the request and answers a protocol failure with a problem detail.</summary>
    internal static async Task<ScimRestOutcome> ExecuteAsync(
        ScimRestRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return Dated(
                request,
                request.Method switch
                {
                    ScimHttpMethods.Get or ScimHttpMethods.Head => await ReadAsync(request, cancellationToken)
                        .ConfigureAwait(false),
                    ScimHttpMethods.Put => await ReplaceAsync(request, cancellationToken)
                        .ConfigureAwait(false),
                    ScimHttpMethods.Patch => await MergeAsync(request, cancellationToken)
                        .ConfigureAwait(false),
                    ScimHttpMethods.Delete => await DeleteAsync(request, cancellationToken)
                        .ConfigureAwait(false),
                    ScimHttpMethods.Options => await OptionsAsync(request, cancellationToken)
                        .ConfigureAwait(false),
                    ScimHttpMethods.Post => await ScimRestIdempotency
                        .RunAsync(request, CreateAsync, cancellationToken)
                        .ConfigureAwait(false),
                    _ => await NotAllowedAsync(request, cancellationToken)
                        .ConfigureAwait(false),
                });
        }
        catch (ScimProtocolException error) when (!request.ResponseStarted())
        {
            return ScimRestProblem.From(error);
        }
    }

    private static async Task<ScimRestOutcome> ReadAsync(
        ScimRestRequest request,
        CancellationToken cancellationToken
    )
    {
        var id = await ResolveAsync(request, request.Resource, request.Key, cancellationToken)
                .ConfigureAwait(false)
            ?? throw Missing();

        var current = await ReadCurrentAsync(request, id, cancellationToken)
            .ConfigureAwait(false);

        if (Evaluate(request, current, false) == ScimHttpStatusCodes.NotModified)
        {
            return new ScimRestOutcome
            {
                Status = ScimHttpStatusCodes.NotModified,
                EntityTag = current.Answer.EntityTag,
            };
        }

        return current.Answer;
    }

    private static async Task<ScimRestOutcome> ReplaceAsync(
        ScimRestRequest request,
        CancellationToken cancellationToken
    )
    {
        var id = await ResolveAsync(request, request.Resource, request.Key, cancellationToken)
            .ConfigureAwait(false);

        // WHY: A record that does not exist yet is created, which the access resolver admits only for a channel
        // that may POST; otherwise the creation answers 404. A replacement needs the grant for PUT although it runs
        // as a SCIM PATCH, and both checks run before the body is read.
        var access = await AuthorizeAsync(
                request,
                id is null
                    ? ScimHttpMethods.Post
                    : ScimHttpMethods.Put,
                id,
                cancellationToken)
            .ConfigureAwait(false);

        // WHY: A request that fails on its header fields alone is not a candidate for its conditions.
        // https://www.rfc-editor.org/rfc/rfc9110#section-13.2.1
        request.CheckContent();
        var bound = await CheckConditionsAsync(request, id, access.RequireIfMatch, cancellationToken)
            .ConfigureAwait(false);

        var body = await request
            .ReadBodyAsync(cancellationToken)
            .ConfigureAwait(false);

        var answer = id is null
            ? await CreateOrReplaceAsync(request, body, cancellationToken)
                .ConfigureAwait(false)
            : await ChangeAsync(request, new Change(id, bound, true, access.CanReadField), body, cancellationToken)
                .ConfigureAwait(false);

        // WHY: The stored record is a transformation of the customer record the PUT carried, so a validator would
        // claim that the client already holds the new representation.
        // https://www.rfc-editor.org/rfc/rfc9110#section-9.3.4
        return answer with
        {
            EntityTag = null,
            LastModified = null,
        };
    }

    private static async Task<ScimRestOutcome> MergeAsync(
        ScimRestRequest request,
        CancellationToken cancellationToken
    )
    {
        var id = await ResolveAsync(request, request.Resource, request.Key, cancellationToken)
                .ConfigureAwait(false)
            ?? throw Missing();

        var access = await AuthorizeAsync(request, ScimHttpMethods.Patch, id, cancellationToken)
            .ConfigureAwait(false);

        // WHY: A request that fails on its header fields alone is not a candidate for its conditions.
        // https://www.rfc-editor.org/rfc/rfc9110#section-13.2.1
        request.CheckContent();
        var bound = await CheckConditionsAsync(request, id, access.RequireIfMatch, cancellationToken)
            .ConfigureAwait(false);

        var body = await request
            .ReadBodyAsync(cancellationToken)
            .ConfigureAwait(false);

        return await ChangeAsync(request, new Change(id, bound, false, access.CanReadField), body, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<ScimRestOutcome> DeleteAsync(
        ScimRestRequest request,
        CancellationToken cancellationToken
    )
    {
        var id = await ResolveAsync(request, request.Resource, request.Key, cancellationToken)
                .ConfigureAwait(false)
            ?? throw Missing();

        var access = await AuthorizeAsync(request, ScimHttpMethods.Delete, id, cancellationToken)
            .ConfigureAwait(false);

        var bound = await CheckConditionsAsync(request, id, access.RequireIfMatch, cancellationToken)
            .ConfigureAwait(false);

        await RunAsync(
                request,
                request.Resource.Type,
                ScimHttpMethods.Delete,
                id,
                null,
                cancellationToken,
                conditions: bound)
            .ConfigureAwait(false);

        return new ScimRestOutcome { Status = ScimHttpStatusCodes.NoContent };
    }

    /// <summary>Changes the selected resource by a replacement or by a merge patch of its record.</summary>
    private static async Task<ScimRestOutcome> ChangeAsync(
        ScimRestRequest request,
        Change change,
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken
    )
    {
        var (id, bound, replacement, canReadField) = change;
        var resource = request.Resource;
        using var record = ReadRecord(body, !replacement);
        var root = record.RootElement;
        CheckKey(request, root, replacement);
        resource.Shape.Require(root);
        var operations = new JsonArray();
        resource.Map.AddOperations(root, replacement, operations, true, canReadField);
        if (replacement)
        {
            // WHY: A replacement removes every mapped field its body lacks, which includes the key field; the
            // addressed key keeps the record under its route.
            operations.Add(
                new JsonObject
                {
                    [ScimMessageMembers.Op] = ScimPatchOperations.Replace,
                    [ScimMessageMembers.Path] = resource.Key.Path,
                    [ScimMessageMembers.Value] = request.Key,
                });
        }

        var detectsConflicts = false;
        if (await ReadMembersAsync(request, root, replacement, cancellationToken)
                .ConfigureAwait(false) is { } members)
        {
            var hidden = await HiddenMembersAsync(request, id, cancellationToken)
                .ConfigureAwait(false);

            foreach (var member in hidden.Members)
            {
                members.Add(member);
            }

            // WHY: The member list joins the read hidden members, so a write without a condition of the client is
            // bound to the version read; a change in between is a conflicting modification.
            // https://www.rfc-editor.org/rfc/rfc5789#section-2.2
            if (bound == ScimConditionFields.None)
            {
                bound = new ScimConditionFields([hidden.ScimTag], null, null, null);
                detectsConflicts = true;
            }

            operations.Add(
                new JsonObject
                {
                    [ScimMessageMembers.Op] = ScimPatchOperations.Replace,
                    [ScimMessageMembers.Path] = ScimAttributeNames.Members,
                    [ScimMessageMembers.Value] = members,
                });
        }

        if (operations.Count == 0)
        {
            // WHY: The conditions were evaluated for the PATCH already; the unchanged record answers like a write.
            var current = await ReadCurrentAsync(request, id, cancellationToken)
                .ConfigureAwait(false);

            return current.Answer;
        }

        var patch = new JsonObject
        {
            [ScimAttributeNames.Schemas] = new JsonArray { ScimMessageUris.PatchOp },
            [ScimMessageMembers.Operations] = operations,
        };

        ScimResourceOperationOutcome outcome;
        try
        {
            outcome = await RunAsync(
                    request,
                    resource.Type,
                    ScimHttpMethods.Patch,
                    id,
                    JsonSerializer.SerializeToUtf8Bytes(patch),
                    cancellationToken,
                    conditions: bound)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (detectsConflicts
            && error.Status == ScimHttpStatusCodes.PreconditionFailed)
        {
            // WHY: 412 names a failed precondition of the client, which this request did not send.
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The record changed while the request ran.");
        }

        return await AnswerAsync(request, ScimHttpStatusCodes.Ok, outcome, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Parses a customer record or merge patch, which must be one JSON object. A merge patch that is no object
    ///     would replace the whole record by a value that is no record (RFC 7396 section 2).
    /// </summary>
    private static JsonDocument ReadRecord(
        ReadOnlyMemory<byte> body,
        bool mergePatch
    )
    {
        // WHY: The parser accepts ill-formed UTF-8 inside a string and the value would be stored altered; exchanged
        // JSON must be UTF-8.
        // https://www.rfc-editor.org/rfc/rfc8259#section-8.1
        if (!Utf8.IsValid(body.Span))
        {
            throw Invalid("The body is not well-formed UTF-8.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw Invalid("The body is not valid JSON.");
        }

        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            document.Dispose();

            // WHY: A merge patch that is no object is a valid patch whose result the record format cannot hold.
            // https://www.rfc-editor.org/rfc/rfc5789#section-2.2
            throw mergePatch
                ? new ScimProtocolException(
                    ScimHttpStatusCodes.UnprocessableContent,
                    null,
                    "The merge patch replaces the whole record by a value that is no JSON object.")
                : Invalid("The body must be one JSON object.");
        }

        return document;
    }

    /// <summary>Requires a key field the document sets to name the addressed key.</summary>
    private static void CheckKey(
        ScimRestRequest request,
        JsonElement document,
        bool replacement
    )
    {
        var effect = ScimMergePatch.Read(document, request.Resource.KeyField, out var value, true);
        if ((effect == ScimMergePatch.Effect.Removed && !replacement)
            || (effect == ScimMergePatch.Effect.Set
                && (value.ValueKind != JsonValueKind.String || !value.ValueEquals(request.Key))))
        {
            throw Invalid("The key field must name the addressed key.");
        }
    }

    private static ScimProtocolException Missing() => new(ScimHttpStatusCodes.NotFound, null, "Record not found.");

    private static ScimProtocolException Invalid(
        string detail
    ) => new(ScimHttpStatusCodes.BadRequest, ScimErrorKeywords.InvalidValue, detail);

    /// <summary>
    ///     A change of an existing resource and the SCIM conditions that bind it to the evaluated version.
    /// </summary>
    private sealed record Change(
        string Id,
        ScimConditionFields Bound,
        bool Replacement,
        Func<string, string, bool> CanReadField
    );
}
