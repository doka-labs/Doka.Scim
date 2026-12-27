using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimPatchResponseTests
{
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string ResetPasswordText = "Reset-7f3c-horse-battery-41";

    private const string PasswordPatchBody = $$"""
        {"schemas":["{{PatchSchema}}"],
        "Operations":[{"op":"replace","path":"password","value":"{{ResetPasswordText}}"}]}
        """;

    [Theory]
    [InlineData("/Users", "existing")]
    [InlineData("/Groups", "team")]
    public async Task Patch_OneOperationOverTheConfiguredCount_Returns400WithoutScimTypeOrEffect(
        string collection,
        string name
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                ConfigureServices = services => services.AddSingleton(
                    new ScimRequestBodyOptions { MaximumPatchOperations = 2 }),
            },
            cancellationToken);

        var created = await CreateAsync(host, collection, name, cancellationToken);
        var id = Assert.IsType<string>(
            created
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var attribute = collection == "/Users"
            ? "userName"
            : "displayName";

        var patch = Patch(attribute, "first", "second", "third");

        // Act
        using var response = await host.SendAsync(HttpMethod.Patch, collection + "/" + id, cancellationToken, patch);

        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, collection + "/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "400",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            "The PATCH operation count exceeds the configured limit.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.Equal(
            name,
            after
                .GetProperty(attribute)
                .GetString());

        Assert.Equal(
            created
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            after
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Theory]
    [InlineData("/Users", "existing")]
    [InlineData("/Groups", "team")]
    public async Task Patch_ExactlyTheConfiguredCount_AppliesEveryOperation(
        string collection,
        string name
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                ConfigureServices = services => services.AddSingleton(
                    new ScimRequestBodyOptions { MaximumPatchOperations = 2 }),
            },
            cancellationToken);

        var id = Assert.IsType<string>(
            (await CreateAsync(host, collection, name, cancellationToken))
            .GetProperty("id")
            .GetString(),
            exactMatch: false);

        var attribute = collection == "/Users"
            ? "userName"
            : "displayName";

        // Act
        var (patchedStatus, patched) = await host.AnswerAsync(
            HttpMethod.Patch,
            collection + "/" + id,
            cancellationToken,
            Patch(attribute, "first", "second"));

        // Assert
        Assert.Equal(HttpStatusCode.OK, patchedStatus);
        Assert.Equal(
            "second",
            patched
                .GetProperty(attribute)
                .GetString());
    }

    [Fact]
    public async Task Patch_OneHundredOperationsUnderTheDefault_AppliesThemInOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var path = "/Users/"
            + (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString();

        // Act
        var (status, patched) = await host.AnswerAsync(
            HttpMethod.Patch,
            path,
            cancellationToken,
            Patch("userName", Names(100)));

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            "name-99",
            patched
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task Patch_OneHundredAndOneOperationsUnderTheDefault_Returns400WithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var path = "/Users/"
            + (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString();

        // Act
        var (status, _) = await host.AnswerAsync(
            HttpMethod.Patch,
            path,
            cancellationToken,
            Patch("userName", Names(101)));

        var (_, after) = await host.AnswerAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(
            "existing",
            after
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("?excludedAttributes=displayName")]
    public async Task Patch_HostPrefersNoContentWithoutAnAttributeSelection_Answers204WithTheCurrentVersion(
        string query
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { PreferNoContentForPatch = true },
            cancellationToken);

        var id = Assert.IsType<string>(
            (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString(),
            exactMatch: false);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            "/Users/" + id + query,
            cancellationToken,
            Patch("userName", "changed"));

        // Assert
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        using var sameRepresentation = await host.SendAsync(HttpMethod.Get, "/Users/" + id + query, cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(
            "changed",
            after
                .GetProperty("userName")
                .GetString());

        Assert.Empty(body);
        Assert.False(response.Content.Headers.NonValidated.Contains("Content-Length"));
        Assert.Equal(sameRepresentation.Headers.ETag, response.Headers.ETag);
    }

    [Fact]
    public async Task Patch_HostPrefersNoContentWithAnAttributeSelection_Answers200WithTheSelectedResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { PreferNoContentForPatch = true },
            cancellationToken);

        var id = Assert.IsType<string>(
            (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString(),
            exactMatch: false);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            "/Users/" + id + "?attributes=userName",
            cancellationToken,
            Patch("userName", "changed"));

        // Assert
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "changed",
            after
                .GetProperty("userName")
                .GetString());

        using var document = JsonDocument.Parse(body);
        Assert.Equal(
            "changed",
            document
                .RootElement
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task Patch_DefaultHost_Returns200WithTheUpdatedResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = Assert.IsType<string>(
            (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString(),
            exactMatch: false);

        // Act
        var (patchedStatus, patched) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            Patch("userName", "changed"));

        // Assert
        Assert.Equal(HttpStatusCode.OK, patchedStatus);
        Assert.Equal(
            "changed",
            patched
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task Patch_PasswordReset_Returns200WithoutTheSecretInTheResponseOrTheLog()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { Log = log },
            cancellationToken);

        var id = Assert.IsType<string>(
            (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString(),
            exactMatch: false);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            PasswordPatchBody);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var verifiers = await host.CountAsync<ScimUser>(user => user.PasswordVerifier != null, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, verifiers);
        Assert.DoesNotContain("password", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ResetPasswordText, body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            log.Entries,
            entry => entry.Message.Contains(ResetPasswordText, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Patch_PasswordResetWithoutTheWriteGrant_Returns403WithoutTheSecretInTheResponseOrTheLog()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                Log = log,
                ChannelGrant = type => ScimTestChannels.Except(type, _ => false, path => path == "password"),
            },
            cancellationToken);

        var id = Assert.IsType<string>(
            (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString(),
            exactMatch: false);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            PasswordPatchBody);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        using var error = JsonDocument.Parse(body);
        var verifiers = await host.CountAsync<ScimUser>(user => user.PasswordVerifier != null, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(
            "403",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            "Attribute access denied.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.Equal(0, verifiers);
        Assert.DoesNotContain(ResetPasswordText, body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            log.Entries,
            entry => entry.Message.Contains(ResetPasswordText, StringComparison.Ordinal));
    }

    private static Task<JsonElement> CreateAsync(
        ScimProviderTestHost host,
        string collection,
        string name,
        CancellationToken cancellationToken
    ) => collection == "/Users"
        ? host.CreateUserAsync(name, cancellationToken)
        : host.ReadAsync(
            HttpMethod.Post,
            "/Groups",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"{{name}}"}""");

    private static string[] Names(
        int count
    ) => Enumerable
        .Range(0, count)
        .Select(index => "name-" + index.ToString(CultureInfo.InvariantCulture))
        .ToArray();

    private static string Patch(
        string attribute,
        params string[] values
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { PatchSchema },
            Operations = values.Select(value => new
            {
                op = "replace",
                path = attribute,
                value,
            }),
        });
}
