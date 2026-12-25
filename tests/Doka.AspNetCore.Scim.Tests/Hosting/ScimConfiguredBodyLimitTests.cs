using System.IO;
using System.IO.Compression;
using Doka.Scim.Protocol.Bulk;
using Microsoft.AspNetCore.Routing;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimConfiguredBodyLimitTests
{
    private const int BodyBytes = 700;
    private const int BulkBytes = 1500;
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";

    private static readonly ScimResourceTypeDefinition s_contractor = new(
        "Contractor",
        "/Contractors",
        ScimIdentitySchemas.User);

    // WHY: The second coding compresses the first one again, so its intermediate bytes pass the limit check as well.
    private static readonly string[] s_codings = ["", "gzip", "gzip, gzip"];

    public static MatrixTheoryData<string, string> Requests() => new(
        ["POST /Users", "POST /Me", "POST /Contractors", "POST /Users/.search", "POST /Bulk"],
        s_codings);

    [Theory]
    [MemberData(nameof(Requests))]
    public async Task Send_BodyOfExactlyTheConfiguredLimit_IsProcessed(
        string entry,
        string codings
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        using var response = await SendAsync(host, entry, codings, Limit(entry), cancellationToken);

        // Assert
        Assert.True(
            response.IsSuccessStatusCode,
            $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(cancellationToken)}");
    }

    [Theory]
    [MemberData(nameof(Requests))]
    public async Task Send_BodyOneByteOverTheConfiguredLimit_Returns413WithoutWriting(
        string entry,
        string codings
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        using var response = await SendAsync(host, entry, codings, Limit(entry) + 1, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, journal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task MapScimProvider_LimitNotPositive_ThrowsArgumentOutOfRange(
        int maxBodyBytes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            await using var host = await ScimProviderTestHost.StartAsync(
                new ScimProviderTestPolicy { MaxBodyBytes = maxBodyBytes },
                cancellationToken);
        });

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Fact]
    public async Task Send_BodyWithinTheHigherLimitOfItsMount_IsCreated()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            cancellationToken,
            group => group
                .MapGroup("/wide")
                .MapScimProvider(maxBodyBytes: 2 * BodyBytes));

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            "/wide" + "/Users",
            cancellationToken,
            Body("POST /Users")
                .PadRight(BodyBytes + 1));

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Send_BodyOverTheLimitOfItsMount_Returns413()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            cancellationToken,
            group => group
                .MapGroup("/wide")
                .MapScimProvider(maxBodyBytes: 2 * BodyBytes));

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            "" + "/Users",
            cancellationToken,
            Body("POST /Users")
                .PadRight(BodyBytes + 1));

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task GetGroup_ResponseLargerThanTheRequestLimit_ReturnsItInFull()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var group = await host.ReadAsync(
            HttpMethod.Post,
            "/Groups",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""{"schemas":["{{GroupSchema}}"],"displayName":"team"}""");

        var path = "/Groups/"
            + group
                .GetProperty("id")
                .GetString();

        for (var member = 0; member < 10; member++)
        {
            var user = await host.CreateUserAsync("member-" + member, cancellationToken);
            var patch = $$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"add","path":"members",
                "value":[{"value":"{{user.GetProperty("id").GetString()}}"}]}]}
                """;

            _ = await host.ReadAsync(HttpMethod.Patch, path, HttpStatusCode.OK, cancellationToken, patch);
        }

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, path, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        using var answer = JsonDocument.Parse(text);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(text.Length > BodyBytes);
        Assert.Equal(
            10,
            answer
                .RootElement
                .GetProperty("members")
                .GetArrayLength());
    }

    private static Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken,
        Action<RouteGroupBuilder>? mapHostRoutes = null
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            MaxBodyBytes = BodyBytes,
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_contractor],
            BulkOptions = new ScimBulkOptions { MaxPayloadBytes = BulkBytes },
            ConfigureServices = services => services.AddSingleton<IScimMeResolver, UnboundSubject>(),
        };

        policy.ProvisionedTypes.Add(s_contractor.Name);

        return ScimProviderTestHost.StartAsync(policy, cancellationToken, mapHostRoutes);
    }

    private static int Limit(
        string entry
    ) => entry == "POST /Bulk"
        ? BulkBytes
        : BodyBytes;

    private static async Task<HttpResponseMessage> SendAsync(
        ScimProviderTestHost host,
        string entry,
        string codings,
        int length,
        CancellationToken cancellationToken
    )
    {
        var bytes = Encoding.UTF8.GetBytes(
            Body(entry)
                .PadRight(length));

        foreach (var _ in codings.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            using var buffer = new MemoryStream();
            await using (var encoder = new GZipStream(buffer, CompressionLevel.Optimal, true))
            {
                await encoder.WriteAsync(bytes, cancellationToken);
            }

            bytes = buffer.ToArray();
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(ScimProviderTestHost.BasePath + entry["POST ".Length..], UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Content = new ByteArrayContent(bytes);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/scim+json");
        if (codings.Length > 0)
        {
            request.Content.Headers.Add("Content-Encoding", codings);
        }

        return await host.Client.SendAsync(request, cancellationToken);
    }

    private static string Body(
        string entry
    ) => entry switch
    {
        "POST /Users/.search" =>
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"filter":"userName pr"}""",
        "POST /Bulk" => $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{"method":"POST",
            "path":"/Users","bulkId":"one","data":{"schemas":["{{{UserSchema}}}"],"userName":"sized"}}]}
            """,
        _ => $$"""{"schemas":["{{UserSchema}}"],"userName":"sized"}""",
    };

    private sealed class UnboundSubject : IScimMeResolver
    {
        public ValueTask<ScimMeBinding?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimMeBinding?>(
            new ScimMeBinding(
                ScimProviderTestPolicy.TenantId,
                ScimProviderTestPolicy.SourceId,
                ScimIdentityResourceTypes.User,
                null));
    }
}
