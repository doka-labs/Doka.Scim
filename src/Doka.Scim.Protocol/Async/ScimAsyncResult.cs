namespace Doka.Scim.Protocol.Async;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record ScimAsyncResult(
    string Token,
    string DisclosureRevision,
    string Issuer,
    string Audience,
    int Status,
    JsonObject? Resource,
    string? Version,
    string Location,
    ScimCompletionBinding Binding
)
{
    public required string CollectionKey { get; init; }

    /// <summary>Gets the channel the request was accepted for; a result read checks access as this channel.</summary>
    public string? ChannelId { get; init; }

    public override string ToString() => nameof(ScimAsyncResult);
}
