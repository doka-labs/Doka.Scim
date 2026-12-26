namespace Doka.Scim.Protocol.Events;

/// <summary>Compares the disclosures of a publication target with the attributes a client can change.</summary>
internal static class ScimPublicationCoverage
{
    /// <summary>
    ///     Returns the changed paths a Full event for this target cannot carry: attributes the recipient may not read
    ///     and values no representation contains, such as a password. A field the channel of the feed cannot read
    ///     does not exist for the feed and is left out.
    /// </summary>
    internal static IEnumerable<string> Withheld(
        ScimPublicationTarget target,
        ScimResourceTypeDefinition type,
        ScimChannelResourcePolicy? channel
    )
    {
        var main = type.BaseSchema.Id;
        foreach (var name in new[] { ScimAttributeNames.Id, ScimAttributeNames.Schemas })
        {
            if (!Releases(target, main, name))
            {
                yield return name;
            }
        }

        foreach (var schema in type
            .Extensions
            .Select(extension => extension.Schema)
            .Prepend(type.BaseSchema))
        {
            var prefix = schema.Id == main
                ? string.Empty
                : schema.Id + ":";

            foreach (var attribute in schema.Attributes.Where(Changeable))
            {
                if (channel?.CanReadField(schema.Id, attribute.Name) == false)
                {
                    continue;
                }

                if (!Carries(target, schema.Id, prefix, attribute.Name, attribute))
                {
                    yield return prefix + attribute.Name;

                    continue;
                }

                foreach (var child in attribute.SubAttributes.Where(Changeable))
                {
                    var path = attribute.Name + "." + child.Name;
                    if (channel?.CanReadField(schema.Id, path) != false
                        && !Carries(target, schema.Id, prefix, path, child))
                    {
                        yield return prefix + path;
                    }
                }
            }
        }
    }

    private static bool Changeable(
        ScimAttributeDefinition attribute
    ) => attribute.Mutability != ScimMutability.ReadOnly;

    private static bool Carries(
        ScimPublicationTarget target,
        string schema,
        string prefix,
        string path,
        ScimAttributeDefinition attribute
    ) => ScimPublicationState.CanDisclose(attribute)
        && Releases(target, schema, path)
        && target.AllowsChangedPath(prefix + path);

    private static bool Releases(
        ScimPublicationTarget target,
        string schema,
        string path
    ) => target.AllowsSchema(schema)
        && target.AllowsField(schema, path)
        && target.Grant.Feed.Scope.CanReadSchema(schema)
        && target.Grant.Feed.Scope.CanReadField(schema, path);
}
