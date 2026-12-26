namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private async Task<PreparedCreate> PrepareCreateAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceInput input,
        string? reservedId,
        bool releaseSnapshot,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(input);
        cancellationToken.ThrowIfCancellationRequested();
        var protectedInputs = input.GetWriteOnlyValues();
        var evaluator = ReferenceEvaluator(scope, type);
        var bound = ScimResourceInputValidator.BindRedactedState(
            input.WritableAttributes,
            type,
            path => HasAssignedInput(protectedInputs, path),
            evaluator,
            preserveServerFields: false,
            canonicalValues: scope.EntraConnectionId is null);

        var submittedFields = JsonSerializer.SerializeToElement(CanonicalBody(bound.WritableAttributes, type));
        var resource = NewResource(
            scope,
            type.Name,
            IsUser(type)
                ? String(submittedFields, ScimAttributeNames.UserName)
                : null,
            String(submittedFields, ScimAttributeNames.ExternalId),
            IsUser(type) || IsGroup(type)
                ? String(submittedFields, ScimAttributeNames.DisplayName)
                : null,
            IsUser(type)
                ? Boolean(submittedFields, ScimAttributeNames.Active)
                : null,
            reservedId);

        ValidateExternalId(resource.ExternalId);
        ValidateGroupName(type, resource.DisplayName);
        var key = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, resource.Id);

        // WHY: The members are judged once the store knows the resources they name, inside the unit; checking every
        // other field here refuses a denied write before a password is hashed.
        ScimFieldWriteAuthorization.ValidateChanges(scope, type, default, WithoutMembers(type, submittedFields));
        ScimResourceInputValidator.ValidateManagerIdentity(submittedFields, evaluator);
        var (builtinInputs, customInputs) = SplitInputs(type, protectedInputs);
        var device = type.BaseSchema.Id == ScimDeviceSchemas.Device.Id;
        var credential = device
            ? null
            : await _credentials
                .PrepareAsync(scope, type, builtinInputs, submittedFields, cancellationToken)
                .ConfigureAwait(false);

        var hasMembers = IsGroup(type)
            && submittedFields.TryGetProperty(ScimAttributeNames.Members, out var members)
            && members.ValueKind == JsonValueKind.Array
            && members.GetArrayLength() > 0;

        var plan = new CreatePlan(
            scope,
            type,
            resource,
            key,
            submittedFields,
            protectedInputs,
            bound,
            evaluator,
            builtinInputs,
            customInputs,
            credential,
            releaseSnapshot);

        return new PreparedCreate(
            hasMembers,
            session => StageIdentity(scope, resource, key, session, type),
            (session, identity, unitCancellationToken)
                => ApplyCreateAsync(plan, session, identity, unitCancellationToken));
    }

    private static bool HasAssignedInput(
        ImmutableArray<ScimWriteOnlyInput> inputs,
        string path
    ) => inputs.Any(item => item.Path == path
        && item.GetValue()
            .ValueKind
        != JsonValueKind.Null);

    private async Task<ScimResourceSnapshot> ApplyCreateAsync(
        CreatePlan plan,
        ScimCreateSession session,
        ScimResourceRecord identity,
        CancellationToken cancellationToken
    )
    {
        var created = await AssignCreateFieldsAsync(plan, session, identity, cancellationToken)
            .ConfigureAwait(false);

        StageCreateDetail(plan.Scope, plan.Type, plan.Key, created.Fields, plan.Credential, session);
        var protectedChanges = await StageProtectedCreateAsync(plan, session, identity, created, cancellationToken)
            .ConfigureAwait(false);

        return await FinishCreateAsync(plan, session, identity, created, protectedChanges, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Validates the create, assigns the server-generated attributes and supplies enterprise endpoints and the
    ///     default Bluetooth address.
    /// </summary>
    private async Task<CreatedFields> AssignCreateFieldsAsync(
        CreatePlan plan,
        ScimCreateSession session,
        ScimResourceRecord identity,
        CancellationToken cancellationToken
    )
    {
        var (scope, type, resource, _, submittedFields, protectedInputs, _, evaluator, _, _, credential, _) = plan;
        await AuthorizeCreateAsync(scope, type, identity, submittedFields, cancellationToken)
            .ConfigureAwait(false);

        if (credential is not null)
        {
            ScimCredentialProcessor.RequireWriteGrant(scope, type);
        }

        var generation = Generators(scope, type, resource.Id, submittedFields);
        var (fields, generatedPrivate, generated) = await AssignReadOnlyAttributesAsync(
                type,
                submittedFields,
                path => HasAssignedInput(protectedInputs, path),
                evaluator,
                generation,
                false,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        var body = ScimJsonValues.Required<JsonObject>(fields);
        await ScimEntraRules
            .ValidateAsync(_context, _entraAuthority, scope, identity, fields, cancellationToken)
            .ConfigureAwait(false);

        ScimDeviceGrants.StageCreate(_context, scope, type, identity, session);
        var enterpriseFields = await _devices
            .AssignEnterpriseEndpointsAsync(
                _context,
                scope,
                identity,
                body,
                null,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        var defaultedAddress = ScimBleAddressDefault.Supply(type, body);
        var completedMembers = await ScimMemberCompletion
            .SupplyAsync(_context, scope, type, identity, body, cancellationToken)
            .ConfigureAwait(false);

        if (enterpriseFields
            || defaultedAddress
            || completedMembers)
        {
            fields = JsonSerializer.SerializeToElement(body);
        }

        return new CreatedFields(
            fields,
            body,
            generation,
            generatedPrivate,
            generated || enterpriseFields || defaultedAddress);
    }

    /// <summary>
    ///     Stages the device, private and returned protected values and names the changed protected paths.
    /// </summary>
    private async Task<IReadOnlyList<string>> StageProtectedCreateAsync(
        CreatePlan plan,
        ScimCreateSession session,
        ScimResourceRecord identity,
        CreatedFields created,
        CancellationToken cancellationToken
    )
    {
        var (scope, type, _, _, _, _, _, _, builtinInputs, customInputs, credential, _) = plan;
        var generation = created.Generation;
        var deviceChanges = type.BaseSchema.Id == ScimDeviceSchemas.Device.Id
            ? await _devices
                .StageAsync(
                    _context,
                    scope,
                    type,
                    identity,
                    created.Fields,
                    builtinInputs,
                    session,
                    cancellationToken)
                .ConfigureAwait(false)
            : PasswordChange(credential?.Verifier is not null);

        var privateChanges = await _private
            .StageAsync(
                _context,
                scope,
                type,
                identity,
                [],
                customInputs,
                default,
                created.Fields,
                null,
                session,
                created.GeneratedPrivate,
                generation is null
                    ? null
                    : generation.GeneralAsync,
                generation is null
                    ? null
                    : generation.PrivateAsync,
                generation?.WasInvoked == true,
                cancellationToken)
            .ConfigureAwait(false);

        var returnedChanges = await _devices
            .StageReturnedAsync(
                _context,
                scope,
                type,
                identity,
                created.Body,
                null,
                session,
                cancellationToken)
            .ConfigureAwait(false);

        return [.. deviceChanges, .. privateChanges, .. returnedChanges];
    }

    /// <summary>Stores the attributes, journals the create and runs the import and creation mappings.</summary>
    private async Task<ScimResourceSnapshot> FinishCreateAsync(
        CreatePlan plan,
        ScimCreateSession session,
        ScimResourceRecord identity,
        CreatedFields created,
        IReadOnlyList<string> protectedChanges,
        CancellationToken cancellationToken
    )
    {
        var (scope, type, resource, _, _, _, bound, _, _, _, _, releaseSnapshot) = plan;
        ScimUniqueAttributes.ClaimRecordKey(session, identity, scope.CreationClaim);
        await ScimAttributeRepository
            .StageCreateAsync(
                _context,
                identity,
                type,
                bound,
                session,
                scope.ServiceBase,
                scope.EffectiveReferenceTypes,
                ScimDeviceCredentialStore.OrdinaryBody(type, created.Fields, created.Supplied),
                cancellationToken)
            .ConfigureAwait(false);

        await StageCarriersAsync(scope, session, identity.StorageKey, created.Body, true, cancellationToken)
            .ConfigureAwait(false);

        ScimChannelState.StageOrigins(
            _context,
            session,
            identity.StorageKey,
            ScimChannelWriteRules.Rank(
                    scope,
                    type,
                    ScimChannelFieldChanges.Read(type, default, JsonSerializer.SerializeToElement(created.Body)),
                    new Dictionary<ScimChannelField, ScimFieldOrigin>(),
                    [])
                .Origins,
            []);

        var result = Snapshot(created.Body, identity);
        var callerResult = CreateCallerResult(scope, type, session, result, created.Body, releaseSnapshot);
        await RecordChangeAsync(
                scope,
                type,
                identity,
                null,
                result,
                "create",
                session,
                protectedChanges,
                default,
                null,
                null,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        if (IsUser(type)
            || IsGroup(type))
        {
            await RunCreateMappingsAsync(scope, resource, cancellationToken)
                .ConfigureAwait(false);
        }

        return callerResult;
    }

    private static IReadOnlyList<string> PasswordChange(
        bool changed
    ) => changed
        ? [ScimAttributeNames.Password]
        : [];

    /// <summary>Adds the user or group detail row of a created resource.</summary>
    private void StageCreateDetail(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string key,
        JsonElement fields,
        ScimPreparedCredentialChange? credential,
        ScimCreateSession session
    )
    {
        if (IsUser(type))
        {
            var user = UserRow(scope, key, fields);
            user.PasswordVerifier = credential?.Verifier;
            session.Approve(_context.Add(user));
        }
        else if (IsGroup(type))
        {
            session.Approve(_context.Add(new ScimGroup { StorageKey = key }));
        }
    }

    /// <summary>
    /// Projects the created resource for its caller and rejects an endpoint credential that the caller cannot
    /// receive.
    /// </summary>
    private ScimResourceSnapshot CreateCallerResult(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimCreateSession session,
        ScimResourceSnapshot result,
        JsonObject body,
        bool releaseSnapshot
    )
    {
        ScimResourceSnapshot callerResult;
        if (!releaseSnapshot)
        {
            callerResult = ScimDeviceCredentialStore.ForOrdinaryConsumers(type, result);
        }
        else
        {
            callerResult = session.AsyncExecution is null
                ? _devices.ForCaller(scope, type, result)
                : _devices.ForCompletion(scope, type, result);
        }

        if (type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id
            && body[ScimAttributeNames.ClientToken] is not null
            && session.AsyncExecution is null
            && scope.AllowsEnrollmentField(type.BaseSchema.Id, ScimAttributeNames.ClientToken)
            && !callerResult.Resource.TryGetProperty(ScimAttributeNames.ClientToken, out _))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "Endpoint credential disclosure is unavailable.");
        }

        return callerResult;
    }

    private sealed record PreparedCreate(
        bool HasMembers,
        Func<ScimCreateSession, ScimResourceRecord> Reserve,
        Func<ScimCreateSession, ScimResourceRecord, CancellationToken, Task<ScimResourceSnapshot>> Apply
    );

    /// <summary>The validated input of one create, applied once its identity is reserved.</summary>
    private sealed record CreatePlan(
        ScimProvisioningScope Scope,
        ScimResourceTypeDefinition Type,
        ScimStoredResource Resource,
        string Key,
        JsonElement SubmittedFields,
        ImmutableArray<ScimWriteOnlyInput> ProtectedInputs,
        ScimResourceInput Bound,
        ScimFilterEvaluator Evaluator,
        ImmutableArray<ScimWriteOnlyInput> BuiltinInputs,
        ImmutableArray<ScimWriteOnlyInput> CustomInputs,
        ScimPreparedCredentialChange? Credential,
        bool ReleaseSnapshot
    );

    /// <summary>The final fields of a create and whether the server supplied any of them.</summary>
    /// <param name="Fields">The ordinary fields after server assignment.</param>
    /// <param name="Body">The mutable body that carries the assigned fields.</param>
    /// <param name="Generation">The configured read-only attribute generation, if any.</param>
    /// <param name="GeneratedPrivate">The generated private values.</param>
    /// <param name="Supplied">Whether generated, enterprise or default values were added.</param>
    private sealed record CreatedFields(
        JsonElement Fields,
        JsonObject Body,
        AttributeGeneration? Generation,
        ImmutableArray<ScimWriteOnlyInput> GeneratedPrivate,
        bool Supplied
    );
}
