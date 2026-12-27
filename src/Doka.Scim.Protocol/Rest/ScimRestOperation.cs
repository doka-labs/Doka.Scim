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
            if (!ScimHttpMethods.IsRecognized(request.Method))
            {
                return ScimRestProblem.Create(ScimHttpStatusCodes.NotImplemented, "Unknown method.");
            }

            if (request.Query is { } query)
            {
                return await ListAsync(request, query, cancellationToken)
                    .ConfigureAwait(false);
            }

            return Dated(
                request,
                request.Method switch
                {
                    ScimHttpMethods.Get or ScimHttpMethods.Head => await ReadAsync(request, cancellationToken)
                        .ConfigureAwait(false),
                    ScimHttpMethods.Put => await WriteAsync(request, ReplaceAsync, cancellationToken)
                        .ConfigureAwait(false),
                    ScimHttpMethods.Patch => await WriteAsync(request, MergeAsync, cancellationToken)
                        .ConfigureAwait(false),
                    ScimHttpMethods.Delete => await WriteAsync(request, DeleteAsync, cancellationToken)
                        .ConfigureAwait(false),
                    ScimHttpMethods.Options => await OptionsAsync(request, cancellationToken)
                        .ConfigureAwait(false),
                    ScimHttpMethods.Post => await ScimRestIdempotency
                        .RunAsync(request, CreationScopeAsync, CreateAsync, cancellationToken)
                        .ConfigureAwait(false),
                    _ => await NotAllowedAsync(request, cancellationToken)
                        .ConfigureAwait(false),
                });
        }

        // WHY: The host answers an internal error, because only it knows the correlation ID that the advice names.
        catch (ScimProtocolException error) when (error.Status != ScimHttpStatusCodes.InternalServerError
            && !request.ResponseStarted())
        {
            return ScimRestProblem.From(error, request.Channel);
        }
    }

    /// <summary>
    ///     Runs a write whose method needs no idempotency key, at most once when the request carries one.
    /// </summary>
    private static Task<ScimRestOutcome> WriteAsync(
        ScimRestRequest request,
        Func<ScimRestRequest, CancellationToken, Task<ScimRestOutcome>> write,
        CancellationToken cancellationToken
    ) => request.IdempotencyKey is null
        ? write(request, cancellationToken)
        : ScimRestIdempotency.RunAsync(request, AddressedScopeAsync, write, cancellationToken);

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
        // that may POST; otherwise the creation answers 404. Both checks run before the body is read.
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
            .BodyAsync(cancellationToken)
            .ConfigureAwait(false);

        var answer = id is null
            ? await CreateOrReplaceAsync(request, body, cancellationToken)
                .ConfigureAwait(false)
            : await ChangeAsync(request, new Change(id, bound, true, access), body, cancellationToken)
                .ConfigureAwait(false);

        return WithoutValidators(answer);
    }

    /// <summary>Removes the validators from the answer to a PUT.</summary>
    /// <remarks>
    ///     WHY: The stored record is a transformation of the customer record the PUT carried, so a validator would
    ///     claim that the client already holds the new representation.
    ///     https://www.rfc-editor.org/rfc/rfc9110#section-9.3.4
    /// </remarks>
    private static ScimRestOutcome WithoutValidators(
        ScimRestOutcome answer
    ) => answer with
    {
        EntityTag = null,
        LastModified = null,
    };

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
            .BodyAsync(cancellationToken)
            .ConfigureAwait(false);

        return await ChangeAsync(request, new Change(id, bound, false, access), body, cancellationToken)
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
                conditions: bound,
                keys: Binding(request, id, []))
            .ConfigureAwait(false);

        return new ScimRestOutcome { Status = ScimHttpStatusCodes.NoContent };
    }

    /// <summary>
    ///     Changes the selected resource: a replacement of its record runs as a SCIM PUT, a merge patch as a SCIM
    ///     PATCH of the fields it names.
    /// </summary>
    /// <remarks>
    ///     A record holds only the mapped fields, so the SCIM PUT replaces those and carries every other attribute of
    ///     the stored resource over. It runs with the semantics of the channel: an attribute the channel cannot write
    ///     keeps its value, and an attribute the channel cannot see is ignored. A merge patch that sets a field the
    ///     channel can neither read nor write is refused as a whole (ADR D-054).
    /// </remarks>
    private static async Task<ScimRestOutcome> ChangeAsync(
        ScimRestRequest request,
        Change change,
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken
    )
    {
        using var record = ReadRecord(body, !change.Replacement);
        try
        {
            return await ChangeRecordAsync(
                    request,
                    change,
                    ScimJsonInput.ValidateImportObject(record.RootElement),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (IsInvalidRow(error))
        {
            throw ScimRestProblemException.InvalidRow(error.Message, error.ScimType);
        }
    }

    /// <summary>Gets whether the mapping or the SCIM write refused the content of a well-formed record.</summary>
    /// <remarks>
    ///     WHY: SCIM answers such content with 400. The REST channel answers 422, because the body is the JSON object
    ///     the media type promises and only its content cannot be processed.
    ///     https://www.rfc-editor.org/rfc/rfc9110#section-15.5.21
    /// </remarks>
    private static bool IsInvalidRow(
        ScimProtocolException error
    ) => error.Status == ScimHttpStatusCodes.BadRequest && error is not ScimRestProblemException;

    private static async Task<ScimRestOutcome> ChangeRecordAsync(
        ScimRestRequest request,
        Change change,
        JsonElement root,
        CancellationToken cancellationToken
    )
    {
        var (id, _, replacement, access) = change;
        var resource = request.Resource;
        CheckKey(request, root, replacement);
        resource.Shape.Require(root);
        JsonObject? replaced = null;
        Stored? stored = null;
        var hidesMembers = false;
        var operations = new JsonArray();
        if (replacement)
        {
            stored = await ReadReplacedAsync(request, id, access.CanReadField, cancellationToken)
                .ConfigureAwait(false);

            replaced = resource.Map.Replace(stored.Resource, resource.Map.CreateResource(root, true));
            resource.Key.Set(replaced, resource.Type, request.Key);
        }
        else
        {
            var fields = ScimRestFieldAccess.For(resource, access);
            hidesMembers = HidesMembers(resource, root, fields);
            resource.Map.AddOperations(root, false, operations, fields);
        }

        var members = hidesMembers
            ? new Members(null, [], change.Bound, false)
            : await JoinMembersAsync(request, root, change, stored, cancellationToken)
                .ConfigureAwait(false);

        if (members.List is { } list)
        {
            if (replaced is not null)
            {
                replaced[ScimAttributeNames.Members] = list;
            }
            else
            {
                operations.Add(
                    new JsonObject
                    {
                        [ScimMessageMembers.Op] = ScimPatchOperations.Replace,
                        [ScimMessageMembers.Path] = ScimAttributeNames.Members,
                        [ScimMessageMembers.Value] = list,
                    });
            }
        }

        if (replaced is null
            && operations.Count == 0)
        {
            // WHY: The conditions were evaluated for the PATCH already; the unchanged record answers like a write.
            var current = await ReadCurrentAsync(request, id, cancellationToken)
                .ConfigureAwait(false);

            // WHY: No write checks the key here, so it is resolved again after the read. The key may have moved while
            // the body arrived, and the answer must not confirm a record it no longer addresses.
            return await ResolveAsync(request, resource, request.Key, cancellationToken)
                .ConfigureAwait(false) == id
                    ? current.Answer
                    : throw Moved(request);
        }

        var write = replaced
            ?? new JsonObject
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
                    replaced is null
                        ? ScimHttpMethods.Patch
                        : ScimHttpMethods.Put,
                    id,
                    JsonSerializer.SerializeToUtf8Bytes(write),
                    cancellationToken,
                    conditions: members.Bound,
                    kept: Kept(resource, replacement),
                    keys: Binding(request, id, members.Keys))
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (members.DetectsConflicts
            && error.Status == ScimHttpStatusCodes.PreconditionFailed)
        {
            // WHY: 412 names a failed precondition of the client, which this request did not send.
            throw ScimRestProblemException.ConcurrentChange();
        }

        return await AnswerAsync(request, ScimHttpStatusCodes.Ok, outcome, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Reads the member keys a Group record sets and joins the members the format cannot name, or returns no list
    ///     when the record leaves the members as they are.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="root">The customer record or merge patch.</param>
    /// <param name="change">The change.</param>
    /// <param name="stored">The stored resource a replacement carries over, or null for a merge patch.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    private static async Task<Members> JoinMembersAsync(
        ScimRestRequest request,
        JsonElement root,
        Change change,
        Stored? stored,
        CancellationToken cancellationToken
    )
    {
        var (members, keys) = await ReadMembersAsync(request, root, change.Replacement, cancellationToken)
            .ConfigureAwait(false);

        if (members is null
            && stored is null)
        {
            return new Members(null, [], change.Bound, false);
        }

        var read = stored
            ?? await ReadStoredAsync(request, change.Id, cancellationToken)
                .ConfigureAwait(false);

        if (members is not null)
        {
            foreach (var member in HiddenMembers(read.Resource))
            {
                members.Add(member);
            }
        }

        // WHY: The write carries values of the stored resource over, so a write without a condition of the client is
        // bound to the version read; a change in between is a conflicting modification.
        // https://www.rfc-editor.org/rfc/rfc5789#section-2.2
        return change.Bound == ScimConditionFields.None
            ? new Members(members, keys, new ScimConditionFields([read.ScimTag], null, null, null), true)
            : new Members(members, keys, change.Bound, false);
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
            throw ScimRestProblemException.MalformedBody("The body is not well-formed UTF-8.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw ScimRestProblemException.MalformedBody("The body is not valid JSON.");
        }

        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            document.Dispose();

            // WHY: A merge patch that is no object is a valid patch whose result the record format cannot hold.
            // https://www.rfc-editor.org/rfc/rfc5789#section-2.2
            throw mergePatch
                ? ScimRestProblemException.InvalidRow(
                    "The merge patch replaces the whole record by a value that is no JSON object.")
                : ScimRestProblemException.MalformedBody("The body must be one JSON object.");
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
        if (effect == ScimMergePatch.Effect.Removed
            && !replacement)
        {
            throw ScimRestProblemException.MissingKey();
        }

        if (effect == ScimMergePatch.Effect.Set
            && (value.ValueKind != JsonValueKind.String || !value.ValueEquals(request.Key)))
        {
            throw ScimRestProblemException.InvalidRow("The key field must name the addressed key.");
        }
    }

    /// <summary>
    ///     Gets whether the members of a Group do not exist for the channel, and refuses a patch that sets them.
    /// </summary>
    private static bool HidesMembers(
        ScimRestResource resource,
        JsonElement patch,
        ScimRestFieldAccess fields
    )
    {
        if (resource.MemberKeysField.IsEmpty
            || fields.Exists(resource.Type.BaseSchema.Id, ScimAttributeNames.Members))
        {
            return false;
        }

        return ScimMergePatch.Read(patch, resource.MemberKeysField, out _, true) == ScimMergePatch.Effect.Set
            ? throw ScimRestRecordShape.Unheld()
            : true;
    }

    private static ScimProtocolException Missing() => new(ScimHttpStatusCodes.NotFound, null, "Record not found.");

    /// <summary>
    ///     A change of an existing resource and the SCIM conditions that bind it to the evaluated version.
    /// </summary>
    private sealed record Change(
        string Id,
        ScimConditionFields Bound,
        bool Replacement,
        ScimProvisioningAccess Access
    );

    /// <summary>
    ///     The members a write sets, or no list when it leaves them, and the SCIM conditions that bind the write.
    /// </summary>
    /// <param name="List">The members, or null when the write leaves them as they are.</param>
    /// <param name="Keys">The keys that selected the members.</param>
    /// <param name="Bound">The SCIM conditions of the write.</param>
    /// <param name="DetectsConflicts">
    ///     Whether the conditions bind the write to the version of the joined members because the client sent none.
    /// </param>
    private sealed record Members(
        JsonArray? List,
        IReadOnlyList<ScimKeyExpectation> Keys,
        ScimConditionFields Bound,
        bool DetectsConflicts
    );
}
