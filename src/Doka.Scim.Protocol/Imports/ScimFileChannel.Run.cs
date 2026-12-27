namespace Doka.Scim.Protocol.Importing;

public sealed partial class ScimFileChannel
{
    private const string MediaType = "application/scim+json";

    /// <summary>One run of the file: the channel, its role, the SCIM operations and the results so far.</summary>
    private sealed partial class Run
    {
        // WHY: A file has no request target; only a search grant of the channel bounds its key searches.
        private const int RequestTargetBytes = int.MaxValue;

        private readonly ScimChannelCalls _calls;
        private readonly ScimFileChannel _channel;
        private readonly Guid _correlation = Guid.NewGuid();
        private readonly ScimFileRunHost _host;
        private readonly ScimAccessTrail _trail;
        private ScimAccessEvidence _evidence = new();
        private (string Tenant, string Source) _inventory = (string.Empty, string.Empty);

        internal Run(
            ScimFileChannel channel,
            ScimFileRunHost host,
            Role role,
            ScimSourceSyncMode mode
        )
        {
            _channel = channel;
            _host = host;
            _trail = ScimAccessTrail.Of(host.Services);
            RunRole = role;
            Complete = mode == ScimSourceSyncMode.Complete;
            var limits = new ScimBodyLimits(
                host.MaximumJsonDepth,
                ScimPatchParser.DefaultMaximumOperations,
                new ScimFilterLimits());

            _calls = new ScimChannelCalls(
                CreateContext,
                () => host.Admission,
                _ => limits,
                RequestTargetBytes,
                () => false);
        }

        /// <summary>Gets whether the file is the complete state of the channel.</summary>
        internal bool Complete { get; }

        /// <summary>Gets the ids of the operations the run committed so far.</summary>
        private HashSet<string> Operations { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets the outcome of every record and of every removed or cleared resource so far.</summary>
        internal List<ScimSourceSyncResult> Results { get; } = [];

        private Role RunRole { get; }

        /// <summary>Gets or sets the write of the current record, or null outside of a write.</summary>
        private ScimFileWrite? Write { get; set; }

        private ScimOperationContext CreateContext(
            string method
        )
        {
            var context = new ScimOperationContext(_host.Caller, _host.Services, method)
            {
                Catalog = _host.Catalog,
                ChannelId = _channel.ChannelId,
                RunAdmitted = true,
                Input = ScimChannelKind.File,
            };

            context.Set(_evidence);

            return context;
        }

        /// <summary>Runs one operation of the file and audits it under the id of the run.</summary>
        private Task<TResult> ObserveAsync<TResult>(
            string operation,
            Func<Task<TResult>> run,
            CancellationToken cancellationToken
        )
        {
            _evidence = new ScimAccessEvidence();
            var call = new ScimAccessCall(
                ScimAccessOrigin.File,
                _correlation,
                operation,
                _host.Caller.Identities.Any(identity => identity.IsAuthenticated));

            return _trail.ObserveAsync(call, _evidence, run, cancellationToken);
        }

        /// <summary>Runs one SCIM operation on a resource of the run.</summary>
        private async Task<ScimResourceOperationOutcome> ExecuteAsync(
            ScimResourceTypeDefinition type,
            string method,
            string? id,
            JsonNode? body,
            CancellationToken cancellationToken,
            ScimConditionFields? conditions = null,
            string? creationClaim = null,
            ScimKeptValues? keptValues = null,
            ScimKeyBinding? keyBinding = null,
            ScimOwnFields? ownFields = null
        )
        {
            var bytes = body is null
                ? ReadOnlyMemory<byte>.Empty
                : JsonSerializer.SerializeToUtf8Bytes(body);

            var request = new ScimResourceOperationRequest
            {
                Type = type,
                Id = id,
                MediaType = MediaType,
                Conditions = conditions ?? ScimConditionFields.None,
                Admission = _host.Admission,
                BodyLimits = _calls.BodyLimits,
                ReadSelection = () => (null, null),
                ReadBodyAsync = _ => Task.FromResult(bytes),
                ResponseStarted = _calls.ResponseStarted,
                CreationClaim = creationClaim,
                KeptValues = keptValues,
                KeyBinding = keyBinding,
                OwnFields = ownFields,
                FileWrite = Write,
            };

            // WHY: The store names the operation inside its transaction. Until the operation has returned its outcome
            // the name could belong to a write that was rolled back, so a failed or unchanged write keeps the name of
            // the write before it.
            var written = Write?.OperationId;
            try
            {
                var outcome = await ObserveAsync(
                        ScimAccessOperations.Of(method),
                        () => ScimResourceOperation.ExecuteAsync(CreateContext(method), request, cancellationToken),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (outcome.Write?.Unchanged == false)
                {
                    written = Write?.OperationId;
                    if (written is not null)
                    {
                        Operations.Add(written);
                    }
                }

                return outcome;
            }
            finally
            {
                Write?.OperationId = written;
            }
        }

        /// <summary>Resolves a customer key through the normal SCIM search.</summary>
        private Task<ScimKeyMatch> FindAsync(
            ScimFileResource format,
            string key,
            CancellationToken cancellationToken
        ) => ObserveAsync(
            ScimAccessOperations.Search,
            () => ScimChannelSearch.FindAsync(_calls, format.Type, format.Key, key, cancellationToken),
            cancellationToken);

        private void Add(
            ScimSourceSyncKind kind,
            long? position,
            string? id,
            ScimSourceSyncOutcome outcome,
            string? errorCode = null,
            string? operationId = null,
            int keptFields = 0
        ) => Results.Add(
            new ScimSourceSyncResult(kind, position, id, outcome)
            {
                ErrorCode = errorCode,
                OperationId = operationId,
                KeptFields = keptFields,
            });

        /// <summary>Gets whether a failed operation is a fault of the record rather than of the run.</summary>
        /// <remarks>
        ///     WHY: A 5xx answers a configuration fault or an unavailable store or service. It would fail every later
        ///     record alike, so it ends the run as an error instead of becoming a conflict of each record.
        /// </remarks>
        private static bool IsRecordFault(
            ScimProtocolException error
        ) => error.Status < ScimHttpStatusCodes.InternalServerError;

        private static ScimSourceSyncOutcome Classify(
            ScimProtocolException error
        ) => error is ScimKeyBindingException { Ambiguous: true }
            ? ScimSourceSyncOutcome.AmbiguousTarget
            : error.Status switch
            {
                ScimHttpStatusCodes.BadRequest => ScimSourceSyncOutcome.InvalidRow,

                // WHY: A field the channel may not write and a refused write of a lower rank both answer 403.
                ScimHttpStatusCodes.Forbidden => ScimSourceSyncOutcome.Denied,
                ScimHttpStatusCodes.NotFound => ScimSourceSyncOutcome.MissingTarget,
                _ => ScimSourceSyncOutcome.Conflict,
            };
    }
}
