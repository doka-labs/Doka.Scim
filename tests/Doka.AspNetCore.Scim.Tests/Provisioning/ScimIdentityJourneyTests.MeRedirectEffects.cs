namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData("User", "PUT")]
    [InlineData("User", "PATCH")]
    [InlineData("User", "DELETE")]
    [InlineData("Group", "PUT")]
    [InlineData("Group", "PATCH")]
    [InlineData("Group", "DELETE")]
    public async Task SendMe_RedirectingSubject_Returns308AndLeavesEveryStoredRowAsItWas(
        string type,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var group = type == "Group";
        var resource = group
            ? """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"alias"}"""
            : """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alias","displayName":"alias"}""";

        var body = method switch
        {
            "PUT" => resource.Replace("\"displayName\":\"alias\"", "\"displayName\":\"new\"", StringComparison.Ordinal),
            "PATCH" => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                + """{"op":"replace","path":"displayName","value":"new"}]}""",
            _ => null,
        };

        App.Services.GetRequiredService<Access>()
            .ServiceBase = new Uri(
            Assert
                .IsType<Uri>(Client.BaseAddress, exactMatch: false)
                .AbsoluteUri
                .TrimEnd('/'));

        using var created = await SendAsync(HttpMethod.Post, type + "s", "source-a", resource, cancellationToken);
        using var document = await ReadAsync(created, cancellationToken);
        var binding = App.Services.GetRequiredService<SubjectBinding>();
        binding.Type = group
            ? ScimIdentityResourceTypes.Group
            : ScimIdentityResourceTypes.User;

        binding.Id = document
            .RootElement
            .GetProperty("id")
            .GetString();

        binding.Redirect = true;
        var before = await RowCountsAsync(cancellationToken);

        // WHY: The fixture client follows redirects; this test needs one client that reports them instead.
        // ReSharper disable once ShortLivedHttpClient
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        client.Timeout = Timeout.InfiniteTimeSpan;

        using var request = new HttpRequestMessage(
            new HttpMethod(method),
            new Uri(Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false), "Me"));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
        }

        // Act
        using var redirected = await client.SendAsync(request, cancellationToken);
        var content = await redirected.Content.ReadAsByteArrayAsync(cancellationToken);
        var after = await RowCountsAsync(cancellationToken);
        using var current = await SendAsync(HttpMethod.Get, type + "s/" + binding.Id, "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PermanentRedirect, redirected.StatusCode);
        Assert.Equal(created.Headers.Location, redirected.Headers.Location);
        Assert.True(redirected.Headers.CacheControl?.NoStore);
        Assert.Empty(content);
        Assert.Equal(before, after);
        Assert.Equal(created.Headers.ETag, current.Headers.ETag);
    }

    private async Task<string[]> RowCountsAsync(
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<HostContext>();
        var tables = db
            .Model
            .GetEntityTypes()
            .Select(entity => entity.GetTableName())
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        List<string> counts = [];
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(cancellationToken);
        foreach (var table in tables)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM \"" + table + "\"";
            counts.Add(table + "=" + await command.ExecuteScalarAsync(cancellationToken));
        }

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return counts.ToArray();
    }
}
