namespace Doka.Scim.Protocol.Async;

/// <summary>RFC 9264 linkset profile for Doka.Scim asynchronous Bulk result navigation.</summary>
[PublicAPI]
public static class ScimCompletionDirectory
{
    private const string ResultMediaType = "application/secevent+jwt";

    /// <summary>Identifies the Doka.Scim profile using an independently generated UUID URN.</summary>
    public const string Profile = "urn:uuid:c99bd400-4e88-4fb9-846f-5e322815655f";

    /// <summary>Builds only the links already authorized for the current caller.</summary>
    public static JsonObject Write(
        Uri directory,
        string txn,
        IEnumerable<int> visibleIndices
    )
    {
        ArgumentNullException.ThrowIfNull(txn);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(visibleIndices);
        var links = new JsonArray();
        HashSet<int> seen = [];
        foreach (var index in visibleIndices)
        {
            if (index < 0
                || !seen.Add(index))
            {
                throw new ArgumentException("Expected distinct nonnegative indices.", nameof(visibleIndices));
            }

            var text = index.ToString(CultureInfo.InvariantCulture);
            links.Add(
                new JsonObject
                {
                    ["href"] = directory.AbsoluteUri.TrimEnd('/') + "/" + text,
                    ["type"] = ResultMediaType,
                    ["scim-original-index"] = new JsonArray(text),
                    ["scim-transaction"] = new JsonArray(ScimSecurityEvents.BulkTransaction(txn, index)),
                });
        }

        return new JsonObject
        {
            ["linkset"] = links.Count == 0
                ? new JsonArray()
                : new JsonArray(
                    new JsonObject
                    {
                        ["anchor"] = directory.AbsoluteUri,
                        ["item"] = links,
                    }),
        };
    }

    /// <summary>
    ///     Reads unique, same-directory child links, validating index and transaction separately from link order.
    /// </summary>
    public static IReadOnlyDictionary<int, Uri> Read(
        JsonElement linkset,
        Uri directory,
        string transactionId
    )
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(transactionId);

        return ReadCore(linkset, directory, transactionId, null);
    }

    /// <summary>
    ///     Reads visible result links using trusted original-index-to-address bindings for this directory and
    ///     transaction.
    /// </summary>
    public static IReadOnlyDictionary<int, Uri> Read(
        JsonElement linkset,
        Uri directory,
        string transactionId,
        IReadOnlyDictionary<int, Uri> boundAddresses
    )
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(transactionId);
        ArgumentNullException.ThrowIfNull(boundAddresses);
        var addresses = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (index, address) in boundAddresses)
        {
            if (index < 0
                || address is not { IsAbsoluteUri: true }
                || !addresses.Add(address.AbsoluteUri))
            {
                throw new ArgumentException(
                    "Expected a distinct absolute address for each original operation.",
                    nameof(boundAddresses));
            }
        }

        return ReadCore(linkset, directory, transactionId, boundAddresses);
    }

    private static Dictionary<int, Uri> ReadCore(
        JsonElement linkset,
        Uri directory,
        string transactionId,
        IReadOnlyDictionary<int, Uri>? boundAddresses
    )
    {
        Dictionary<int, Uri> entries = [];
        if (linkset.ValueKind != JsonValueKind.Object
            || linkset.GetPropertyCount() != 1
            || !linkset.TryGetProperty("linkset", out var contexts)
            || contexts.ValueKind != JsonValueKind.Array)
        {
            throw Invalid();
        }

        if (contexts.GetArrayLength() == 0)
        {
            return entries;
        }

        var found = false;
        foreach (var context in contexts.EnumerateArray())
        {
            if (StringMember(context, "anchor") != directory.AbsoluteUri)
            {
                continue;
            }

            if (found)
            {
                throw Invalid();
            }

            found = true;
            var items = Member(context, "item");
            if (items.ValueKind != JsonValueKind.Array)
            {
                throw Invalid();
            }

            foreach (var item in items.EnumerateArray())
            {
                var text = Attribute(item, "scim-original-index");
                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                    || index.ToString(CultureInfo.InvariantCulture) != text
                    || Attribute(item, "scim-transaction") != ScimSecurityEvents.BulkTransaction(transactionId, index)
                    || !Ascii.EqualsIgnoreCase(StringMember(item, "type"), ResultMediaType)
                    || !Uri.TryCreate(StringMember(item, "href"), UriKind.Absolute, out var href))
                {
                    throw Invalid();
                }

                var expected = boundAddresses is null
                    ? directory.AbsoluteUri.TrimEnd('/') + "/" + text
                    : boundAddresses.GetValueOrDefault(index)
                        ?.AbsoluteUri;

                if (href.AbsoluteUri != expected
                    || !entries.TryAdd(index, href))
                {
                    throw Invalid();
                }
            }
        }

        return found
            ? entries
            : throw Invalid();
    }

    private static JsonElement Member(
        JsonElement element,
        string name
    )
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Invalid();
        }

        JsonElement value = default;
        foreach (var property in element.EnumerateObject())
        {
            if (!property.NameEquals(name))
            {
                continue;
            }

            if (value.ValueKind != JsonValueKind.Undefined)
            {
                throw Invalid();
            }

            value = property.Value;
        }

        return value.ValueKind == JsonValueKind.Undefined
            ? throw Invalid()
            : value;
    }

    private static string StringMember(
        JsonElement element,
        string name
    )
    {
        var value = Member(element, name);

        return value.ValueKind == JsonValueKind.String
            ? value.GetRequiredString()
            : throw Invalid();
    }

    private static string Attribute(
        JsonElement item,
        string name
    )
    {
        var values = Member(item, name);

        return values.ValueKind == JsonValueKind.Array
            && values.GetArrayLength() == 1
            && values[0].ValueKind == JsonValueKind.String
                ? values[0]
                    .GetRequiredString()
                : throw Invalid();
    }

    private static FormatException Invalid() => new("Invalid asynchronous Bulk completion directory.");
}
