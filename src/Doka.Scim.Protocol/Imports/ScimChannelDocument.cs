namespace Doka.Scim.Protocol.Importing;

/// <summary>Reads the resource a SCIM operation returned to a channel that answers in its own format.</summary>
internal static class ScimChannelDocument
{
    /// <summary>Decodes the selected representation of the outcome into the resource.</summary>
    internal static JsonObject Read(
        ScimResourceOperationOutcome outcome
    )
    {
        if (outcome.Representation is not { } representation)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "The operation returned no representation.");
        }

        var bytes = representation.Body;
        if (representation.Gzip)
        {
            using var input = new MemoryStream(bytes);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            bytes = output.ToArray();
        }

        return JsonNode.Parse(bytes) as JsonObject
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "The operation returned no resource.");
    }
}
