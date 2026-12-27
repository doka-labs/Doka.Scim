namespace Doka.Scim.Protocol.Channels;

/// <summary>Requires a rank from every channel of a tenant that writes a field another channel also writes.</summary>
/// <remarks>
///     A grant of a whole attribute covers its sub-attributes and the elements of every type value, so it overlaps a
///     finer grant of another channel. The check names the finer field, because the rank of a whole attribute
///     reaches it.
/// </remarks>
internal static class ScimChannelRankRule
{
    /// <summary>Adds one message per field that two channels of a tenant write without a rank from each.</summary>
    internal static void Check(
        List<(ScimChannel Channel, ScimChannelPolicy Policy)> compiled,
        List<string> errors
    )
    {
        var reported = new HashSet<string>(StringComparer.Ordinal);
        var tenants = compiled.GroupBy(
            item => item.Channel.TenantId ?? ScimChannelRegistry.DefaultTenant,
            StringComparer.Ordinal);

        foreach (var tenant in tenants)
        {
            var channels = tenant.ToList();
            for (var first = 0; first < channels.Count; first++)
            {
                for (var second = first + 1; second < channels.Count; second++)
                {
                    foreach (var message in Conflicts(tenant.Key, channels[first], channels[second]))
                    {
                        if (reported.Add(message))
                        {
                            errors.Add(message);
                        }
                    }
                }
            }
        }
    }

    private static IEnumerable<string> Conflicts(
        string tenant,
        (ScimChannel Channel, ScimChannelPolicy Policy) first,
        (ScimChannel Channel, ScimChannelPolicy Policy) second
    ) => from one in first.Policy.Resources
        from other in second.Policy.Resources
        where one.Type.Name == other.Type.Name
        from left in one.Writes
        from right in other.Writes
        let field = Overlap(one, left, right)
        where field is { } shared
            && (one.Rank(shared.Schema, shared.Path, shared.TypeValue) is null
                || other.Rank(shared.Schema, shared.Path, shared.TypeValue) is null)
        select $"Channels '{first.Channel.Id}' and '{second.Channel.Id}' of tenant '{tenant}' both write field "
            + $"'{Name(one.Type, field.Value)}' of resource type '{one.Type.Name}'; each of them needs a rank.";

    /// <summary>Returns the finer of two write grants when they cover a common field, or null.</summary>
    private static (string Schema, string Path, string? TypeValue)? Overlap(
        ScimChannelResourcePolicy policy,
        (string Schema, string Path, string? TypeValue) left,
        (string Schema, string Path, string? TypeValue) right
    )
    {
        if (!string.Equals(left.Schema, right.Schema, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.Equals(left.Path, right.Path, StringComparison.OrdinalIgnoreCase))
        {
            return left.TypeValue is null
                ? right
                : right.TypeValue is null
                || policy.IsSameType(left.Schema, left.Path, left.TypeValue, right.TypeValue)
                    ? left
                    : null;
        }

        return right.Path.StartsWith(left.Path + ".", StringComparison.OrdinalIgnoreCase)
            ? right
            : left.Path.StartsWith(right.Path + ".", StringComparison.OrdinalIgnoreCase)
                ? left
                : null;
    }

    private static string Name(
        ScimResourceTypeDefinition type,
        (string Schema, string Path, string? TypeValue) field
    )
    {
        var path = field.TypeValue is null
            ? field.Path
            : field.Path + "[type eq " + JsonSerializer.Serialize(field.TypeValue) + "]";

        return string.Equals(field.Schema, type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase)
            ? path
            : field.Schema + ":" + path;
    }
}
