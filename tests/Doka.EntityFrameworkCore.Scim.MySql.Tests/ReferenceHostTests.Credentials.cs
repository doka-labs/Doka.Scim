namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    private static readonly ScimProvisioningScope s_writerScope = new("tenant-a", "directory", "writer");

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PostUsers_PasswordAssignment_Returns201WithoutThePassword(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            "Users",
            "writer",
            ReferenceHost.PasswordUser("alice", "Private"),
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var representation = await response.Content.ReadAsStringAsync(TestCancellationToken);
        Assert.DoesNotContain(AssignedPasswordText, representation, StringComparison.Ordinal);
        using var body = JsonDocument.Parse(representation);
        Assert.False(body.RootElement.TryGetProperty("password", out _));
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PostUsers_SecondPasswordAssignment_GetsItsOwnIdWithoutThePassword(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var first = await host.CreateAsync("Users", "writer", ReferenceHost.PasswordUser("alice", "Private"));

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            "Users",
            "writer",
            ReferenceHost.PasswordUser(ReferenceHost.PrivateLogin, null),
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var representation = await response.Content.ReadAsStringAsync(TestCancellationToken);
        Assert.DoesNotContain(AssignedPasswordText, representation, StringComparison.Ordinal);
        using var body = JsonDocument.Parse(representation);
        Assert.NotEqual(
            first,
            body
                .RootElement
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUser_Anonymous_Returns401WithoutETagOrUserName(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();

        // Act
        using var response = await host.Client.GetAsync(
            new Uri(users.Resource, UriKind.Relative),
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.DoesNotContain(
            "alice",
            await response.Content.ReadAsStringAsync(TestCancellationToken),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PostUsers_TwoPasswordAssignments_StoreDistinctArgon2idVerifiers(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var first = await host.CreateAsync("Users", "writer", ReferenceHost.PasswordUser("alice", "Private"));

        // Act
        var second = await host.CreateAsync(
            "Users",
            "writer",
            ReferenceHost.PasswordUser(ReferenceHost.PrivateLogin, null));

        // Assert
        var verifiers = (await ReadPasswordUsersAsync(host, first, second))
            .Select(user => user.PasswordVerifier ?? throw new InvalidOperationException("A user has no verifier."))
            .ToArray();

        Assert.Equal(2, verifiers.Length);
        Assert.All(
            verifiers,
            verifier => Assert.Equal(
                ("argon2id", 19, 19456, 2, 1, 16, 32),
                (verifier.Algorithm, verifier.AlgorithmVersion, verifier.MemoryKiB, verifier.Iterations, verifier.Lanes,
                    verifier.Salt.Length, verifier.Tag.Length)));

        Assert.False(
            verifiers[0]
                .Salt
                .AsSpan()
                .SequenceEqual(verifiers[1].Salt));

        Assert.False(
            verifiers[0]
                .Tag
                .AsSpan()
                .SequenceEqual(verifiers[1].Tag));
    }

    [Theory]
    [InlineData("migrated", true)]
    [InlineData("migrated", false)]
    [InlineData("current", true)]
    [InlineData("current", false)]
    public async Task VerifyAsync_StoredPasswordVerifier_AcceptsOnlyTheExactPassword(
        string store,
        bool exact
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();
        var verifiers = (await ReadPasswordUsersAsync(host, users.FirstId, users.SecondId))
            .Select(user => user.PasswordVerifier ?? throw new InvalidOperationException("A user has no verifier."))
            .ToArray();

        await using var scope = host.Services.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<ScimCredentialProcessor>();
        var password = exact
            ? AssignedPasswordText
            : AssignedPasswordText.ToLowerInvariant();

        // Act
        List<bool> accepted = [];
        foreach (var verifier in verifiers)
        {
            accepted.Add(
                await processor.VerifyAsync(s_writerScope, verifier, password.AsMemory(), TestCancellationToken));
        }

        // Assert
        Assert.Equal([exact, exact], accepted);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PostUsers_TwoPasswordAssignments_KeepThePasswordOutOfAttributesAndJournal(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var first = await host.CreateAsync("Users", "writer", ReferenceHost.PasswordUser("alice", "Private"));

        // Act
        var second = await host.CreateAsync(
            "Users",
            "writer",
            ReferenceHost.PasswordUser(ReferenceHost.PrivateLogin, null));

        // Assert
        var keys = (await ReadPasswordUsersAsync(host, first, second))
            .Select(user => user.StorageKey)
            .ToArray();

        var attributes = await host.ReadStoreAsync(db => db
            .Set<ScimAttributeRecord>()
            .Where(row => keys.Contains(row.StorageKey))
            .Select(row => new
            {
                row.AttributePath,
                row.TextValue,
            })
            .ToListAsync(TestCancellationToken));

        Assert.DoesNotContain(
            attributes,
            row => row.AttributePath == "password" || row.TextValue == AssignedPasswordText);
        var entries = await host.ReadStoreAsync(db => db
            .Set<ScimJournalEntry>()
            .Where(row => keys.Contains(row.StorageKey))
            .Select(row => EF.Property<string?>(row, "ReleasedValues"))
            .ToListAsync(TestCancellationToken));

        Assert.Equal(2, entries.Count);
        Assert.All(
            entries,
            values => Assert.DoesNotContain(AssignedPasswordText, values ?? string.Empty, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUsers_PasswordFilterInTheQuery_Returns403SensitiveWithoutAPage(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await host.CreatePasswordUsersAsync();

        // Act
        using var response = await SendCredentialSearchAsync(host, "query");

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var error = await AssertNoPageAsync(response);
        Assert.Equal(
            "sensitive",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task SearchUsers_PasswordFilterInTheBody_Returns400InvalidFilterWithoutAPage(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await host.CreatePasswordUsersAsync();

        // Act
        using var response = await SendCredentialSearchAsync(host, "body");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var error = await AssertNoPageAsync(response);
        Assert.Equal(
            "invalidFilter",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Theory]
    [InlineData("migrated", "query")]
    [InlineData("migrated", "body")]
    [InlineData("current", "query")]
    [InlineData("current", "body")]
    public async Task SearchUsers_PasswordFilter_LogsOnePasswordAdmission(
        string store,
        string placement
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await host.CreatePasswordUsersAsync();
        var before = host.LogProbe.PasswordAdmissions;

        // Act
        using var response = await SendCredentialSearchAsync(host, placement);

        // Assert
        Assert.Equal(before + 1, host.LogProbe.PasswordAdmissions);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUsers_PrivateLoginInTheQuery_Returns403SensitiveWithoutDisclosingIt(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();
        var filter = "userName eq " + JsonSerializer.Serialize(users.Login);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "Users?filter=" + Uri.EscapeDataString(filter),
            "reader",
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var rejection = await response.Content.ReadAsStringAsync(TestCancellationToken);
        Assert.DoesNotContain(ReferenceLogProbe.Marker, rejection, StringComparison.Ordinal);
        using var error = JsonDocument.Parse(rejection);
        Assert.Equal(
            "sensitive",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task SearchUsers_PrivateLoginInTheBody_ReturnsOnlyThatUserWithoutDisclosingIt(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();
        var body = JsonSerializer.Serialize(
            new
            {
                schemas = s_searchSchemas,
                filter = "userName eq " + JsonSerializer.Serialize(users.Login),
                attributes = s_idOnly,
                startIndex = 1,
            });

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            "Users/.search",
            "reader",
            body,
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var page = await response.Content.ReadAsStringAsync(TestCancellationToken);
        Assert.DoesNotContain(ReferenceLogProbe.Marker, page, StringComparison.Ordinal);
        using var selected = JsonDocument.Parse(page);
        var match = Assert.Single(
            selected
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            users.SecondId,
            match
                .GetProperty("id")
                .GetString());
    }

    /// <summary>Reads the two stored users of the writing client by their ids, in that order.</summary>
    private static Task<ScimUser[]> ReadPasswordUsersAsync(
        ReferenceHost host,
        string firstId,
        string secondId
    ) => host.ReadStoreAsync(async db =>
    {
        var users = await (from resource in db.Set<ScimResourceRecord>()
                join user in db.Set<ScimUser>() on resource.StorageKey equals user.StorageKey
                where resource.TenantId == s_writerScope.TenantId
                    && resource.SourceId == s_writerScope.SourceId
                    && (resource.Id == firstId || resource.Id == secondId)
                select new
                {
                    resource.Id,
                    User = user,
                })
            .AsNoTracking()
            .ToListAsync(TestCancellationToken);

        return users
            .OrderBy(row => row.Id == firstId
                ? 0
                : 1)
            .Select(row => row.User)
            .ToArray();
    });

    /// <summary>Searches the users with a filter on the password, either in the query or in a search body.</summary>
    private static Task<HttpResponseMessage> SendCredentialSearchAsync(
        ReferenceHost host,
        string placement
    )
    {
        var filter = "password eq " + JsonSerializer.Serialize(AssignedPasswordText);

        return placement == "query"
            ? host.SendAsync(
                HttpMethod.Get,
                "Users?filter=" + Uri.EscapeDataString(filter),
                "reader",
                TestCancellationToken)
            : host.SendAsync(
                HttpMethod.Post,
                "Users/.search",
                "reader",
                JsonSerializer.Serialize(
                    new
                    {
                        schemas = s_searchSchemas,
                        filter,
                        count = 0,
                    }),
                TestCancellationToken);
    }

    private static async Task<JsonDocument> AssertNoPageAsync(
        HttpResponseMessage response
    )
    {
        Assert.True(response.Headers.CacheControl?.NoStore);
        var diagnostic = await response.Content.ReadAsStringAsync(TestCancellationToken);
        Assert.DoesNotContain(ReferenceLogProbe.Marker, diagnostic, StringComparison.Ordinal);
        var error = JsonDocument.Parse(diagnostic);
        Assert.False(error.RootElement.TryGetProperty("totalResults", out _));
        Assert.False(error.RootElement.TryGetProperty("Resources", out _));

        return error;
    }
}
