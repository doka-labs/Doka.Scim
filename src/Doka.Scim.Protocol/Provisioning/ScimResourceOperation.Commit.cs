namespace Doka.Scim.Protocol.Provisioning;

internal static partial class ScimResourceOperation
{
    private sealed partial class ResourceChange
    {
        /// <summary>
        ///     Reauthorizes the write, commits it through the store and releases the committed representation only
        ///     under an access that still has the admitted read context and response variant.
        /// </summary>
        internal async Task<WriteResult> CommitAsync(
            CancellationToken cancellationToken
        )
        {
            await ReauthorizeAsync(cancellationToken)
                .ConfigureAwait(false);

            var keys = _request.KeyBinding is { } binding
                ? await ScimSearchOperation
                    .BindKeysAsync(_context, binding, Access, cancellationToken)
                    .ConfigureAwait(false)
                : null;

            var limits = _request.BodyLimits(_context);
            var committed = await new StoreWrite
                {
                    Service = _service,
                    Access = Access,
                    Type = _type,
                    Method = Method,
                    Id = _id,
                    Bytes = _bytes,
                    Include = Include,
                    Exclude = _exclude,
                    Projection = _projection,
                    MediaType = _mediaType,
                    Condition = tag => Condition(tag, null),
                    MaximumJsonDepth = limits.MaximumJsonDepth,
                    MemberAgreementApplied = _context.Get<ScimMemberUse>() is not null,
                    MemberCarriers = _context.Get<ScimMemberCarrierWrite>(),
                    MaximumPatchOperations = limits.MaximumPatchOperations,
                    PatchPathLimits = limits.PatchPathLimits,
                    ProofServices = _context.Services,
                    ProofOrigin = Alias is null
                        ? "http-resource"
                        : "http-subject",
                    ProofCondition = _headers.CanConfirm
                        ? _request.Conditions.Identity()
                        : null,
                    AllowConfirmation = tag => _headers.CanConfirmFailure(_targetExists, tag),
                    TimedCondition = Condition,
                    MeSubjectKey = _meSubjectKey,
                    CreationClaim = _request.CreationClaim,
                    KeyBinding = keys,
                    KeptValues = _request.KeptValues,
                    OwnFields = _request.OwnFields,
                    FileWrite = _request.FileWrite,
                    BindResponse = BindResponse,
                }
                .RunAsync(
                    _context.Get<ScimAccessEvidence>()
                        ?.Transaction,
                    null,
                    cancellationToken)
                .ConfigureAwait(false);

            ScimAccessEvidence.ObserveWrite(_context, committed.Unchanged);
            if (committed.Representation is not null)
            {
                await ReleaseAsync(committed, cancellationToken)
                    .ConfigureAwait(false);
            }

            return committed;
        }

        /// <summary>
        ///     Reauthorizes the write right before the change, and lets an unbound creation of the caller's own
        ///     resource claim its subject.
        /// </summary>
        private async Task ReauthorizeAsync(
            CancellationToken cancellationToken
        )
        {
            if (Alias is not null
                && _id is not null)
            {
                Access = await ReauthorizeSubjectAsync(
                        _context,
                        Alias,
                        Access,
                        _type,
                        Method,
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);

                _projection = new ScimResourceProjection(
                    _type,
                    Access.CanReadSchema,
                    Access.CanReadField,
                    Include,
                    _exclude);
            }
            else if (Alias is null)
            {
                // WHY: The first authorization precedes body reception and admission, so the change itself is
                // preceded by a current one.
                Access = await ReauthorizeWriteAsync(_context, Access, _type, _id, cancellationToken)
                    .ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();

                _projection = new ScimResourceProjection(
                    _type,
                    Access.CanReadSchema,
                    Access.CanReadField,
                    Include,
                    _exclude);
            }

            if (!_targetExists
                && _meSubjectKey is not null)
            {
                await ScimMeBinding
                    .RequireUnboundCreateAsync(
                        _context.Services,
                        _context.Caller,
                        Access,
                        _type,
                        _meSubjectKey,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        /// <summary>Requires the current access to release the committed representation as it was admitted.</summary>
        private async Task ReleaseAsync(
            WriteResult committed,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            var released = Alias is not null
                ? await ReauthorizeSubjectAsync(
                        _context,
                        Alias,
                        Access,
                        _type,
                        Method,
                        committed.Id,
                        cancellationToken)
                    .ConfigureAwait(false)
                : (await AuthorizeAsync(
                        _context.Services,
                        _context.Caller,
                        _context.ChannelId,
                        _context.Input,
                        _type,
                        Method,
                        _id,
                        cancellationToken)
                    .ConfigureAwait(false)).WithReferenceCatalog(_context.Catalog);

            CheckRelease(released);
            await Access
                .VerifyManagerGrantsAsync(released, cancellationToken)
                .ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
        }

        private void CheckRelease(
            ScimProvisioningAccess released
        )
        {
            if (!released.HasSameReadContext(Access)
                || released.CompatibilityProfile != Access.CompatibilityProfile)
            {
                throw Missing();
            }

            ScimOperationCapabilities.CheckMethod(released, Method);
            var output = new ScimResourceProjection(
                _type,
                released.CanReadSchema,
                released.CanReadField,
                Include,
                _exclude,
                _suppliedFields);

            if (_admittedVariant != ScimProvisioningSelection.Variant(_type, released, output, _mediaType)
                || (Method == ScimHttpMethods.Patch
                    && Include is null
                    && Access.PreferNoContentForPatch != released.PreferNoContentForPatch))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "The authorization changed before the write response could be released.");
            }
        }
    }
}
