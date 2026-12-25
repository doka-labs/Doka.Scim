using System.IO;
using System.IO.Compression;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>The body limit counts decoded octets, whatever the transfer or character encoding.</summary>
public sealed class ScimEncodedBodyLimitTests
{
    private const int DefaultBodyBytes = 10485760;
    private const string AssetSchema = "urn:example:asset";
    private const string Needle = "needle";

    private static readonly ScimResourceTypeDefinition s_asset = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(AssetSchema, "Asset", [new ScimAttributeDefinition("label", ScimAttributeType.Text)]));

    public static TheoryData<string, string, string> Bodies() => new()
    {
        { "/Users", "user", "gzip" },
        { "/Users", "user", "octets" },
        { "/Users", "user", "escape" },
        { "/Assets", "asset", "plain" },
        { "/Assets", "asset", "gzip" },
        { "/Assets", "asset", "octets" },
        { "/Users/.search", "search", "gzip" },
        { "/Users/.search", "search", "octets" },
    };

    [Theory]
    [MemberData(nameof(Bodies))]
    public async Task Post_DecodedBodyOneByteOverTheLimit_Returns413WithoutEffectOrSearch(
        string path,
        string kind,
        string encoding
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var commands = new SearchedValues();
        await using var host = await StartAsync(commands, cancellationToken);

        // Act
        using var response = await PostAsync(
            host,
            path,
            Body(kind, encoding, DefaultBodyBytes + 1),
            encoding == "gzip",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.False(commands.SawNeedle);
        Assert.Equal(0, await host.CountAsync<ScimResourceRecord>(cancellationToken));
        Assert.Equal(0, await host.CountAsync<ScimJournalEntry>(cancellationToken));
        Assert.Equal(0, await host.CountAsync<ScimDeliveryMessage>(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(Bodies))]
    public async Task Post_DecodedBodyOfExactlyTheLimit_IsProcessed(
        string path,
        string kind,
        string encoding
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(new SearchedValues(), cancellationToken);

        // Act
        using var response = await PostAsync(
            host,
            path,
            Body(kind, encoding, DefaultBodyBytes),
            encoding == "gzip",
            cancellationToken);

        // Assert
        Assert.Equal(
            kind == "search"
                ? HttpStatusCode.OK
                : HttpStatusCode.Created,
            response.StatusCode);
    }

    private static Task<ScimProviderTestHost> StartAsync(
        SearchedValues commands,
        CancellationToken cancellationToken
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_asset],
            Interceptors = [commands],
            DeliveryProfile = new ScimDeliveryProfile(
                ScimProviderTestPolicy.TenantId,
                ScimProviderTestPolicy.SourceId,
                "directory",
                "users",
                1,
                ScimIdentityResourceTypes.User,
                [new ScimFilterPath(null, "userName", null)]),
        };

        policy.ProvisionedTypes.Add("Asset");

        return ScimProviderTestHost.StartAsync(policy, cancellationToken);
    }

    private static byte[] Body(
        string kind,
        string encoding,
        int bytes
    )
    {
        // WHY: One character of two octets makes the octet count differ from the character count; one escape makes the
        // sent text longer than the decoded name.
        var name = Needle
            + encoding switch
            {
                "octets" => "\u00e9",
                "escape" => "\\u00e9",
                _ => "",
            };

        var text = kind switch
        {
            "user" => $$"""{"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"{{name}}"}""",
            "asset" => $$"""{"schemas":["{{AssetSchema}}"],"label":"{{name}}"}""",
            _ => $$"""{"schemas":["{{ScimTestExchange.SearchSchema}}"],"filter":"userName eq \"{{name}}\""}""",
        };

        var content = new byte[bytes];
        content
            .AsSpan()
            .Fill((byte)' ');

        Encoding.UTF8.GetBytes(text, content);

        return content;
    }

    private static async Task<HttpResponseMessage> PostAsync(
        ScimProviderTestHost host,
        string path,
        byte[] body,
        bool compress,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(ScimProviderTestHost.BasePath + path, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Content = new ByteArrayContent(
            compress
                ? await CompressAsync(body, cancellationToken)
                : body);

        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/scim+json");
        if (compress)
        {
            request.Content.Headers.ContentEncoding.Add("gzip");
        }

        return await host.Client.SendAsync(request, cancellationToken);
    }

    private static async Task<byte[]> CompressAsync(
        byte[] body,
        CancellationToken cancellationToken
    )
    {
        using var output = new MemoryStream();
        await using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            await gzip.WriteAsync(body, cancellationToken);
        }

        return output.ToArray();
    }

    /// <summary>Notices a query that looks for the name of the refused search.</summary>
    private sealed class SearchedValues : DbCommandInterceptor
    {
        internal bool SawNeedle { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            SawNeedle |= command
                .Parameters
                .Cast<DbParameter>()
                .Any(parameter => parameter.Value is string text && text.Contains(Needle, StringComparison.Ordinal));

            return ValueTask.FromResult(result);
        }
    }
}
