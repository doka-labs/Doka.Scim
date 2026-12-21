namespace Doka.Scim.Protocol;

internal static class ScimServiceBase
{
    internal static string ResourceLocation(
        string serviceBase,
        ScimResourceTypeDefinition type,
        string id
    ) => ResourceLocation(serviceBase, type.Endpoint, id);

    internal static string ResourceLocation(
        string? serviceBase,
        string endpoint,
        string id
    )
    {
        var path = "/" + endpoint.Trim('/') + "/" + Uri.EscapeDataString(id);

        return serviceBase is null
            ? path
            : new Uri(serviceBase.TrimEnd('/') + path, UriKind.Absolute).AbsoluteUri;
    }

    internal static ScimResourceTypeDefinition? ResolveSubjectType(
        string subjectUri,
        ImmutableArray<ScimResourceTypeDefinition> types,
        Uri? serviceBase
    )
    {
        var path = ScimReferenceUri.NormalizePathEscapes(subjectUri);

        return path.StartsWith('/')
            ? InstanceCollection(path.AsSpan(1), types, serviceBase)
            : null;
    }

    internal static ScimResourceTypeDefinition? ResolveCollection(
        string path,
        IReadOnlyList<ScimResourceTypeDefinition> types
    )
    {
        var key = ScimReferenceUri.NormalizePathEscapes(path);
        return types.FirstOrDefault(type => type.EndpointComparisonPath == key);
    }

    internal static string ReferenceRoot(
        Uri serviceBase
    )
    {
        var path = ScimReferenceUri.NormalizePathEscapes(serviceBase.AbsolutePath);

        return path.EndsWith("/v2/", StringComparison.Ordinal)
            ? path[..^3]
            : path;
    }

    internal static string ComparisonRoot(
        Uri serviceBase,
        ImmutableArray<ScimResourceTypeDefinition> types
    )
    {
        var root = ReferenceRoot(serviceBase);

        // WHY: A literal v2 collection can otherwise share its key with a different collection under the v2 mount.
        return serviceBase.AbsolutePath.EndsWith("/v2/", StringComparison.Ordinal)
            && types.Any(type => type
                .EndpointComparisonPath
                .AsSpan()
                .Trim('/')
                .StartsWith("v2/", StringComparison.Ordinal))
                ? root + "v2/"
                : root;
    }

    internal static ScimResourceTypeDefinition? InstanceCollection(
        ReadOnlySpan<char> path,
        ImmutableArray<ScimResourceTypeDefinition> types,
        Uri? serviceBase
    )
    {
        var last = path.LastIndexOf('/');
        if (last < 1
            || last == path.Length - 1)
        {
            return null;
        }

        var collection = path[..last];
        var first = collection.IndexOf('/');
        if (serviceBase is null
            || first < 0)
        {
            return Match(collection, types);
        }

        var prefix = collection[..first];
        if (!IsVersion(prefix))
        {
            return Match(collection, types);
        }

        // WHY: The actual mount and registered collection take precedence over a historical version alias.
        var suffix = collection[(first + 1)..];

        return prefix is "v2" && serviceBase.AbsolutePath.EndsWith("/v2/", StringComparison.Ordinal)
            ? Match(suffix, types) ?? Match(collection, types)
            : Match(collection, types) ?? Match(suffix, types);
    }

    private static bool IsVersion(
        ReadOnlySpan<char> segment
    ) => segment.Length >= 2
        && segment[0] == 'v'
        && segment[1..]
            .IndexOfAnyExceptInRange('0', '9')
        < 0;

    private static ScimResourceTypeDefinition? Match(
        ReadOnlySpan<char> path,
        ImmutableArray<ScimResourceTypeDefinition> types
    )
    {
        foreach (var type in types)
        {
            if (path.SequenceEqual(
                type
                    .EndpointComparisonPath
                    .AsSpan()
                    .Trim('/')))
            {
                return type;
            }
        }

        return null;
    }

    internal static bool HasUserInfo(
        Uri uri
    ) => uri.GetComponents(UriComponents.UserInfo | UriComponents.KeepDelimiter, UriFormat.UriEscaped)
            .Length
        != 0;

    internal static void Validate(
        Uri serviceBase
    )
    {
        ArgumentNullException.ThrowIfNull(serviceBase);
        if (!serviceBase.IsAbsoluteUri
            || serviceBase.Scheme is not ("http" or "https")
            || HasUserInfo(serviceBase)
            || serviceBase.Query.Length != 0
            || serviceBase.Fragment.Length != 0)
        {
            throw new ArgumentException(
                "Expected an absolute HTTP service base address with no credentials, query, or fragment.",
                nameof(serviceBase));
        }
    }
}
