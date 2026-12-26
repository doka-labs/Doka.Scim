namespace Doka.Scim.Protocol.Provisioning;

internal static partial class ScimResourceOperation
{
    private static async Task<ScimResourceOperationOutcome> WriteResourceAsync(
        ScimOperationContext context,
        ScimResourceOperationRequest request,
        ResourceChange change,
        CancellationToken cancellationToken
    )
    {
        var method = change.Method;
        var bytes = method == ScimHttpMethods.Delete
            ? default
            : await request
                .ReadBodyAsync(cancellationToken)
                .ConfigureAwait(false);

        if (method != ScimHttpMethods.Delete)
        {
            bytes = change.ApplyDuplicateAgreement(bytes);
            bytes = change.ApplyMemberAgreement(bytes);
        }

        if (await change
                .TryAcceptAsync(bytes, cancellationToken)
                .ConfigureAwait(false) is { } accepted)
        {
            return accepted;
        }

        WriteResult result;
        await using (await ScimAdmissionGuard
            .EnterAsync(context, request.Admission, cancellationToken)
            .ConfigureAwait(false))
        {
            change.Admit(bytes);
            result = await ScimOperationBudget
                .WriteAsync(context, change.CommitAsync, cancellationToken)
                .ConfigureAwait(false);
        }

        ScimOperationBudget.Complete(context);

        return new ScimResourceOperationOutcome
        {
            Answer = ScimResourceOperationAnswer.Write,
            Status = result.Status,
            Location = method == ScimHttpMethods.Post || change.Alias is not null
                ? result.Location
                : null,
            ContentLocation = result.Location,
            Representation = result.Representation,
            LastModified = result.LastModified,
            CanReadField = change.Access.CanReadField,
            Write = result,
            PatchNoContent = method == ScimHttpMethods.Patch
                && change.Access.PreferNoContentForPatch
                && change.Include is null,
        };
    }

    /// <summary>
    ///     The write of one resource: the access it is reauthorized under right before the change, the response
    ///     variant admitted with the supplied fields, and the release of the committed representation.
    /// </summary>
    private sealed partial class ResourceChange
    {
        private readonly ScimOperationContext _context;
        private readonly string[]? _exclude;
        private readonly ScimHttpPreconditions _headers;
        private readonly string? _id;
        private readonly string _mediaType;
        private readonly ScimResourceOperationRequest _request;
        private readonly IScimResourceService _service;
        private readonly ScimResourceTypeDefinition _type;
        private string? _admittedVariant;
        private ReadOnlyMemory<byte> _bytes;
        private string? _meSubjectKey;
        private ScimResourceProjection _projection;
        private IReadOnlyCollection<string>? _suppliedFields;
        private bool _targetExists;

        internal ResourceChange(
            ScimOperationContext context,
            ScimResourceOperationRequest request,
            Target target,
            ScimProvisioningAccess access,
            ResourceSelection selection,
            ScimHttpPreconditions headers
        )
        {
            _context = context;
            _request = request;
            (_type, _id, Alias) = target;
            Access = access;
            Method = context.Method;
            (Include, _exclude, _projection, _mediaType, _service) = selection;
            _headers = headers;
        }

        internal ScimMeBinding? Alias { get; }
        internal ScimProvisioningAccess Access { get; private set; }
        internal string[]? Include { get; }
        internal string Method { get; }

        /// <summary>Binds a body that repeats an agreed duplicate to the original request it duplicates.</summary>
        internal ReadOnlyMemory<byte> ApplyDuplicateAgreement(
            ReadOnlyMemory<byte> bytes
        )
        {
            var endpoint = Alias switch
            {
                not null => "/Me",
                null when _id is null => _type.Endpoint,
                null => _type.Endpoint + "/{id}",
            };

            return ScimDuplicateAgreement.Apply(
                _context,
                Access.Scope.TenantId,
                Access.Scope.SourceId,
                endpoint,
                [_type],
                bytes,
                _request.BodyLimits);
        }

        /// <summary>Moves the members of the client's member agreement to their targets and checks the rest.</summary>
        internal ReadOnlyMemory<byte> ApplyMemberAgreement(
            ReadOnlyMemory<byte> bytes
        )
        {
            var effective = ScimMemberAgreement.Prepare(
                _context.Services,
                _context.Caller,
                Access,
                _type,
                Method,
                bytes,
                _request.BodyLimits(_context)
                    .MaximumJsonDepth,
                out var usage,
                out var carriers);

            if (usage is not null)
            {
                _context.Set(usage);
            }

            if (carriers is not null)
            {
                _context.Set(carriers);
            }

            return effective;
        }

        /// <summary>
        ///     Accepts the write for asynchronous execution when the host and the request ask for it, and returns the
        ///     answer; returns null to run it now.
        /// </summary>
        internal Task<ScimResourceOperationOutcome?> TryAcceptAsync(
            ReadOnlyMemory<byte> bytes,
            CancellationToken cancellationToken
        ) => _request.Async is { } channel
            ? ScimAsyncRequests.TryAcceptAsync(
                _context,
                _request,
                channel,
                new ScimResourceOperationRequest.AsyncWrite(
                    Access,
                    _type,
                    _id,
                    bytes,
                    Include,
                    _exclude,
                    _mediaType,
                    Alias),
                cancellationToken)
            : Task.FromResult<ScimResourceOperationOutcome?>(null);

        /// <summary>Fixes the body and the subject binding of the write once it is admitted.</summary>
        internal void Admit(
            ReadOnlyMemory<byte> bytes
        )
        {
            _bytes = bytes;
            _targetExists = Alias is null || Alias.ResourceId is not null;
            _meSubjectKey = Alias?.KeyFor(Access.Scope);
        }

        private ScimResourceProjection BindResponse(
            IReadOnlyCollection<string> fields
        )
        {
            _suppliedFields = fields;
            var output = new ScimResourceProjection(
                _type,
                Access.CanReadSchema,
                Access.CanReadField,
                Include,
                _exclude,
                fields);

            _admittedVariant = ScimProvisioningSelection.Variant(_type, Access, output, _mediaType);

            return output;
        }

        private int? Condition(
            string? tag,
            DateTimeOffset? date
        ) => _headers.Evaluate(
            Method,
            _targetExists,
            tag,
            date,
            ScimHttpPreconditions.RequiresIfMatch(Access.RequireIfMatch, Method));
    }
}
