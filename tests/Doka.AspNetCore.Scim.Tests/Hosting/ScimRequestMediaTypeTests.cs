namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimRequestMediaTypeTests
{
    private const string Formats = "application/scim+json, application/json";

    private static readonly ScimResourceTypeDefinition s_contractor = new(
        "Contractor",
        "/Contractors",
        ScimIdentitySchemas.User);

    // WHY: Each entry names the status and the journal growth of an accepted body and whether its 415 answer
    // advertises the PATCH formats, so the cases compare against the table instead of deriving them.
    private static readonly MediaEntry[] s_entries =
    [
        new("PUT /Users/{id}", HttpStatusCode.OK, 1, null),
        new("PATCH /Users/{id}", HttpStatusCode.OK, 1, Formats),
        new("POST /Groups", HttpStatusCode.Created, 1, null),
        new("POST /Users/.search", HttpStatusCode.OK, 0, null),
        new("POST /.search", HttpStatusCode.OK, 0, null),
        new("POST /Bulk", HttpStatusCode.OK, 1, null),
        new("POST /Me", HttpStatusCode.Created, 1, null),
        new("PUT /Me", HttpStatusCode.OK, 1, null),
        new("PATCH /Me", HttpStatusCode.OK, 1, Formats),
        new("POST /Contractors", HttpStatusCode.Created, 1, null),
        new("PUT /Contractors/{id}", HttpStatusCode.OK, 1, null),
        new("PATCH /Contractors/{id}", HttpStatusCode.OK, 1, Formats),
    ];

    private static string BulkCreation
        => $$"""{"method":"POST","path":"/Users","bulkId":"one","data":{{User("bulked")}}}""";

    public static TheoryData<string, string, string?> UnsupportedRequests()
    {
        var data = new TheoryData<string, string, string?>();
        foreach (var entry in s_entries)
        {
            data.Add(entry.Entry, "text/plain", entry.AcceptPatch);
            data.Add(entry.Entry, "", entry.AcceptPatch);
        }

        foreach (var mediaType in (string[])
            [
                "application/xml", "application/scim+xml", "application/jsonx", "json",
                "text/plain, application/json", "text/json; charset=utf-8",
            ])
        {
            data.Add("PUT /Users/{id}", mediaType, null);
        }

        return data;
    }

    public static TheoryData<string, string?, HttpStatusCode, int> SupportedRequests()
    {
        var data = new TheoryData<string, string?, HttpStatusCode, int>();
        foreach (var entry in s_entries)
        {
            data.Add(entry.Entry, "application/json", entry.Success, entry.Journaled);
            data.Add(entry.Entry, null, entry.Success, entry.Journaled);
        }

        foreach (var mediaType in (string[])
            [
                "application/scim+json", "APPLICATION/SCIM+JSON", "Application/Json",
                "application/json; charset=iso-8859-1", "application/scim+json; profile=other",
            ])
        {
            data.Add("PUT /Users/{id}", mediaType, HttpStatusCode.OK, 1);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(UnsupportedRequests))]
    public async Task Send_BodyOfAnUnsupportedMediaType_Returns415WithoutEffect(
        string entry,
        string mediaType,
        string? acceptPatch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (method, path, body) = await PrepareAsync(host, entry, cancellationToken);
        var before = await StoredAsync(host, cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(method, path, cancellationToken, body, mediaType);
        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.ToString());
        ScimTestExchange.AssertError(error, "415", null, "The request media type is unsupported.");
        Assert.Equal(Formats, string.Join(", ", response.Headers.GetValues("Accept")));
        Assert.False(response.Headers.Contains("Accept-Encoding"));
        Assert.Equal(
            acceptPatch,
            response.Headers.TryGetValues("Accept-Patch", out var patchFormats)
                ? string.Join(", ", patchFormats)
                : null);

        Assert.Equal(before, await StoredAsync(host, cancellationToken));
    }

    [Theory]
    [InlineData("POST /Bulk")]
    [InlineData("POST /Contractors")]
    [InlineData("PUT /Users/{id}")]
    [InlineData("PATCH /Users/{id}")]
    [InlineData("POST /.search")]
    public async Task Send_BodyWithAnUnknownContentCoding_Returns415WithTheAcceptedCodingsWithoutEffect(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (method, path, body) = await PrepareAsync(host, entry, cancellationToken);
        var before = await StoredAsync(host, cancellationToken);
        using var content = new StringContent(body, Encoding.UTF8, "application/scim+json");
        content.Headers.ContentEncoding.Add("compress");
        using var request = new HttpRequestMessage(
            method,
            new Uri(ScimProviderTestHost.BasePath + path, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Content = content;

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);
        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.ToString());
        Assert.Equal(
            "415",
            error
                .GetProperty("status")
                .GetString());

        Assert.Equal("br, deflate, gzip", string.Join(", ", response.Headers.GetValues("Accept-Encoding")));
        Assert.False(response.Headers.Contains("Accept"));
        Assert.Equal(before, await StoredAsync(host, cancellationToken));
    }

    [Theory]
    [MemberData(nameof(SupportedRequests))]
    public async Task Send_BodyOfASupportedOrUndeclaredMediaType_IsProcessed(
        string entry,
        string? mediaType,
        HttpStatusCode success,
        int journaled
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (method, path, body) = await PrepareAsync(host, entry, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(method, path, cancellationToken, body, mediaType);
        var answer = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(success, response.StatusCode);

        Assert.NotEqual(
            ScimProviderTestHost.ErrorSchema,
            answer
                .GetProperty("schemas")[0]
                .GetString());

        Assert.Equal(journal + journaled, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    private static Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    )
    {
        var subject = new Subject();
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_contractor],
            ConfigureServices = services => services
                .AddSingleton(subject)
                .AddSingleton<IScimMeResolver>(subject),
        };

        policy.ProvisionedTypes.Add(s_contractor.Name);

        return ScimProviderTestHost.StartAsync(policy, cancellationToken);
    }

    /// <summary>Stores what the entry addresses and returns a request only its media type can make fail.</summary>
    private static async Task<(HttpMethod Method, string Path, string Body)> PrepareAsync(
        ScimProviderTestHost host,
        string entry,
        CancellationToken cancellationToken
    )
    {
        var user = (await host.CreateUserAsync("existing", cancellationToken)).Id();
        var contractor = (await host.ReadAsync(
            HttpMethod.Post,
            s_contractor.Endpoint,
            HttpStatusCode.Created,
            cancellationToken,
            User("engaged"))).Id();

        // The subject alias creates only for a caller without a resource and addresses the stored one otherwise.
        var subject = host.Services.GetRequiredService<Subject>();
        subject.ResourceId = entry == "POST /Me"
            ? null
            : user;

        var separator = entry.IndexOf(' ', StringComparison.Ordinal);
        var method = new HttpMethod(entry[..separator]);
        var path = entry[(separator + 1)..];
        var id = path.StartsWith("/Contractors", StringComparison.Ordinal)
            ? contractor
            : user;

        var body = (method.Method, path) switch
        {
            ("POST", "/Groups") => $$"""{"schemas":["{{ScimTestExchange.GroupSchema}}"],"displayName":"created"}""",
            ("POST", "/Bulk") =>
                $$"""{"schemas":["{{ScimTestExchange.BulkSchema}}"],"Operations":[{{BulkCreation}}]}""",
            ("POST", "/Users/.search" or "/.search") => $$"""{"schemas":["{{ScimTestExchange.SearchSchema}}"]}""",
            ("POST", _) => User("created"),
            ("PUT", "/Contractors/{id}") => User("engaged", ""","displayName":"Changed" """.TrimEnd()),
            ("PUT", _) => User("existing", ""","displayName":"Changed" """.TrimEnd()),
            _ => $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
                + $$"""{"op":"replace","path":"displayName","value":"Changed"}]}""",
        };

        return (method, path.Replace("{id}", id, StringComparison.Ordinal), body);
    }

    private static string User(
        string userName,
        string additionalMembers = ""
    ) => $$"""{"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"{{userName}}"{{additionalMembers}}}""";

    /// <summary>Everything a rejected request could have changed: every stored row count and both resources.</summary>
    private static async Task<string> StoredAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var users = await host.ReadAsync(HttpMethod.Get, "/Users?sortBy=id", HttpStatusCode.OK, cancellationToken);
        var contractors = await host.ReadAsync(
            HttpMethod.Get,
            s_contractor.Endpoint + "?sortBy=id",
            HttpStatusCode.OK,
            cancellationToken);

        return string.Join(
            '\n',
            await host.CountAsync<ScimJournalEntry>(cancellationToken),
            await host.CountAsync<ScimUser>(cancellationToken),
            await host.CountAsync<ScimGroup>(cancellationToken),
            await host.CountAsync<ScimResourceRecord>(cancellationToken),
            users.GetRawText(),
            contractors.GetRawText());
    }

    private sealed class Subject : IScimMeResolver
    {
        internal string? ResourceId { get; set; }

        public ValueTask<ScimMeBinding?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimMeBinding?>(
            new ScimMeBinding(
                ScimProviderTestPolicy.TenantId,
                ScimProviderTestPolicy.SourceId,
                ScimIdentityResourceTypes.User,
                ResourceId));
    }

    /// <summary>A request entry with the outcome of an accepted body and the PATCH formats of its 415 answer.</summary>
    private sealed record MediaEntry(
        string Entry,
        HttpStatusCode Success,
        int Journaled,
        string? AcceptPatch
    );
}
