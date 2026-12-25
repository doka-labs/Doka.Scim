namespace Doka.Scim.Protocol.Channels;

/// <summary>Compares the write grants of a creating channel with the attributes a new resource must carry.</summary>
internal static class ScimChannelCreateRule
{
    /// <summary>
    ///     Adds a message for a channel that may create resources but cannot supply the required attributes of any
    ///     resource type it writes.
    /// </summary>
    /// <remarks>
    ///     WHY: The operations of a channel apply to all its resource types. A channel that creates users and only
    ///     changes the members of groups is valid, so one creatable type is enough; the provider diagnostics name
    ///     the other types.
    /// </remarks>
    internal static void Check(
        List<(ScimChannel Channel, ScimChannelPolicy Policy)> compiled,
        List<string> errors
    )
    {
        foreach (var (channel, policy) in compiled)
        {
            if ((channel.Operations & ScimChannelOperations.Create) == 0)
            {
                continue;
            }

            var written = Missing(policy)
                .ToArray();

            if (written.Length == 0
                || written.Any(type => type.Attributes.Length == 0))
            {
                continue;
            }

            var types = string.Join(
                "; ",
                written
                    .Select(type => $"resource type '{type.Type.Name}' requires {string.Join(", ", type.Attributes)}")
                    .ToArray());

            errors.Add($"Channel '{channel.Id}' may create resources but no write grant covers: {types}.");
        }
    }

    /// <summary>Returns every resource type the channel writes with the required attributes no grant covers.</summary>
    internal static IEnumerable<(ScimResourceTypeDefinition Type, string[] Attributes)> Missing(
        ScimChannelPolicy policy
    ) => policy
        .Resources
        .Where(resource => resource.Writes.Count != 0)
        .Select(resource => (resource.Type, Missing(resource)
            .ToArray()));

    private static IEnumerable<string> Missing(
        ScimChannelResourcePolicy resource
    )
    {
        var type = resource.Type;
        foreach (var attribute in type.BaseSchema.Attributes.Where(MustBeSent))
        {
            foreach (var path in Missing(resource, type.BaseSchema.Id, attribute))
            {
                yield return path;
            }
        }

        foreach (var schema in type
            .Extensions
            .Where(extension => extension.Required)
            .Select(extension => extension.Schema))
        {
            foreach (var attribute in schema.Attributes.Where(MustBeSent))
            {
                foreach (var path in Missing(resource, schema.Id, attribute))
                {
                    yield return schema.Id + ":" + path;
                }
            }
        }
    }

    private static IEnumerable<string> Missing(
        ScimChannelResourcePolicy resource,
        string schema,
        ScimAttributeDefinition attribute
    )
    {
        if (resource.Writes.Any(write => Covers(write, schema, attribute.Name)))
        {
            return [];
        }

        var parts = resource
            .Writes
            .Where(write => write.Schema == schema
                && write.Path.StartsWith(attribute.Name + ".", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        return parts.Length == 0
            ? [attribute.Name]
            : attribute
                .SubAttributes
                .Where(MustBeSent)
                .Select(child => attribute.Name + "." + child.Name)
                .Where(path => !parts.Any(write => Covers(write, schema, path)));
    }

    private static bool Covers(
        (string Schema, string Path, string? TypeValue) write,
        string schema,
        string path
    ) => write.Schema == schema && string.Equals(write.Path, path, StringComparison.OrdinalIgnoreCase);

    private static bool MustBeSent(
        ScimAttributeDefinition attribute
    ) => attribute is { Required: true, Mutability: not ScimMutability.ReadOnly };
}
