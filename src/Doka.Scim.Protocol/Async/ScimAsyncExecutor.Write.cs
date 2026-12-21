namespace Doka.Scim.Protocol.Async;

internal sealed partial class ScimAsyncExecutor
{
    private sealed partial class Execution
    {
        /// <summary>
        ///     The prepared write of an execution: the restored access with its credential completion channel, the
        ///     parsed input and conditions, and the projections of the stored and the returned representation.
        /// </summary>
        internal sealed partial class Write
        {
            private readonly ScimProvisioningAccess _access;
            private readonly ScimEntityTagCondition? _bulk;
            private readonly ClaimsPrincipal _caller;
            private readonly bool _channel;
            private readonly ScimHttpPreconditions _conditions;
            private readonly bool _enrollmentToken;
            private readonly Execution _execution;
            private readonly ScimConditionFields _headers;
            private readonly ScimResourceInput? _input;
            private readonly ImmutableArray<ScimPatchOperation> _patch;
            private readonly ScimResourceProjection _projection;
            private readonly ScimProvisioningAccess _responseAccess;
            private readonly ScimResourceProjection _responseProjection;
            private readonly bool _targetExists;

            internal Write(
                Execution execution,
                ClaimsPrincipal caller,
                ScimProvisioningAccess access
            )
            {
                _execution = execution;
                _caller = caller;
                var type = execution._type;
                var data = execution.Data;
                var method = execution._intent.Method;
                _channel = execution._includeBody
                    && (type.BaseSchema.Id == ScimDeviceSchemas.Device.Id
                        || type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id)
                    && !(method == ScimHttpMethods.Patch && access.PreferNoContentForPatch && data.Include is null)
                    && ScimCompletionCredentialPolicy.Available(execution._grant);

                var operationScope = _channel
                    ? execution._grant.Scope.WithReadPolicy((schema, path)
                        => !ScimNativeCredentialFields.IsNative(type, schema, path) || MayDisclose(schema, path))
                    : execution._grant.Scope;

                _access = access.WithCompletionChannels(
                    operationScope,
                    execution._grant.CompletionFeed?.Scope,
                    _channel
                        ? MayDisclose
                        : null,
                    _channel
                        ? RevalidateAsync
                        : null);

                _enrollmentToken = type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id
                    && MayDisclose(type.BaseSchema.Id, ScimAttributeNames.ClientToken);

                _responseAccess = _access.ForCompletionResponse();
                execution._resultScope = _responseAccess.Scope;
                _headers = Conditions(data.Headers);
                _conditions = ScimHttpPreconditions.Parse(_headers, execution._worker._clock);
                _bulk = ScimEntityTagCondition.ParseBulk(
                    method,
                    data.Part?.Version is { } version
                        ? JsonSerializer.SerializeToElement(version)
                        : default);

                _targetExists = !data.IsMeCreate;
                _projection = data.Part is null
                    ? new ScimResourceProjection(
                        type,
                        _access.CanReadSchema,
                        _access.CanReadField,
                        data.Include,
                        data.Exclude)
                    : new ScimResourceProjection(type, _access.CanReadSchema, _access.CanReadField);

                (_input, _patch) = ParseInput(execution, _access);
                _responseProjection = new ScimResourceProjection(
                    type,
                    _responseAccess.CanReadSchema,
                    _responseAccess.CanReadField,
                    data.Include,
                    data.Exclude,
                    CheckSupplied());
            }

            /// <summary>Gets the body that a PUT or POST write parses before it runs.</summary>
            private ScimResourceInput ParsedBody => _input
                ?? throw new InvalidOperationException("A PUT or POST write parses its body first.");

            private static (ScimResourceInput? Input, ImmutableArray<ScimPatchOperation> Patch) ParseInput(
                Execution execution,
                ScimProvisioningAccess access
            )
            {
                var data = execution.Data;
                var method = execution._intent.Method;
                var input = method is ScimHttpMethods.Put or ScimHttpMethods.Post
                    ? ScimProvisioningFields.ParseInput(
                        data.Body,
                        execution._type,
                        data.MaximumJsonDepth,
                        access,
                        method == ScimHttpMethods.Post)
                    : null;

                var patch = method == ScimHttpMethods.Patch
                    ? ScimPatchParser.ParseRewritten(
                        data.Body,
                        execution._type,
                        access.CompatibilityProfile,
                        data.MaximumPatchOperations,
                        data.PatchPathLimits,
                        data.MaximumJsonDepth,
                        data.MemberUse is not null)
                    : default;

                return (input, patch);
            }

            /// <summary>Restores the condition fields the request was accepted with.</summary>
            /// <remarks>WHY: A field without lines carries no condition, so it reads as absent.</remarks>
            private static ScimConditionFields Conditions(
                Dictionary<string, string[]> headers
            )
            {
                return new ScimConditionFields(
                    Lines(ScimHttpHeaders.IfMatch),
                    Lines(ScimHttpHeaders.IfNoneMatch),
                    Lines(ScimHttpHeaders.IfUnmodifiedSince),
                    Lines(ScimHttpHeaders.IfModifiedSince));

                string[]? Lines(
                    string name
                ) => headers.TryGetValue(name, out var lines) && lines.Length > 0
                    ? lines
                    : null;
            }

            private HashSet<string>? CheckSupplied() => _execution._intent.Method switch
            {
                ScimHttpMethods.Patch => ScimProvisioningFields.CheckPatch(_access, _patch),
                ScimHttpMethods.Put or ScimHttpMethods.Post => ScimProvisioningFields.CheckInput(
                    _access,
                    _execution._type,
                    ParsedBody),
                _ => null,
            };

            /// <summary>
            ///     Selects the authorized representation of the committed resource as the protected result.
            /// </summary>
            internal async Task<ScimAsyncTerminal> CompleteAsync(
                ScimResourceSnapshot? snapshot,
                CancellationToken cancellationToken
            )
            {
                var execution = _execution;
                if (snapshot is null)
                {
                    return execution.Result(ScimHttpStatusCodes.NoContent, null, null);
                }

                using var carriers = await ScimMemberAgreement
                    .CarriersAsync(
                        execution._services.GetService<IScimMemberCarrierStore>(),
                        _responseAccess,
                        execution._type,
                        snapshot,
                        cancellationToken)
                    .ConfigureAwait(false);

                var selected = ScimProvisioningSelection.Project(
                    snapshot,
                    execution._type,
                    _responseAccess,
                    _responseProjection,
                    execution.Data.MediaType,
                    execution._intent.SubjectId,
                    ScimMemberView.Response(carriers),
                    redactCompletionCredentials: !_channel);

                if (execution._intent.Method == ScimHttpMethods.Post
                    && execution._type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id
                    && snapshot.Resource.TryGetProperty(ScimAttributeNames.ClientToken, out _)
                    && selected.Document[ScimAttributeNames.ClientToken] is null)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Forbidden,
                        null,
                        "Endpoint credential disclosure is unavailable.");
                }

                foreach (var field in ScimNativeCredentialFields.Present(execution._type, selected.Document))
                {
                    if (!MayDisclose(field.SchemaId, field.Attribute))
                    {
                        throw new ScimProtocolException(
                            ScimHttpStatusCodes.Forbidden,
                            null,
                            "Credential release is unavailable.");
                    }
                }

                if (execution._intent.Method == ScimHttpMethods.Patch
                    && _access.PreferNoContentForPatch
                    && execution.Data.Include is null)
                {
                    return execution.Result(ScimHttpStatusCodes.NoContent, null, selected.EntityTag, snapshot.Revision);
                }

                return execution.Result(
                    execution._intent.Method == ScimHttpMethods.Post
                        ? ScimHttpStatusCodes.Created
                        : ScimHttpStatusCodes.Ok,
                    selected.Document,
                    selected.EntityTag,
                    snapshot.Revision);
            }

            /// <summary>
            ///     Hands the creation to the cycle of mutually dependent Bulk parts instead of writing it alone.
            /// </summary>
            internal void JoinCycle(
                CyclePart cycle
            )
            {
                var execution = _execution;
                ScimOperationCapabilities.CheckMethod(_access, ScimHttpMethods.Post);
                if (Condition(null) is { } failure)
                {
                    throw new ScimProtocolException(failure, null, "A request precondition was not met.");
                }

                var scope = _access.Scope;
                if (execution._type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id)
                {
                    scope = scope.WithEnrollmentResponse(path => execution._includeBody
                        && (path != ScimAttributeNames.ClientToken || _enrollmentToken)
                        && _responseProjection.IncludesField(execution._type.BaseSchema.Id, path));
                }

                cycle.Create = new ScimAsyncCycleCreate(
                    execution._intent,
                    new ScimBulkCreate(
                        execution._intent.SubjectId,
                        scope
                            .WithSubjectCommitCheck(ValidateSubjectCommitAsync)
                            .WithMemberCarriers(execution.Data.MemberCarriers),
                        execution._type,
                        ParsedBody),
                    CompleteAsync);

                cycle.Reject = execution.RejectAsync;
            }

            /// <summary>Runs the write through the ordinary dispatcher inside the durable execution.</summary>
            internal async Task WriteAsync(
                CancellationToken cancellationToken
            )
            {
                var execution = _execution;
                var data = execution.Data;
                await new ScimResourceOperation.StoreWrite
                    {
                        Service = execution._services.GetRequiredService<IScimResourceService>(),
                        Access = _access,
                        Type = execution._type,
                        Method = execution._intent.Method,
                        Id = execution._id,
                        Bytes = data.Body,
                        Include = data.Include,
                        Exclude = data.Exclude,
                        Projection = _projection,
                        MediaType = data.MediaType,
                        Condition = Condition,
                        MaximumJsonDepth = data.MaximumJsonDepth,
                        Aggregate = true,
                        IncludeSuccessBody = execution._includeBody,
                        ParsedPatch = _patch,
                        MemberCarriers = data.MemberCarriers,
                        ParsedInput = _input,
                        ProofServices = execution._services,
                        ProofOrigin = ProofOrigin(),
                        ProofCondition = ProofCondition(),
                        AllowConfirmation =
                            tag => data.Part is not null || _conditions.CanConfirmFailure(_targetExists, tag),
                        TimedCondition = TimedCondition,
                        MeSubjectKey = execution._meSubjectKey,
                        AllowAggregateCredentials = _enrollmentToken,
                    }
                    .RunAsync(null, ValidateSubjectCommitAsync, cancellationToken)
                    .ConfigureAwait(false);
            }

            private string? ProofOrigin()
            {
                var data = _execution.Data;
                if (data.LogicalWrite is null
                    || data.LogicalWrite != _access.LogicalWrite)
                {
                    return null;
                }

                if (_execution._intent.BatchSlot is { } batchSlot)
                {
                    return FormattableString.Invariant(
                        $"async-bulk-{batchSlot.OriginalIndex}/{data.DisclosureRevision}");
                }

                return (data.IsSubjectAlias
                        ? "async-subject/"
                        : "async-resource/")
                    + data.DisclosureRevision;
            }

            private string? ProofCondition()
            {
                var data = _execution.Data;
                if (data.Part is not null)
                {
                    return data.Part.Version;
                }

                return _conditions.CanConfirm
                    ? _headers.Identity()
                    : null;
            }
        }
    }
}
