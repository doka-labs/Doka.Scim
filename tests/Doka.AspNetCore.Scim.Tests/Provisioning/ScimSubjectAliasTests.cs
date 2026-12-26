using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimSubjectAliasTests
{
    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task SendMe_HostWithoutASubjectResolver_Returns501WithoutEffect(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var before = await StoredAsync(host, cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(new HttpMethod(method), "/Me", cancellationToken, Body(method));
        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
        ScimTestExchange.AssertError(error, "501", null, "The subject alias is unavailable.");
        Assert.Null(response.Headers.Location);
        Assert.Equal(before, await StoredAsync(host, cancellationToken));
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task SendMe_SubjectAliasSwitchedOff_Returns501WithoutEffect(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(me: false, cancellationToken);
        await BindAsync(host, cancellationToken);
        var before = await StoredAsync(host, cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(new HttpMethod(method), "/Me", cancellationToken, Body(method));
        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
        ScimTestExchange.AssertError(error, "501", null, "The subject alias is disabled.");
        Assert.Null(response.Headers.Location);
        Assert.Equal(before, await StoredAsync(host, cancellationToken));
    }

    [Theory]
    [InlineData("/Me", "delete")]
    [InlineData("/Me", "get")]
    [InlineData("/Users/{id}", "delete")]
    [InlineData("/Users/{id}", "get")]
    public async Task SendRequest_MethodNotInUppercaseOnTheWire_Returns501AndKeepsTheUser(
        string path,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(me: true, cancellationToken);
        var id = await BindAsync(host, cancellationToken);
        var target = ScimProviderTestHost.BasePath + path.Replace("{id}", id, StringComparison.Ordinal);

        // Act
        var (status, body) = await ScimRawExchange.SendAsync(host.Address, method, target, "client", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, status);
        ScimTestExchange.AssertError(body, "501", null, "Unknown method.");
        using var user = await host.ExchangeAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, user.StatusCode);
    }

    [Fact]
    public async Task GetMe_SubjectAliasSwitchedOn_ReturnsTheBoundUserUnderItsPermanentLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(me: true, cancellationToken);
        var id = await BindAsync(host, cancellationToken);
        var expected = new Uri(ScimProviderTestPolicy.ServiceBase + "/Users/" + id);

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Get, "/Me", cancellationToken);
        var user = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location);
        Assert.Equal(id, user.Id());
        Assert.Equal(
            expected.AbsoluteUri,
            user
                .GetProperty("meta")
                .GetProperty("location")
                .GetString());
    }

    [Fact]
    public async Task PatchMe_TwoOperationsUnderALimitOfTwo_AppliesThemInOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(me: true, cancellationToken, maximumPatchOperations: 2);
        var id = await BindAsync(host, cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Patch, "/Me", cancellationToken, LimitPatch(2));
        var user = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "Changed 2",
            user
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task PatchMe_ThreeOperationsUnderALimitOfTwo_Returns400WithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(me: true, cancellationToken, maximumPatchOperations: 2);
        await BindAsync(host, cancellationToken);
        var before = await StoredAsync(host, cancellationToken);

        // Act
        var (status, error) = await host.AnswerAsync(HttpMethod.Patch, "/Me", cancellationToken, LimitPatch(3));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        ScimTestExchange.AssertError(error, "400", null, "The PATCH operation count exceeds the configured limit.");
        Assert.Equal(before, await StoredAsync(host, cancellationToken));
    }

    [Fact]
    public async Task PostBulk_DatabaseFailureWhileBindingMe_Returns500WithoutRunningAnyOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(me: true, cancellationToken);
        await BindAsync(host, cancellationToken);
        var before = await StoredAsync(host, cancellationToken);
        var subject = host.Services.GetRequiredService<Subject>();
        subject.DatabaseFails = true;

        var bulk = $$"""{"schemas":["{{ScimTestExchange.BulkSchema}}"],"Operations":["""
            + $$"""{"method":"PATCH","path":"/Me","data":{{Body("PATCH")}}},"""
            + $$"""{"method":"POST","path":"/Users","bulkId":"other","data":{{Body("POST")}}}]}""";

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Post, "/Bulk", cancellationToken, bulk);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        subject.DatabaseFails = false;

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        using var error = JsonDocument.Parse(text);
        ScimTestExchange.AssertFailureDetail(
            "The Bulk request could not be confirmed.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.DoesNotContain("Injected", text, StringComparison.Ordinal);
        Assert.Equal(before, await StoredAsync(host, cancellationToken));
    }

    private static Task<ScimProviderTestHost> StartAsync(
        bool me,
        CancellationToken cancellationToken,
        int maximumPatchOperations = 100
    )
    {
        var subject = new Subject();
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = new ScimServiceCapabilities(
                [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer token.")]) { Me = me },
            ConfigureServices = services => services
                .AddSingleton(subject)
                .AddSingleton<IScimMeResolver>(subject)
                .AddSingleton(new ScimRequestBodyOptions { MaximumPatchOperations = maximumPatchOperations }),
        };

        return ScimProviderTestHost.StartAsync(policy, cancellationToken);
    }

    private static async Task<string> BindAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var id = (await host.CreateUserAsync("subject", cancellationToken)).Id();
        host.Services.GetRequiredService<Subject>()
            .ResourceId = id;

        return id;
    }

    private static string LimitPatch(
        int operations
    ) => $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
        + string.Join(
            ",",
            Enumerable
                .Range(1, operations)
                .Select(index => $$"""{"op":"replace","path":"displayName","value":"Changed {{index}}"}"""))
        + "]}";

    private static string? Body(
        string method
    ) => method switch
    {
        "POST" or "PUT" => $$"""{"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"aliased"}""",
        "PATCH" => $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
            + $$"""{"op":"replace","path":"displayName","value":"Changed"}]}""",
        _ => null,
    };

    private static async Task<string> StoredAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var users = await host.ReadAsync(HttpMethod.Get, "/Users?sortBy=id", HttpStatusCode.OK, cancellationToken);

        return string.Join(
            '\n',
            await host.CountAsync<ScimJournalEntry>(cancellationToken),
            await host.CountAsync<ScimResourceRecord>(cancellationToken),
            users.GetRawText());
    }

    private sealed class Subject : IScimMeResolver
    {
        internal string? ResourceId { get; set; }

        internal bool DatabaseFails { get; set; }

        public ValueTask<ScimMeBinding?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        ) => DatabaseFails
            ? throw new SqliteException("Injected database failure.", 10)
            : ValueTask.FromResult<ScimMeBinding?>(
                new ScimMeBinding(
                    ScimProviderTestPolicy.TenantId,
                    ScimProviderTestPolicy.SourceId,
                    ScimIdentityResourceTypes.User,
                    ResourceId));
    }
}
