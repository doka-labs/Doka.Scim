namespace Doka.Scim.Protocol.Provisioning;

internal static partial class ScimResourceOperation
{
    /// <summary>
    ///     One authorized write through the resource store: its conditions, the confirmation evidence of a
    ///     conditional write and the projection of the committed representation.
    /// </summary>
    internal sealed class StoreWrite
    {
        private long? _beforeRevision;
        private bool _eligible;

        internal required IScimResourceService Service { get; init; }
        internal required ScimProvisioningAccess Access { get; init; }
        internal required ScimResourceTypeDefinition Type { get; init; }
        internal required string Method { get; init; }
        internal required string? Id { get; init; }

        /// <summary>Gets the id that every write other than a create names.</summary>
        private string ExistingId => Id
            ?? throw new InvalidOperationException("A write to an existing resource carries its id.");

        internal required ReadOnlyMemory<byte> Bytes { get; init; }
        internal required string[]? Include { get; init; }
        internal required string[]? Exclude { get; init; }
        internal required ScimResourceProjection Projection { get; init; }
        internal required string MediaType { get; init; }
        internal required Func<string?, int?> Condition { get; init; }
        internal required int MaximumJsonDepth { get; init; }
        internal bool Aggregate { get; init; }
        internal bool IncludeSuccessBody { get; init; } = true;
        internal IServiceProvider? ProofServices { get; init; }
        internal string? ProofOrigin { get; init; }
        internal string? ProofCondition { get; init; }
        internal Func<string?, DateTimeOffset?, int?>? TimedCondition { get; init; }
        internal string? MeSubjectKey { get; init; }
        internal string? CreationClaim { get; init; }
        internal ScimKeyBinding? KeyBinding { get; init; }
        internal ScimKeptValues? KeptValues { get; init; }
        internal ScimOwnFields? OwnFields { get; init; }
        internal ScimFileWrite? FileWrite { get; init; }
        internal Func<string?, bool>? AllowConfirmation { get; init; }
        internal int MaximumPatchOperations { get; init; } = ScimPatchParser.DefaultMaximumOperations;
        internal ScimFilterLimits? PatchPathLimits { get; init; }
        internal ImmutableArray<ScimPatchOperation> ParsedPatch { get; init; }

        /// <summary>Gets whether a member agreement rewrote the body, so its agreed element marks count.</summary>
        internal bool MemberAgreementApplied { get; init; }

        /// <summary>Gets what a write of a mirroring client asks the store to record, or null.</summary>
        internal ScimMemberCarrierWrite? MemberCarriers { get; init; }

        internal ScimResourceInput? ParsedInput { get; init; }
        internal Func<IReadOnlyCollection<string>, ScimResourceProjection>? BindResponse { get; init; }
        internal bool AllowAggregateCredentials { get; init; }

        /// <summary>Runs the write and selects the committed representation under the write's access.</summary>
        internal async Task<WriteResult> RunAsync(
            ScimTransactionEvidence? evidence,
            Func<CancellationToken, Task>? validateSubject,
            CancellationToken cancellationToken
        )
        {
            ScimOperationCapabilities.CheckMethod(Access, Method);
            var transaction = evidence ?? Access.Scope.TransactionEvidence ?? new ScimTransactionEvidence();
            transaction.BeginWrite();
            var writeScope = Access
                .Scope
                .WithTransactionEvidence(transaction)
                .WithWriteConfirmation(null);

            if (validateSubject is not null)
            {
                writeScope = writeScope.WithSubjectCommitCheck(validateSubject);
            }

            if (MemberCarriers is not null)
            {
                writeScope = writeScope.WithMemberCarriers(MemberCarriers);
            }

            if (FileWrite is not null)
            {
                writeScope = writeScope.WithFileWrite(FileWrite);
            }

            if (KeyBinding is not null)
            {
                writeScope = writeScope.WithKeyBinding(KeyBinding);
            }

            if (KeptValues is not null)
            {
                writeScope = writeScope.WithKeptValues(KeptValues);
            }

            if (OwnFields is not null)
            {
                writeScope = writeScope.WithOwnFields(OwnFields);
            }

            ScimResourceSnapshot snapshot;
            IReadOnlyCollection<string> supplied;
            ScimResourceProjection? responseProjection;
            if (Method == ScimHttpMethods.Delete)
            {
                await Service
                    .DeleteAsync(writeScope, Type, ExistingId, Guard, cancellationToken)
                    .ConfigureAwait(false);

                return new WriteResult(
                    ScimHttpStatusCodes.NoContent,
                    ExistingId,
                    ScimProvisioningSelection.Location(Access, Type, ExistingId),
                    null,
                    null);
            }

            if (Method == ScimHttpMethods.Patch)
            {
                var operations = ParsePatch();
                supplied = ScimProvisioningFields.CheckPatch(Access, operations);
                responseProjection = BindResponse?.Invoke(supplied);
                cancellationToken.ThrowIfCancellationRequested();
                snapshot = await Service
                    .PatchAsync(
                        ConditionalScope(
                            writeScope,
                            supplied,
                            () => ScimWriteConfirmation.IsOrdinaryRequest(Bytes, MaximumJsonDepth, Type, operations)),
                        Type,
                        ExistingId,
                        operations,
                        Guard,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                var input = ParsedInput
                    ?? ScimProvisioningFields.ParseInput(
                        Bytes,
                        Type,
                        MaximumJsonDepth,
                        Access,
                        Method == ScimHttpMethods.Post);

                supplied = ScimProvisioningFields.CheckInput(Access, Type, input);
                responseProjection = BindResponse?.Invoke(supplied);
                cancellationToken.ThrowIfCancellationRequested();
                if (Method == ScimHttpMethods.Post)
                {
                    writeScope = PrepareCreate(writeScope, supplied);
                    snapshot = MeSubjectKey is null
                        ? await Service
                            .CreateAsync(writeScope, Type, input, cancellationToken)
                            .ConfigureAwait(false)
                        : await SubjectStore()
                            .CreateForSubjectAsync(writeScope, MeSubjectKey, Type, input, cancellationToken)
                            .ConfigureAwait(false);
                }
                else
                {
                    snapshot = await Service
                        .ReplaceAsync(
                            ConditionalScope(
                                writeScope,
                                supplied,
                                () => input.GetWriteOnlyValues()
                                        .IsEmpty
                                    && ScimWriteConfirmation.IsOrdinaryRequest(Bytes, MaximumJsonDepth, Type)),
                            Type,
                            ExistingId,
                            input,
                            Guard,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            using var carriers = await ScimMemberAgreement
                .CarriersAsync(Service as IScimMemberCarrierStore, Access, Type, snapshot, cancellationToken)
                .ConfigureAwait(false);

            return Committed(
                snapshot,
                supplied,
                responseProjection,
                ScimMemberView.Response(carriers),
                transaction.Changed);
        }

        // WHY: A record that only loses fields assigns nothing; the store adds the removals of its own fields.
        private ImmutableArray<ScimPatchOperation> ParsePatch() => OwnFields is not null && Bytes.IsEmpty
            ? []
            : ParsedPatch.IsDefault
                ? ScimPatchParser.ParseRewritten(
                    Bytes,
                    Type,
                    Access.CompatibilityProfile,
                    MaximumPatchOperations,
                    PatchPathLimits,
                    MaximumJsonDepth,
                    MemberAgreementApplied)
                : ParsedPatch;

        private IScimSubjectCreationStore SubjectStore() => Service as IScimSubjectCreationStore
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.NotImplemented,
                null,
                "Atomic subject registration is unavailable.");

        private ScimProvisioningScope PrepareCreate(
            ScimProvisioningScope writeScope,
            IReadOnlyCollection<string> supplied
        )
        {
            Check(null);
            if (CreationClaim is { } claim)
            {
                writeScope = writeScope.WithCreationClaim(claim);
            }

            if (Type.BaseSchema.Id != ScimDeviceSchemas.EndpointApp.Id)
            {
                return writeScope;
            }

            var enrollmentScope = Access.Scope.CreateCompletionReadScope();
            var enrollment = new ScimResourceProjection(
                Type,
                enrollmentScope.CanReadSchema,
                enrollmentScope.CanReadField,
                Include,
                Exclude,
                supplied);

            return writeScope.WithEnrollmentResponse(path => IncludeSuccessBody
                && (!Aggregate || AllowAggregateCredentials || path != ScimAttributeNames.ClientToken)
                && enrollment.IncludesField(Type.BaseSchema.Id, path));
        }

        private WriteResult Committed(
            ScimResourceSnapshot snapshot,
            IReadOnlyCollection<string> supplied,
            ScimResourceProjection? responseProjection,
            ScimMemberView view,
            bool? changed
        )
        {
            responseProjection ??= new ScimResourceProjection(
                Type,
                Access.CanReadSchema,
                MayInclude,
                Include,
                Exclude,
                supplied);

            var selected = ScimProvisioningSelection.Select(
                snapshot,
                Type,
                Access,
                responseProjection,
                MediaType,
                Id,
                view);

            return new WriteResult(
                Method == ScimHttpMethods.Post
                    ? ScimHttpStatusCodes.Created
                    : ScimHttpStatusCodes.Ok,
                (selected.Document[ScimAttributeNames.Id]
                    ?? throw new InvalidOperationException("A selected representation carries its id."))
                .GetValue<string>(),
                selected.Location,
                selected.Document,
                selected.Representation,
                changed is { } stored
                    ? !stored
                    : _beforeRevision == snapshot.Revision,
                Access.RepresentationLastModified?.Invoke(snapshot, selected.Representation.EntityTag));
        }

        private void Check(
            string? tag,
            DateTimeOffset? date = null
        )
        {
            var status = TimedCondition is null
                ? Condition(tag)
                : TimedCondition(tag, date);

            if (status is { } rejected)
            {
                _eligible = rejected == ScimHttpStatusCodes.PreconditionFailed
                    && ProofCondition is not null
                    && (AllowConfirmation?.Invoke(tag) ?? true);

                throw Rejected(rejected);
            }
        }

        private void Guard(
            ScimResourceSnapshot current
        )
        {
            _beforeRevision = current.Revision;
            var tag = ScimProvisioningSelection.Project(
                    current,
                    Type,
                    Access,
                    Projection,
                    MediaType,
                    Id,
                    ScimMemberView.TagOnly)
                .EntityTag;

            Check(tag, Access.RepresentationLastModified?.Invoke(current, tag));
        }

        private bool MayInclude(
            string schema,
            string path
        ) => Access.CanReadField(schema, path)
            && (!Aggregate || AllowAggregateCredentials || !ScimNativeCredentialFields.IsNative(Type, schema, path));

        private ScimProvisioningScope ConditionalScope(
            ScimProvisioningScope writeScope,
            IEnumerable<string> suppliedFields,
            Func<bool> ordinary
        )
        {
            if (ProofServices is null
                || ProofOrigin is null
                || ProofCondition is null
                || Access.StrictWritePreconditions
                || Access.LogicalWrite is not { IsBound: true } identity)
            {
                return writeScope;
            }

            var output = new ScimResourceProjection(
                Type,
                Access.CanReadSchema,
                MayInclude,
                Include,
                Exclude,
                suppliedFields);

            var inputDigest = ScimWriteConfirmation.Digest(Bytes.Span, ordinary(), Access);
            if (inputDigest is null)
            {
                return writeScope;
            }

            var digest = ConfirmationDigest(writeScope, identity, inputDigest);
            var provider = ProofServices.GetService<IDataProtectionProvider>()
                ?? throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "Conditional write evidence protection is unavailable.");

            var protector = provider.CreateProtector("Doka.Scim.ConditionalWrite.v1");

            return writeScope.WithWriteConfirmation(
                new ScimWriteConfirmation(protector, digest, snapshot => Selected(snapshot, output), () => _eligible));
        }

        private string ConfirmationDigest(
            ScimProvisioningScope writeScope,
            ScimLogicalWriteIdentity identity,
            string inputDigest
        )
        {
            return Convert.ToHexString(
                SHA256.HashData(
                    JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            identity,
                            writeScope.TenantId,
                            writeScope.SourceId,
                            writeScope.ActorId,
                            writeScope.EntraConnectionId,
                            Type.Name,
                            Schema = Type.BaseSchema.Id,
                            method = Method,
                            Resource = Id,
                            meSubjectKey = MeSubjectKey,
                            proofOrigin = ProofOrigin,
                            proofCondition = ProofCondition,
                            Access.CompatibilityProfile,
                            Access.PreferNoContentForPatch,
                            includeSuccessBody = IncludeSuccessBody,
                            aggregate = Aggregate,
                            Body = inputDigest,
                        })));
        }

        private string[]? Selected(
            ScimResourceSnapshot snapshot,
            ScimResourceProjection output
        )
        {
            var current = ScimProvisioningSelection.Project(
                snapshot,
                Type,
                Access,
                Projection,
                MediaType,
                Id,
                ScimMemberView.TagOnly);

            var response = ScimProvisioningSelection.Project(
                snapshot,
                Type,
                Access,
                output,
                MediaType,
                Id,
                ScimMemberView.TagOnly,
                redactCompletionCredentials: Aggregate && !AllowAggregateCredentials);

            return View(current.Document) is { } conditionView && View(response.Document) is { } resultView
                ? [current.EntityTag, response.EntityTag, conditionView, resultView]
                : null;
        }

        private string? View(
            JsonObject document
        ) => ScimWriteConfirmation.Digest(
            JsonSerializer.SerializeToUtf8Bytes(document),
            ScimPrivateResponseCache.OnlyOrdinaryFields(Type, document),
            Access);
    }
}
