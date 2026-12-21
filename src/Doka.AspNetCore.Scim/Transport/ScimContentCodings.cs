namespace Doka.AspNetCore.Scim.Transport;

internal static class ScimContentCodings
{
    internal static DecompressionMethods[] ReadCodings(
        HttpRequest request
    )
    {
        var names = request.Headers.GetCommaSeparatedValues(ScimHttpHeaders.ContentEncoding);
        if (names.Length == 0)
        {
            return [];
        }

        var codings = new DecompressionMethods[names.Length];
        for (var index = 0; index < names.Length; index++)
        {
            var name = names[index];
            if (name.Equals("br", StringComparison.OrdinalIgnoreCase))
            {
                codings[index] = DecompressionMethods.Brotli;
            }
            else if (name.Equals("deflate", StringComparison.OrdinalIgnoreCase))
            {
                codings[index] = DecompressionMethods.Deflate;
            }
            else if (name.Equals("gzip", StringComparison.OrdinalIgnoreCase)
                || name.Equals("x-gzip", StringComparison.OrdinalIgnoreCase))
            {
                codings[index] = DecompressionMethods.GZip;
            }
            else
            {
                request.HttpContext.Response.Headers.AcceptEncoding = "br, deflate, gzip";
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.UnsupportedMediaType,
                    null,
                    "The request content coding is unsupported.");
            }
        }

        return codings;
    }
}
