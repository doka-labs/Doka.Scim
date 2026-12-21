namespace Doka.Scim.Protocol.Rest;

internal static partial class ScimRestOperation
{
    /// <summary>
    ///     Evaluates the request conditions against the customer record before the body is processed, and returns
    ///     the SCIM condition that binds the write to the evaluated version of the resource.
    /// </summary>
    /// <remarks>
    ///     The conditions compare the validator of the customer record, which changes with every change of the record,
    ///     including a changed key of a group member. A record that does not exist has no representation, so
    /// <c>If-Match: *</c> fails and <c>If-None-Match: *</c> holds for it. Without conditions the write runs
    ///     unconditioned.
    /// </remarks>
    private static async Task<ScimConditionFields> CheckConditionsAsync(
        ScimRestRequest request,
        string? id,
        bool requireIfMatch,
        CancellationToken cancellationToken
    )
    {
        var conditions = request.Conditions;

        // WHY: If-Modified-Since applies to reads only, so it alone neither reads the record nor binds the write.
        if (conditions is { IfMatch: null, IfNoneMatch: null, IfUnmodifiedSince: null }
            || id is null)
        {
            Evaluate(request, null, requireIfMatch && id is not null);

            return ScimConditionFields.None;
        }

        var current = await ReadCurrentAsync(request, id, cancellationToken)
            .ConfigureAwait(false);

        Evaluate(request, current, requireIfMatch);

        // WHY: The conditions held for the version just read; the write fails with 412 when the resource changed
        // since, so no body check that ran in between acts on a newer version.
        return new ScimConditionFields([current.ScimTag], null, null, null);
    }

    /// <summary>Reads the current customer record of a resource and the SCIM version it renders.</summary>
    private static async Task<Current> ReadCurrentAsync(
        ScimRestRequest request,
        string id,
        CancellationToken cancellationToken
    )
    {
        var outcome = await RunAsync(request, request.Resource.Type, ScimHttpMethods.Get, id, null, cancellationToken)
            .ConfigureAwait(false);

        var answer = await AnswerAsync(request, ScimHttpStatusCodes.Ok, outcome, cancellationToken)
            .ConfigureAwait(false);

        var tag = outcome.Representation?.EntityTag
            ?? throw new InvalidOperationException("A read returns the representation it rendered.");

        // WHY: The member keys of a group record change with the member users, which the modification time of the
        // group does not cover; without a time that covers every change, date conditions do not apply.
        return new Current(
            answer,
            tag,
            request.Resource.MemberKeysField.IsEmpty
                ? outcome.LastModified
                : null);
    }

    /// <summary>
    ///     Evaluates the request conditions for the request method against the current record, or against a
    ///     missing record, and returns 304 for a read; a failed condition of any other method throws.
    /// </summary>
    private static int? Evaluate(
        ScimRestRequest request,
        Current? current,
        bool requireIfMatch
    )
    {
        var status = ScimHttpPreconditions
            .Parse(request.Conditions, Clock(request))
            .Evaluate(
                request.Method,
                current is not null,
                current?.Answer.EntityTag,
                current?.LastModified,
                requireIfMatch);

        return status is null or ScimHttpStatusCodes.NotModified
            ? status
            : throw new ScimProtocolException(status.Value, null, "A request precondition was not met.");
    }

    private static TimeProvider Clock(
        ScimRestRequest request
    ) => request
            .Context(ScimHttpMethods.Get)
            .Services
            .GetService<TimeProvider>()
        ?? TimeProvider.System;

    /// <summary>
    ///     Returns the modification time an answer may carry: none for a group record, whose member keys change
    ///     without it.
    /// </summary>
    private static DateTimeOffset? LastModifiedToSend(
        ScimRestRequest request,
        DateTimeOffset? modified
    ) => request.Resource.MemberKeysField.IsEmpty
        ? modified
        : null;

    /// <summary>
    ///     Dates an answer that carries a modification time with one reading of the clock, and caps the modification
    ///     time at that date.
    /// </summary>
    /// <remarks>
    ///     WHY: A Last-Modified date must not be later than the Date of the message; the transport caches its own
    ///     Date per second, so only a Date from the same reading keeps the cap exact.
    ///     https://www.rfc-editor.org/rfc/rfc9110#section-8.8.2.1
    /// </remarks>
    private static ScimRestOutcome Dated(
        ScimRestRequest request,
        ScimRestOutcome outcome
    )
    {
        if (outcome.LastModified is not { } modified)
        {
            return outcome;
        }

        var now = Clock(request)
            .GetUtcNow();

        return outcome with
        {
            Date = now,
            LastModified = modified > now
                ? now
                : modified,
        };
    }

    /// <summary>Derives the strong entity tag of a customer record from its bytes.</summary>
    private static string EntityTag(
        byte[] body
    ) => "\"" + Convert.ToHexStringLower(SHA256.HashData(body)) + "\"";

    /// <summary>The current customer record, the SCIM entity tag it renders and its modification time.</summary>
    private sealed record Current(
        ScimRestOutcome Answer,
        string ScimTag,
        DateTimeOffset? LastModified
    );
}
