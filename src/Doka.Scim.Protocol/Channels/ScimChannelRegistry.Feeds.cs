namespace Doka.Scim.Protocol.Channels;

internal sealed partial class ScimChannelRegistry
{
    private readonly Dictionary<(string TenantId, string FeedId), ScimChannelEntry> _feeds = new();

    /// <summary>Returns the channel a feed is bound to, or null for a feed without a channel of its tenant.</summary>
    internal ScimChannelEntry? FindFeed(
        ScimSetFeed feed
    ) => _feeds.GetValueOrDefault((feed.Scope.TenantId, feed.FeedId));

    /// <summary>
    ///     Narrows a publication target to the view of the channel its feed serves, or returns null when the change
    ///     does not exist for that channel.
    /// </summary>
    /// <remarks>
    ///     A feed receives a change only when its channel may read a changed field, the rule that advances the
    ///     channel's version. The change keeps only the changed paths the channel can read, and the target releases
    ///     only the schemas and fields both the host and the channel grant, so that neither a payload nor a notice
    ///     names a field the channel cannot read. A write that changes visible and hidden fields reaches the feed as a
    ///     change of the visible ones, and a lifecycle event reaches it only when the channel may read the activation.
    /// </remarks>
    /// <exception cref="InvalidOperationException">When the feed is not bound to a channel of its tenant.</exception>
    internal (ScimPublicationChange Change, ScimPublicationState State, ScimPublicationTarget Target)? ForFeed(
        ScimPublicationChange change,
        ScimPublicationState state,
        ScimPublicationTarget target
    )
    {
        var feed = target.Grant.Feed;
        if (FindFeed(feed) is not { } entry)
        {
            throw new InvalidOperationException("The SET feed is not bound to a configured channel of its tenant.");
        }

        var channel = entry.Channel.Id;
        var type = change.Type;
        if (entry.Policy.For(type) is not { } policy
            || (change.Readers is { } readers && !readers.Contains(channel, StringComparer.Ordinal)))
        {
            return null;
        }

        var fields = FieldsOf(entry.TenantId);
        var recipient = feed.Scope.WithChannel(channel, fields);

        bool Reads(
            string path
        )
        {
            var field = ScimChannelField.FromJournalPath(type, path);
            if (!fields.CanReadAny(channel, type, field.SchemaId, field.Path))
            {
                return false;
            }

            var local = path[(path.LastIndexOf(':') + 1)..];
            var name = local
                .Split('.')[0];

            // WHY: A channel granted some type values of a list reads no element of another type, so a change of
            // such elements alone is no change of the list for its feed.
            if (type.TryResolveAttribute(field.SchemaId, name, null, out var attribute)
                && ScimChannelElements.IsTyped(attribute)
                && fields.ElementTypes(channel, type, field.SchemaId, attribute.Name, false) is not null
                && !state.ChangesVisibleElements(recipient, type, field.SchemaId, attribute.Name))
            {
                return false;
            }

            return !local.Contains('.', StringComparison.Ordinal) || policy.CanReadField(field.SchemaId, local);
        }

        var readsActive = policy.CanReadField(type.BaseSchema.Id, ScimAttributeNames.Active);
        var narrowed = target with
        {
            AllowsSchema = schema => target.AllowsSchema(schema) && policy.CanReadSchema(schema),
            AllowsField = (schema, path) => target.AllowsField(schema, path) && policy.CanReadField(schema, path),
            CoupleActive = target.CoupleActive && readsActive,
            Recipient = recipient,
            ConfirmedLifecycle = readsActive
                ? target.ConfirmedLifecycle
                : null,
        };

        return (change with
        {
            ChangedPaths = change
                .ChangedPaths
                .Where(Reads)
                .ToArray(),
        }, state.ForReader(policy.CanReadField), narrowed);
    }
}
