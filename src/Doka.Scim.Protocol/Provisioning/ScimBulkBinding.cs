namespace Doka.Scim.Protocol.Provisioning;

internal sealed record ScimBulkBinding(
    string TenantId,
    string SourceId,
    Uri ServiceBase,
    int MaximumJsonDepth,
    int MaximumPatchOperations,
    ScimFilterLimits PatchPathLimits,
    ScimResourceCatalog? Catalog = null
)
{
    private readonly Dictionary<int, ScimMemberCarrierWrite> _memberCarriers = [];
    private readonly Dictionary<int, ScimMemberUse> _memberUses = [];

    private readonly Dictionary<int, (string Method, ScimMeBinding Subject, ScimProvisioningAccess Access)> _subjects =
        [];

    internal string[]? Include { get; init; }

    /// <summary>Gets the explicit channel of the Bulk request, or null when the caller selects it.</summary>
    internal string? ChannelId { get; init; }

    internal string[]? Exclude { get; init; }

    /// <summary>Gets the client profile of the channel that carries the Bulk request.</summary>
    internal ScimCompatibilityProfile Profile { get; init; }

    internal ScimBulkResponseRelease? Release { get; set; }

    private static bool IsSubjectPath(
        string? path
    ) => ScimBulkRequest.IsSubjectPath(path);

    /// <summary>Gets the view of this binding that the client agreements read and record into.</summary>
    internal ScimBulkAgreementBinding ForAgreements() => new(
        TenantId,
        SourceId,
        MaximumJsonDepth,
        SubjectFor,
        RecordMemberCarriers,
        RecordMemberUse);

    /// <summary>Keeps the member use of an operation that the client's member agreement mapped.</summary>
    private void RecordMemberUse(
        int index,
        ScimMemberUse usage
    ) => _memberUses[index] = usage;

    /// <summary>Keeps what an operation of a mirroring client asks the store to record.</summary>
    private void RecordMemberCarriers(
        int index,
        ScimMemberCarrierWrite carriers
    ) => _memberCarriers[index] = carriers;

    /// <summary>Gets what an operation of a mirroring client asks the store to record, or null.</summary>
    internal ScimMemberCarrierWrite? MemberCarriersFor(
        int? index
    ) => index is { } value
        ? _memberCarriers.GetValueOrDefault(value)
        : null;

    /// <summary>Gets the member use of a mapped operation, or null when the agreement left it unchanged.</summary>
    internal ScimMemberUse? MemberUseFor(
        int? index
    ) => index is { } value
        ? _memberUses.GetValueOrDefault(value)
        : null;

    internal ScimMeBinding? SubjectFor(
        ScimBulkCommand command
    ) => command.OriginalIndex is { } index
        ? SubjectFor(index)
        : null;

    internal ScimMeBinding? SubjectFor(
        int index
    ) => _subjects.TryGetValue(index, out var item)
        ? item.Subject
        : null;

    internal bool SameSubjectContext(
        ScimBulkCommand command,
        ScimProvisioningAccess current
    ) => command.OriginalIndex is { } index
        && _subjects.TryGetValue(index, out var item)
        && item.Method == command.Method
        && item.Access.HasSameReadContext(current)
        && item.Access.CompatibilityProfile == current.CompatibilityProfile;

    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask.
    // Every later operation of a Bulk request reuses the subject bound by the first one and completes synchronously.
    internal async ValueTask<ScimMeBinding> BindSubjectAsync(
        ScimOperationContext context,
        int index,
        string method,
        IReadOnlyList<ScimResourceTypeDefinition> types,
        CancellationToken cancellationToken
    )
    {
        if (_subjects.TryGetValue(index, out var existing))
        {
            if (existing.Method != method)
            {
                throw Missing();
            }

            return existing.Subject;
        }

        var operation = method switch
        {
            ScimHttpMethods.Patch => ScimProvisioningOperation.Patch,
            ScimHttpMethods.Put => ScimProvisioningOperation.Replace,
            ScimHttpMethods.Delete => ScimProvisioningOperation.Delete, _ => throw Missing(),
        };

        var resolver = context.Services.GetService<IScimMeResolver>()
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.NotImplemented,
                null,
                "The subject alias is unavailable.");

        var subject = await resolver
            .ResolveAsync(context.Caller, operation, cancellationToken)
            .ConfigureAwait(false);

        if (subject is null
            || subject.TenantId != TenantId
            || subject.SourceId != SourceId
            || !ScimResourceIdAllocator.IsAddressable(subject.ResourceId)
            || !types.Contains(subject.ResourceType))
        {
            throw Missing();
        }

        var access = await ScimBulkOperation
            .EnsureAccessAsync(
                context,
                new ScimBulkCommand(method, subject.ResourceType, subject.ResourceId, null, null),
                cancellationToken)
            .ConfigureAwait(false);

        if (access.Capabilities?.Me == false)
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotImplemented, null, "The subject alias is disabled.");
        }

        _ = subject.KeyFor(access.Scope);
        _subjects.Add(index, (method, subject, access));

        return subject;
    }

    internal async Task<ScimBulkRequest> BindSubjectsAsync(
        ScimOperationContext context,
        ScimBulkRequest request,
        IReadOnlyList<ScimResourceTypeDefinition> types,
        CancellationToken cancellationToken
    )
    {
        ImmutableArray<ScimBulkRequest.Entry>.Builder? entries = null;
        for (var index = 0; index < request.Entries.Length; index++)
        {
            var entry = request.Entries[index];
            if (entry.Method is not (ScimHttpMethods.Patch or ScimHttpMethods.Put or ScimHttpMethods.Delete)
                || !IsSubjectPath(entry.Path))
            {
                continue;
            }

            entries ??= request.Entries.ToBuilder();
            try
            {
                var subject = await BindSubjectAsync(context, index, entry.Method, types, cancellationToken)
                    .ConfigureAwait(false);

                entries[index] = entry with
                {
                    IsSubjectAlias = true,
                    Path = subject.ResourceType.Endpoint.TrimEnd('/')
                    + "/"
                    + Uri.EscapeDataString(subject.BoundResourceId),
                };
            }
            catch (ScimProtocolException failure)
            {
                entries[index] = entry with
                {
                    IsSubjectAlias = true,
                    Error = failure,
                };
            }
        }

        return entries is null
            ? request
            : request.WithBoundEntries(entries.ToImmutable());
    }

    private static ScimProtocolException Missing() => new(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
}
