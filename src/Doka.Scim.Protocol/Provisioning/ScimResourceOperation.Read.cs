namespace Doka.Scim.Protocol.Provisioning;

internal static partial class ScimResourceOperation
{
    private static async Task<ScimResourceOperationOutcome> ReadResourceAsync(
        ScimOperationContext context,
        ScimResourceOperationRequest request,
        ResourceRead read,
        ScimHttpPreconditions headers,
        CancellationToken cancellationToken
    )
    {
        (JsonObject Document, ScimSelectedRepresentation Representation, string Location) selected;
        await using (await ScimAdmissionGuard
            .EnterAsync(context, request.Admission, cancellationToken)
            .ConfigureAwait(false))
        {
            selected = await ScimOperationBudget
                .ReadAsync(context, read.SelectAsync, cancellationToken)
                .ConfigureAwait(false);
        }

        ScimOperationBudget.Complete(context);
        var cache = read.Alias is null
            && read.Access.PrivateResponseCache?.Approves(read.Type, selected.Document) == true
                ? read.Access.PrivateResponseCache
                : null;

        var location = read.Alias is null
            ? null
            : selected.Location;

        var conditional = headers.Evaluate(context.Method, true, selected.Representation.EntityTag, read.LastModified);
        if (conditional.HasValue
            && conditional != ScimHttpStatusCodes.NotModified)
        {
            var rejected = Rejected(conditional.Value);
            rejected.Location = location;

            throw rejected;
        }

        return new ScimResourceOperationOutcome
        {
            Answer = ScimResourceOperationAnswer.Read,
            Status = conditional ?? ScimHttpStatusCodes.Ok,
            Location = location,
            ContentLocation = selected.Location,
            Representation = selected.Representation,
            Cache = cache,
            LastModified = read.LastModified,
            CanReadField = read.Access.CanReadField,
        };
    }

    /// <summary>
    ///     The read of one resource: the access it was admitted under, replaced by the current access that
    ///     released the representation, and the last modification the representation reports.
    /// </summary>
    private sealed class ResourceRead
    {
        private readonly ScimOperationContext _context;
        private readonly string[]? _exclude;
        private readonly string _id;
        private readonly string[]? _include;
        private readonly string _mediaType;
        private readonly ScimResourceProjection _projection;
        private readonly IScimResourceService _service;

        internal ResourceRead(
            ScimOperationContext context,
            ScimResourceTypeDefinition type,
            string id,
            ScimMeBinding? alias,
            ScimProvisioningAccess access,
            ResourceSelection selection
        )
        {
            _context = context;
            Type = type;
            _id = id;
            Alias = alias;
            Access = access;
            (_include, _exclude, _projection, _mediaType, _service) = selection;
        }

        internal ScimResourceTypeDefinition Type { get; }
        internal ScimMeBinding? Alias { get; }
        internal ScimProvisioningAccess Access { get; private set; }
        internal DateTimeOffset? LastModified { get; private set; }

        /// <summary>
        ///     Reads the resource and selects its representation under the current access, which must still have
        ///     the read context, the subject binding and the representation variant the read was admitted under.
        /// </summary>
        internal async Task<(JsonObject Document, ScimSelectedRepresentation Representation, string Location)>
            SelectAsync(
                CancellationToken cancellationToken
            )
        {
            var admittedVariant = ScimProvisioningSelection.Variant(Type, Access, _projection, _mediaType);
            var current = await _service
                    .GetAsync(ReadScope(), Type, _id, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Missing();

            var released = await AuthorizeAsync(
                    _context.Services,
                    _context.Caller,
                    _context.ChannelId,
                    _context.Input,
                    Type,
                    _context.Method,
                    _id,
                    cancellationToken)
                .ConfigureAwait(false);

            released = released.WithReferenceCatalog(_context.Catalog);

            if (!released.HasSameReadContext(Access))
            {
                throw Missing();
            }

            if (Alias is not null)
            {
                var resolver = _context.Services.GetRequiredService<IScimMeResolver>();
                var binding = await resolver
                    .ResolveAsync(_context.Caller, ScimProvisioningOperation.Read, cancellationToken)
                    .ConfigureAwait(false);

                if (binding != Alias
                    || released.Capabilities?.Me == false)
                {
                    throw Missing();
                }
            }

            var releasedProjection = new ScimResourceProjection(
                Type,
                released.CanReadSchema,
                released.CanReadField,
                _include,
                _exclude);

            if (admittedVariant != ScimProvisioningSelection.Variant(Type, released, releasedProjection, _mediaType))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "The authorization changed during the read.");
            }

            await Access
                .VerifyManagerGrantsAsync(released, cancellationToken)
                .ConfigureAwait(false);

            Access = released;
            using var carriers = await ScimMemberAgreement
                .CarriersAsync(
                    _context.Services.GetService<IScimMemberCarrierStore>(),
                    released,
                    Type,
                    current,
                    cancellationToken)
                .ConfigureAwait(false);

            var releasedSelection = ScimProvisioningSelection.Select(
                current,
                Type,
                released,
                releasedProjection,
                _mediaType,
                _id,
                ScimMemberView.Response(carriers));

            LastModified = released.RepresentationLastModified?.Invoke(
                current,
                releasedSelection.Representation.EntityTag);

            return releasedSelection;
        }

        private ScimProvisioningScope ReadScope()
        {
            var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;

            return Access.Scope.ManagerDisplayAccess is null
                || _projection.IncludesField(enterprise, ScimAttributePaths.ManagerDisplayName)
                    ? Access.Scope
                    : Access.Scope.WithReadPolicy((schema, field)
                        => schema != enterprise || field != ScimAttributePaths.ManagerDisplayName);
        }
    }

    /// <summary>The selection a resource operation answers with, fixed before its admission.</summary>
    private sealed record ResourceSelection(
        string[]? Include,
        string[]? Exclude,
        ScimResourceProjection Projection,
        string MediaType,
        IScimResourceService Service
    );
}
