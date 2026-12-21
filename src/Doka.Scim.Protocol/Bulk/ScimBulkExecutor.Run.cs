namespace Doka.Scim.Protocol.Bulk;

public static partial class ScimBulkExecutor
{
    /// <summary>Holds the prepared operations, their completion order and the response rows of one execution.</summary>
    /// <remarks>
    ///     WHY: A class: the run is shared by awaiting steps, so its state cannot live in a stack-bound struct.
    /// </remarks>
    private sealed partial class BulkRun
    {
        private readonly Func<ScimBulkCommand, CancellationToken, Task<ScimBulkOutcome>> _dispatch;
        private readonly IScimBulkExecution? _execution;
        private readonly bool _includeSuccessResponses;
        private readonly Dictionary<string, Work> _producers;
        private readonly ScimBulkRequest _request;
        private readonly string _root;
        private readonly JsonArray _rows;
        private readonly Stack<Work> _stack = new();
        private readonly HashSet<Work> _visiting = [];
        private int _errors;

        internal BulkRun(
            ScimBulkRequest request,
            IReadOnlyList<ScimResourceTypeDefinition> resourceTypes,
            string root,
            ScimFilterLimits? filterLimits,
            bool includeSuccessResponses,
            Func<ScimBulkCommand, CancellationToken, Task<ScimBulkOutcome>> dispatch,
            IScimBulkExecution? execution
        )
        {
            _request = request;
            _dispatch = dispatch;
            _execution = execution;
            _root = root;
            _includeSuccessResponses = includeSuccessResponses;
            var limits = filterLimits ?? new ScimFilterLimits();
            Prepared = request
                .Entries
                .Select((entry, index) => Prepare(entry, index, resourceTypes, limits, request.MaximumJsonDepth))

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            ResolveComponents(Prepared);
            _producers = Prepared
                .Where(w => w.Entry is { Method: ScimHttpMethods.Post, BulkId: not null })
                .ToDictionary(w => w.ProducerId, StringComparer.Ordinal);

            // WHY: Each prepared operation owns the response row at its index; the rows start as placeholders that
            // the operations fill in any order, which a collection expression could only build by a spread.
            // ReSharper disable once UseCollectionExpression
            _rows = new JsonArray(new JsonNode?[Prepared.Length]);
        }

        /// <summary>Gets the prepared operations in request order.</summary>
        internal Work[] Prepared { get; }

        /// <summary>Gets the targets of the completed creates by bulkId.</summary>
        private Dictionary<string, ScimBulkTarget> Created { get; } = new(StringComparer.Ordinal);

        internal void Start(
            Work first
        )
        {
            _stack.Push(first);
            _visiting.Add(first);
        }

        internal bool TryPeek(
            [NotNullWhen(true)] out Work? item
        ) => _stack.TryPeek(out item);

        /// <summary>Removes a completed operation from the stack.</summary>
        /// <returns>True when the operation was already complete.</returns>
        internal bool TryRetire(
            Work item
        )
        {
            if (item.Result is null)
            {
                return false;
            }

            _stack.Pop();
            _visiting.Remove(item);

            return true;
        }

        /// <summary>Fails the operation when the error threshold has been reached.</summary>
        /// <returns>True when the threshold has been reached.</returns>
        internal bool ApplyThreshold(
            Work item
        )
        {
            var thresholdReached = _request.FailOnErrors is > 0 && _errors >= _request.FailOnErrors.Value;
            if (thresholdReached)
            {
                item.Error = new ScimProtocolException(
                    ScimHttpStatusCodes.FailedDependency,
                    null,
                    "The Bulk error threshold was reached before this operation.");
            }

            return thresholdReached;
        }

        /// <summary>Schedules the producer of the next unresolved dependency before the operation itself.</summary>
        /// <returns>True when a producer was scheduled and the operation must be visited again.</returns>
        internal bool ScheduleDependency(
            Work item
        )
        {
            if (item.Error is not null)
            {
                return false;
            }

            while (item.NextDependency < item.Dependencies.Length)
            {
                var dependency = item.Dependencies[item.NextDependency];
                if (Created.ContainsKey(dependency))
                {
                    item.NextDependency++;
                    continue;
                }

                if (!_producers.TryGetValue(dependency, out var producer)
                    || producer.Result is not null)
                {
                    item.Error = new ScimProtocolException(
                        ScimHttpStatusCodes.BadRequest,
                        ScimErrorKeywords.InvalidValue,
                        "A bulkId reference could not be resolved.");

                    return false;
                }

                if (!_visiting.Add(producer))
                {
                    throw new InvalidOperationException("The Bulk dependency component was not condensed.");
                }

                _stack.Push(producer);

                return true;
            }

            return false;
        }

        private ScimBulkCycleCommand[] CycleCommands(
            Work item,
            Work[] component
        )
        {
            var reservations = item.Dependencies.ToDictionary(
                idValue => idValue,
                idValue => Created[idValue],
                StringComparer.Ordinal);

            foreach (var member in component)
            {
                reservations.Add(member.ProducerId, Reservation(_request, _root, member));
            }

            return component
                .Select(member => new ScimBulkCycleCommand(
                    reservations[member.ProducerId].ResourceId,
                    member.Command(null, member.PreparedReferences.Resolve(reservations))))

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        private void CompleteCycle(
            Work[] component,
            ScimBulkCycleCommand[] commands,
            IReadOnlyList<ScimBulkOutcome> outcomes
        )
        {
            if (outcomes.Count != commands.Length
                || outcomes
                    .Where((outcome, index) => outcome.ResourceId != commands[index].ReservedId)
                    .Any())
            {
                throw new InvalidOperationException("The circular create returned different resource identities.");
            }

            for (var index = 0; index < component.Length; index++)
            {
                Complete(component[index], new ScimBulkCompletion(outcomes[index]), null);
            }
        }

        private void FailCycle(
            Work[] component,
            ScimProtocolException failure
        )
        {
            foreach (var member in component)
            {
                var error = failure is ScimBulkCycleException cause && !ReferenceEquals(member, component[cause.Index])
                    ? new ScimProtocolException(
                        ScimHttpStatusCodes.Conflict,
                        null,
                        "A mutually dependent resource could not be created.")
                    : failure;

                Complete(member, new ScimBulkCompletion(error), null);
            }
        }

        /// <summary>Resolves the operation's resource identifier and its location.</summary>
        private (string? Id, string? Location) Target(
            Work item
        )
        {
            var id = item.Id;
            if (id is not null
                && ScimBulkReferences.IsSurrogate(id))
            {
                id = Created.TryGetValue(id[7..], out var resource)
                    ? resource.ResourceId
                    : null;
            }

            var location = item.Type is not null && id is not null
                ? ScimServiceBase.ResourceLocation(_root, item.Type, id)
                : null;

            return (id, location);
        }

        /// <summary>Returns the adjacent independent operation that may run as a pair with the current one.</summary>
        private Work? PairCandidate(
            Work item,
            Work first
        )
        {
            if (_request.FailOnErrors is null or 0
                && ReferenceEquals(item, first)
                && item.Index + 1 < Prepared.Length
                && Prepared[item.Index + 1] is
                    { Result: null, Error: null, Component: null, Dependencies.Length: 0 } next)
            {
                return next;
            }

            return null;
        }

        private void CompletePair(
            Work item,
            Work next,
            ScimBulkPair pair,
            string? location
        )
        {
            Complete(item, pair.First, location);
            Complete(
                next,
                pair.Second,
                next.Id is null
                    ? null
                    : ScimServiceBase.ResourceLocation(_root, next.ResolvedType, next.Id));
        }

        private void Complete(
            Work item,
            ScimBulkCompletion completion,
            string? location
        )
        {
            if (completion.Error is { } failure)
            {
                CompleteFailure(item, failure, location);
            }
            else if (completion.Outcome is { } outcome)
            {
                CompleteSuccess(item, outcome, location);
            }
            else
            {
                throw new InvalidOperationException("A Bulk completion carries neither an outcome nor an error.");
            }

            _rows[item.Index] = item.Result;
        }

        internal JsonObject Response() => new()
        {
            [ScimAttributeNames.Schemas] = new JsonArray(ScimMessageUris.BulkResponse),
            [ScimMessageMembers.Operations] = _rows,
        };

        // WHY: RFC 7644 section 3.7.3 gives every operation result that is no success a response, and section 3.12
        // lists 308 among the statuses of its message, so the redirect of a subject alias carries one.
        // https://www.rfc-editor.org/rfc/rfc7644#section-3.7.3
        private static JsonObject RedirectMessage() => new()
        {
            [ScimAttributeNames.Schemas] = new JsonArray(ScimMessageUris.Error),
            [ScimMessageMembers.Status] =
                ScimHttpStatusCodes.PermanentRedirect.ToString(CultureInfo.InvariantCulture),
            [ScimMessageMembers.Detail] = "The subject alias resolves to the permanent location of its resource.",
        };

        private void CompleteFailure(
            Work item,
            ScimProtocolException failure,
            string? location
        )
        {
            var body = new JsonObject
            {
                [ScimAttributeNames.Schemas] = new JsonArray(ScimMessageUris.Error),
                [ScimMessageMembers.Status] = failure.Status.ToString(CultureInfo.InvariantCulture),
                [ScimMessageMembers.Detail] = failure.Message,
            };

            if (failure.ScimType is not null)
            {
                body[ScimMessageMembers.ScimType] = failure.ScimType;
            }

            item.Result = BuildResult(
                item.Entry,
                failure.Status,
                item.Entry.Method == ScimHttpMethods.Post
                    ? null
                    : item.Entry.IsSubjectAlias
                        ? SubjectAliasLocation()
                        : location ?? AddressedLocation(item.Entry),
                null,
                body);

            _errors++;
        }

        // WHY: RFC 7644 section 3.7.3 requires a location for every operation except a failed POST. When the
        // operation's type or id cannot be resolved, the endpoint the client addressed is that location; an
        // operation without a readable method may be a POST and gets none.
        // https://www.rfc-editor.org/rfc/rfc7644#section-3.7.3
        // WHY: A failed subject alias operation keeps the address the client sent, /Me, as its location. It meets
        // the location RFC 7644 section 3.7.3 requires without disclosing a resource the caller may no longer be
        // bound to; the response release replaces it with the permanent location where that is still permitted.
        // https://www.rfc-editor.org/rfc/rfc7644#section-3.7.3
        private string SubjectAliasLocation() => _root.TrimEnd('/') + "/Me";

        private string? AddressedLocation(
            ScimBulkRequest.Entry entry
        ) => entry is
            {
                Method: ScimHttpMethods.Put or ScimHttpMethods.Patch or ScimHttpMethods.Delete,
                Path: { } path,
            }
            && ScimBulkRequest.IsServicePath(path)
            && Uri.TryCreate(_root.TrimEnd('/') + path, UriKind.Absolute, out var location)
                ? location.AbsoluteUri
                : null;

        private void CompleteSuccess(
            Work item,
            ScimBulkOutcome outcome,
            string? location
        )
        {
            var subjectRedirect = item.Entry.IsSubjectAlias
                && outcome.Status == ScimHttpStatusCodes.PermanentRedirect
                && outcome.Location == location
                && outcome.Response is null
                && outcome.Version is null;

            if ((!subjectRedirect && outcome.Status is < ScimHttpStatusCodes.Ok or > 299)
                || outcome.Location is null
                || (item.Entry.Method == ScimHttpMethods.Post && string.IsNullOrEmpty(outcome.ResourceId)))
            {
                throw new InvalidOperationException("The resource dispatcher returned an incomplete committed result.");
            }

            var response = subjectRedirect
                ? RedirectMessage()
                : _includeSuccessResponses
                && outcome.Status != ScimHttpStatusCodes.NoContent
                && item.Entry.Method != ScimHttpMethods.Delete
                && outcome.Response is { } body
                    ? CopyResponse(body)
                    : null;

            item.Result = BuildResult(item.Entry, outcome.Status, outcome.Location, outcome.Version, response);
            if (item.Entry.Method == ScimHttpMethods.Post
                && outcome.ResourceId is { } resourceId)
            {
                Created.Add(item.ProducerId, new ScimBulkTarget(resourceId, outcome.Location));
            }
        }
    }
}
