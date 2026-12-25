namespace Doka.Scim.Protocol.Search;

internal static partial class ScimSearchOperation
{
    /// <summary>
    ///     Selects and serializes the page rows with their cursors, confirms the release, honors a condition of the
    ///     request, then publishes the cursors and confirms the release again.
    /// </summary>
    private static async Task<ScimSearchOperationOutcome> ReleasePageAsync(
        ScimOperationContext context,
        ScimSearchOperationRequest operation,
        ScimSearchRequest request,
        ScimIdentityPage page,
        (ScimSearchPosition? Position, bool Backward, int Index) start,
        Func<int, JsonObject> project,
        ScimSearchOptions options,
        bool referenceOnly,
        ScimProvisioningScope scope,
        string binding,
        string revision,
        int tokenBudget,
        Func<ScimSearchCursors> cursors,
        ScimOperationBudget budget,
        Func<CancellationToken, Task> verifyRelease
    )
    {
        var selected = SelectRows(page, start.Backward, project, options.PageByteTarget, budget);
        var (forward, previous, response) = Compose(
            request,
            page,
            start,
            options,
            selected,
            (position, reverse, index) => cursors()
                .Prepare(
                    scope,
                    binding,
                    revision,
                    position,
                    reverse,
                    options.CursorLifetime,
                    tokenBudget,
                    referenceOnly,
                    request,
                    index));

        budget.CheckReadCompleted();
        await verifyRelease(budget.Token)
            .ConfigureAwait(false);

        budget.CheckReadCompleted();
        if (IsNotModified(context, operation))
        {
            return new ScimSearchOperationOutcome { Answer = ScimSearchOperationAnswer.NotModified };
        }

        var cancellationToken = budget.Token;
        if (forward is not null)
        {
            await cursors()
                .PublishAsync(scope, forward, cancellationToken)
                .ConfigureAwait(false);
        }

        if (previous is not null)
        {
            await cursors()
                .PublishAsync(scope, previous, cancellationToken)
                .ConfigureAwait(false);
        }

        if (forward is not null
            || previous is not null)
        {
            await verifyRelease(budget.Token)
                .ConfigureAwait(false);
        }

        budget.CheckReadCompleted();

        return new ScimSearchOperationOutcome
        {
            Answer = ScimSearchOperationAnswer.Page,
            Body = response,
        };
    }

    /// <summary>
    ///     Evaluates the conditions of an untagged read. Returns whether the client's copy is current; a failed or
    ///     malformed condition ends the search with its error.
    /// </summary>
    private static bool IsNotModified(
        ScimOperationContext context,
        ScimSearchOperationRequest operation
    ) => context.Method is ScimHttpMethods.Get or ScimHttpMethods.Head
        && ScimHttpPreconditions.IsCollectionNotModified(
            operation.Conditions,
            context.Services.GetService<TimeProvider>() ?? TimeProvider.System,
            context.Method);

    /// <summary>
    ///     Projects the rows of the page in response order until their serialized size reaches the page byte
    ///     target, keeping at least one row.
    /// </summary>
    private static List<(JsonObject Row, int Bytes)> SelectRows(
        ScimIdentityPage page,
        bool backward,
        Func<int, JsonObject> project,
        int? target,
        ScimOperationBudget budget
    )
    {
        var length = page.Resources.Count;
        List<(JsonObject Row, int Bytes)> selected = [];
        long resourceBytes = 0;
        for (var index = 0; index < length; index++)
        {
            budget.Token.ThrowIfCancellationRequested();
            var row = project(
                backward
                    ? length - 1 - index
                    : index);

            var bytes = length > 1 && target.HasValue
                ? JsonSerializer.SerializeToUtf8Bytes(row)
                    .Length
                : 0;

            if (index != 0
                && resourceBytes + bytes > target)
            {
                break;
            }

            resourceBytes += bytes;
            selected.Add((row, bytes));
            if (resourceBytes >= target)
            {
                break;
            }
        }

        return selected;
    }

    /// <summary>
    ///     Serializes the list response with its cursors, dropping rows from the end until the response fits the
    ///     page byte target or a single row remains.
    /// </summary>

    // WHY: Every round rewrites the same output object, and the cursors, the start index and the byte count of a round
    // depend on each other. A split would only pass that state around.
    private static (ScimSearchCursors.Prepared? Forward, ScimSearchCursors.Prepared? Previous, byte[] Response) Compose(
        ScimSearchRequest request,
        ScimIdentityPage page,
        (ScimSearchPosition? Position, bool Backward, int Index) origin,
        ScimSearchOptions options,
        List<(JsonObject Row, int Bytes)> selected,
        Func<ScimSearchPosition?, bool, int, ScimSearchCursors.Prepared> prepare
    )
    {
        var (position, backward, boundary) = origin;
        var continuing = position is not null;
        var target = options.PageByteTarget;
        var length = page.Resources.Count;
        var rows = new JsonArray();
        var cursor = request.Method == ScimPaginationMethod.Cursor;
        var output = new JsonObject
        {
            [ScimAttributeNames.Schemas] = new JsonArray(ScimMessageUris.ListResponse),
            [ScimMessageMembers.Resources] = rows,
        };

        if (page.TotalResults is { } total)
        {
            output[ScimMessageMembers.TotalResults] = total;
        }

        if (!cursor)
        {
            output[ScimMessageMembers.StartIndex] =
                JsonNode.Parse(request.StartIndex.ToString(CultureInfo.InvariantCulture));
        }

        ScimSearchCursors.Prepared? forward;
        ScimSearchCursors.Prepared? previous;
        byte[] response;
        do
        {
            for (var index = 0; index < selected.Count; index++)
            {
                rows.Add(
                    selected[backward
                        ? selected.Count - 1 - index
                        : index].Row);
            }

            var start = backward
                ? length - selected.Count
                : 0;

            var end = backward
                ? length
                : selected.Count;

            // WHY: RFC 7644 section 3.4.1 requires startIndex on every page of partial results, and RFC 9865 adds
            // cursors without lifting that rule. A cursor carries the index of its boundary row, so a cursor page
            // reports the index of its first row as an index page does.
            // https://www.rfc-editor.org/rfc/rfc7644#section-3.4.1
            var first = position is null
                ? 1
                : backward
                    ? Math.Max(1, boundary - selected.Count)
                    : boundary + 1;

            if (cursor)
            {
                output[ScimMessageMembers.StartIndex] = first;
            }

            var nextBoundary = !cursor || end == length
                ? page.Next
                : Boundary(page, end - 1);

            var priorBoundary = !cursor || start == 0
                ? page.Previous
                : Boundary(page, start);

            forward = (cursor, request.Count > 0) switch
            {
                (false, _) => null,
                (true, true) when nextBoundary is not null => prepare(nextBoundary, false, first + selected.Count - 1),

                // WHY: An empty backward page means that every row before the anchor is gone. The remaining matches
                // follow, so RFC 9865 section 2 requires a nextCursor, which starts at the first match.
                // https://www.rfc-editor.org/rfc/rfc9865#section-2
                (true, true) => backward && length == 0 && page.TotalResults is not 0
                    ? prepare(null, false, 0)
                    : null,

                // WHY: RFC 9865 section 2 omits nextCursor only when no further page exists. A count-only page
                // returns no rows, so its cursor keeps the position this page started from.
                // https://www.rfc-editor.org/rfc/rfc9865#section-2
                (true, false) => page.TotalResults is 0
                    ? null
                    : prepare(position, backward, boundary),
            };

            previous = options.AllowPreviousCursor
                && cursor
                && continuing
                && request.Count > 0
                && priorBoundary is not null
                    ? prepare(priorBoundary, true, first)
                    : null;

            SetToken(output, ScimMessageMembers.NextCursor, forward);
            SetToken(output, ScimMessageMembers.PreviousCursor, previous);
            output[ScimMessageMembers.ItemsPerPage] = rows.Count;
            response = JsonSerializer.SerializeToUtf8Bytes(output);
            if (rows.Count <= 1
                || target is null
                || response.Length <= target)
            {
                break;
            }

            rows.Clear();
            long overBudget = response.Length - target.Value;
            do
            {
                overBudget -= selected[^1].Bytes + 1L;
                selected.RemoveAt(selected.Count - 1);
            } while (selected.Count > 1
                && overBudget > 0);
        } while (true);

        return (forward, previous, response);
    }

    private static ScimSearchPosition Boundary(
        ScimIdentityPage page,
        int index
    ) => page.Positions is { } positions && positions.Count == page.Resources.Count
        ? positions[index]
        : throw new ScimProtocolException(
            ScimHttpStatusCodes.ServiceUnavailable,
            null,
            "The page boundary is unavailable.");

    private static void SetToken(
        JsonObject output,
        string name,
        ScimSearchCursors.Prepared? token
    )
    {
        if (token is null)
        {
            output.Remove(name);
        }
        else
        {
            output[name] = token.Token;
        }
    }
}
