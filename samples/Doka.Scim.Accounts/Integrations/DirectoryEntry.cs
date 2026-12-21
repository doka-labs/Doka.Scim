namespace Doka.Scim.Accounts.Integrations;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class DirectoryEntry
{
    public required string Subject { get; init; }
    public Guid Incarnation { get; init; } = Guid.NewGuid();
    public long Revision { get; set; }
    public bool Retired { get; set; }
    public bool LocalLabelOverride { get; set; }
    public DirectoryProfile Profile { get; init; } = new();
}
