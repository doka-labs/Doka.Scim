namespace Doka.Scim.Accounts.Integrations;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class DirectoryReceiver : IScimFencedTargetProjection<ApplicationDirectory>
{
    public Task<bool> IsAuthorizedAsync(
        ApplicationDirectory context,
        ScimTargetOperation operation,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    ) => Task.FromResult(
        operation is
        {
            Tenant: AccountQuickstart.Tenant,
            Source: AccountQuickstart.Source,
            Target: IntegrationModels.Recipient,
            Mapping: IntegrationModels.Mapping,
            Generation: 1,
            Management: null,
        }
        && operation.ResourceType == IntegrationModels.User.Name
        && fields.All(field => field == IntegrationModels.SourcePath));

    public async Task ApplyAsync(
        ApplicationDirectory context,
        ScimTargetOperation operation,
        JsonElement values,
        CancellationToken cancellationToken
    )
    {
        var entry = await IntegrationModels
            .ResolveAsync(context, operation.ResourceId, cancellationToken)
            .ConfigureAwait(false);

        entry.Revision = operation.ResourceRevision
            ?? throw new InvalidOperationException("The released operation requires a resource revision.");

        entry.Retired = operation.Deleted;
        if (!entry.Retired)
        {
            var extension = new JsonObject();
            if (values.TryGetProperty(IntegrationModels.SourcePath, out var label))
            {
                extension[IntegrationModels.LocalLabel] = JsonNode.Parse(label.GetRawText());
            }

            var released =
                JsonSerializer.SerializeToElement(new JsonObject { [IntegrationModels.Extension] = extension });

            IntegrationModels.Profile.Reconcile(
                entry.Profile,
                nameof(DirectoryProfile.Label),
                released,
                _ => !entry.LocalLabelOverride);
        }
    }

    public async Task<ScimTargetEvidence?> VerifyAsync(
        ApplicationDirectory context,
        ScimTargetOperation operation,
        CancellationToken cancellationToken
    )
    {
        var row = await context
            .Entries
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Subject == operation.ResourceId, cancellationToken)
            .ConfigureAwait(false);

        var expected = context.Entries.Local.Single(item => item.Subject == operation.ResourceId);

        return row is null
            || row.Profile.Label != expected.Profile.Label
            || row.Retired != operation.Deleted
            || row.Revision != operation.ResourceRevision
                ? null
                : new ScimTargetEvidence(row.Incarnation, row.Revision, !row.Retired);
    }

    // WHY: This application grants ordinary provisioning. Its demonstration principal has no recovery administration
    // grant.
    public bool CanManage(
        ScimProvisioningScope administrator,
        ScimTargetOperation operation
    ) => false;

    public Task<bool> AuthorizeRepairAsync(
        ApplicationDirectory context,
        ScimRepairRequest request,
        CancellationToken cancellationToken
    ) => Task.FromResult(false);

    public Task RepairAsync(
        ApplicationDirectory context,
        ScimRepairRequest request,
        IReadOnlyList<ScimRepairItem> inputs,
        CancellationToken cancellationToken
    ) => Task.FromException(new UnauthorizedAccessException("No recovery administration grant."));

    public Task<ScimTargetEvidence?> VerifyRepairAsync(
        ApplicationDirectory context,
        ScimRepairRequest request,
        CancellationToken cancellationToken
    ) => Task.FromResult<ScimTargetEvidence?>(null);
}
