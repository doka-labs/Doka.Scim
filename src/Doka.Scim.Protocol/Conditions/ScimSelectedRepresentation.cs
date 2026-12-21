namespace Doka.Scim.Protocol.Conditions;

/// <summary>A serialized individual representation and its strong, variant-specific entity tag.</summary>
[PublicAPI]
public sealed class ScimSelectedRepresentation
{
    private static readonly UTF8Encoding s_utf8 = new(false, true);

    private ScimSelectedRepresentation(
        string tag,
        byte[] body,
        string mediaType,
        bool gzip
    )
    {
        EntityTag = tag;
        Body = body;
        MediaType = mediaType;
        Gzip = gzip;
    }

    /// <summary>The quoted HTTP entity tag for these representation bytes.</summary>
    public string EntityTag { get; }

    /// <summary>Gets the encoded representation bytes.</summary>
    internal byte[] Body { get; }

    /// <summary>Gets the negotiated media type of the representation.</summary>
    internal string MediaType { get; }

    /// <summary>Gets whether the bytes use the deterministic gzip encoding.</summary>
    internal bool Gzip { get; }

    /// <summary>
    ///     Creates a representation from the final authorized projection and confirmed resource revision.
    /// </summary>
    /// <param name="projected">The resource after field authorization, projection and derived values.</param>
    /// <param name="revision">The committed store revision.</param>
    /// <param name="scope">The trusted tenant and provisioning source.</param>
    /// <param name="variant">A stable host key covering applicable schema, codec and authorization variants.</param>
    /// <param name="includeVersion">Whether the final projection permits meta.version.</param>
    /// <param name="gzip">Selects the deterministic gzip encoding for this representation.</param>
    /// <param name="mediaType">The negotiated SCIM response media type.</param>
    public static ScimSelectedRepresentation Create(
        JsonObject projected,
        long revision,
        ScimProvisioningScope scope,
        string variant,
        bool includeVersion,
        bool gzip = false,
        string mediaType = "application/scim+json"
    )
    {
        ArgumentNullException.ThrowIfNull(projected);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(variant);
        ArgumentNullException.ThrowIfNull(mediaType);
        if (mediaType is not ("application/json" or "application/scim+json"))
        {
            throw new ArgumentException("Expected a negotiated SCIM JSON media type.", nameof(mediaType));
        }

        var document = projected
            .DeepClone()
            .AsObject();

        var meta = document[ScimAttributeNames.Meta]
            ?.AsObject();

        if (includeVersion)
        {
            meta ??= new JsonObject();
            document[ScimAttributeNames.Meta] ??= meta;

            // WHY: A fixed placeholder prevents the validator from hashing its own value.
            meta[ScimAttributeNames.Version] = string.Empty;
        }
        else
        {
            meta?.Remove(ScimAttributeNames.Version);
        }

        var basis = Encode(document, gzip);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(digest, "Doka.Scim representation 1");
        Append(digest, scope.TenantId);
        Append(digest, scope.SourceId);
        Append(digest, variant);
        Append(digest, mediaType);
        Append(
            digest,
            gzip
                ? "gzip"
                : "identity");

        Span<byte> revisionBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(revisionBytes, revision);
        digest.AppendData(revisionBytes);
        digest.AppendData(basis);
        var tag = string.Concat("\"", Convert.ToHexStringLower(digest.GetHashAndReset()), "\"");
        if (includeVersion && meta is not null)
        {
            meta[ScimAttributeNames.Version] = tag;
            basis = Encode(document, gzip);
        }

        return new ScimSelectedRepresentation(tag, basis, mediaType, gzip);
    }

    internal static ScimSelectedRepresentation FromBytes(
        string mediaType,
        byte[] bytes
    )
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, mediaType);
        hash.AppendData(bytes);

        return new ScimSelectedRepresentation(
            string.Concat("\"", Convert.ToHexStringLower(hash.GetHashAndReset()), "\""),
            bytes,
            mediaType,
            false);
    }

    internal static ScimSelectedRepresentation FromCommittedResult(
        string entityTag,
        JsonObject document,
        string mediaType
    ) => new(entityTag, Encode(document, false), mediaType, false);

    private static void Append(
        IncrementalHash digest,
        string value
    )
    {
        var utf8 = s_utf8.GetBytes(value);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, utf8.Length);
        digest.AppendData(length);
        digest.AppendData(utf8);
    }

    private static byte[] Encode(
        JsonObject document,
        bool gzip
    )
    {
        if (!gzip)
        {
            return JsonSerializer.SerializeToUtf8Bytes(document);
        }

        using var buffer = new MemoryStream();
        using (var stream = new GZipStream(buffer, CompressionLevel.Fastest, true))
        {
            JsonSerializer.Serialize(stream, document);
        }

        return buffer.ToArray();
    }
}
