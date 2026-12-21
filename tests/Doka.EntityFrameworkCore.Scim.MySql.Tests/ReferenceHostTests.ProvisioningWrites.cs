namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    private const string ConflictingSelectors = "?tenant=tenant-a&source=directory";

    private const string ProfileUpdate = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"displayName","value":"Updated profile"}]}
        """;

    private static readonly ReferenceHost.SignedRequest s_conflictingHints = new() { ConflictingInventoryHints = true };

    /// <summary>
    /// Gets each store with a writing client of another inventory and that inventory, while the requests carry hints
    /// for the inventory of the writer client.
    /// </summary>
    public static TheoryData<string, string, string, string> LocalAuthors
    {
        get
        {
            var data = new TheoryData<string, string, string, string>();
            foreach (var store in new[] { "migrated", "current" })
            {
                data.Add(store, "foreign-writer", "tenant-b", "directory");
                data.Add(store, "csv-writer", "tenant-a", "csv");
            }

            return data;
        }
    }

    /// <summary>Gets each store with a writing client of another inventory and the reader of that inventory.</summary>
    public static TheoryData<string, string, string> LocalReaders
    {
        get
        {
            var data = new TheoryData<string, string, string>();
            foreach (var store in new[] { "migrated", "current" })
            {
                data.Add(store, "foreign-writer", "foreign");
                data.Add(store, "csv-writer", "importer");
            }

            return data;
        }
    }

    /// <summary>Gets each store with a writing client of another inventory.</summary>
    public static TheoryData<string, string> LocalWriters
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var store in new[] { "migrated", "current" })
            {
                data.Add(store, "foreign-writer");
                data.Add(store, "csv-writer");
            }

            return data;
        }
    }

    public static TheoryData<string, string, string> ForeignWrites
    {
        get
        {
            var data = new TheoryData<string, string, string>();
            foreach (var store in new[] { "migrated", "current" })
            {
                foreach (var author in new[] { "foreign-writer", "csv-writer" })
                {
                    data.Add(store, author, "PATCH");
                    data.Add(store, author, "DELETE");
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(LocalAuthors))]
    public async Task PostUsers_ConflictingInventoryHints_CreatesAnotherUserJournaledInTheCallersInventory(
        string store,
        string author,
        string tenant,
        string source
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();

        // Act
        using var response = await PostLocalAliceAsync(host, author);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var document = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        var localId = document
                .RootElement
                .GetProperty("id")
                .GetString()
            ?? string.Empty;

        Assert.NotEqual(users.FirstId, localId);
        Assert.Equal([(tenant, source, author, 1L)], await ReadLocalJournalAsync(host, localId));
    }

    [Theory]
    [MemberData(nameof(LocalReaders))]
    public async Task GetUsers_ConflictingInventoryHints_ListsOnlyTheLocalUserWithoutItsDisplayName(
        string store,
        string author,
        string reader
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await host.CreatePasswordUsersAsync();
        var localId = await CreateLocalAliceAsync(host, author);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "Users" + ConflictingSelectors + "&startIndex=1&filter=" + Uri.EscapeDataString("userName eq \"alice\""),
            reader,
            s_conflictingHints,
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.Equal(
            1,
            page
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());

        var visible = Assert.Single(
            page
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            localId,
            visible
                .GetProperty("id")
                .GetString());

        Assert.False(visible.TryGetProperty("displayName", out _));
    }

    [Theory]
    [MemberData(nameof(LocalWriters))]
    public async Task GetUser_LocalUserReadByTheDirectoryReader_Returns404(
        string store,
        string author
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await host.CreatePasswordUsersAsync();
        var localId = await CreateLocalAliceAsync(host, author);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "Users/" + localId, "reader", TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(ForeignWrites))]
    public async Task SendUser_OwnersUserWithConflictingHints_Returns404(
        string store,
        string author,
        string method
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();
        await CreateLocalAliceAsync(host, author);
        var signed = method == "PATCH"
            ? s_conflictingHints with { Json = ProfileUpdate }
            : s_conflictingHints;

        // Act
        using var response = await host.SendAsync(
            new HttpMethod(method),
            users.Resource + ConflictingSelectors,
            author,
            signed,
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(LocalWriters))]
    public async Task PatchUser_LocalUserWithConflictingHints_UpdatesItsProfile(
        string store,
        string author
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await host.CreatePasswordUsersAsync();
        var localId = await CreateLocalAliceAsync(host, author);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            "Users/" + localId + ConflictingSelectors,
            author,
            s_conflictingHints with { Json = ProfileUpdate },
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var updated = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.Equal(
            "Updated profile",
            updated
                .RootElement
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(LocalReaders))]
    public async Task DeleteUser_LocalUserWithConflictingHints_Returns204AndHidesItFromItsReader(
        string store,
        string author,
        string reader
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await host.CreatePasswordUsersAsync();
        var localPath = await ArrangeUpdatedLocalAliceAsync(host, author);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Delete,
            localPath,
            author,
            s_conflictingHints,
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var gone = await host.SendAsync(
            HttpMethod.Get,
            localPath,
            reader,
            s_conflictingHints,
            TestCancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Theory]
    [MemberData(nameof(LocalAuthors))]
    public async Task DeleteUser_LocalUserWithConflictingHints_JournalsThreeRevisionsInTheCallersInventory(
        string store,
        string author,
        string tenant,
        string source
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await host.CreatePasswordUsersAsync();
        var localPath = await ArrangeUpdatedLocalAliceAsync(host, author);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Delete,
            localPath,
            author,
            s_conflictingHints,
            TestCancellationToken);

        // Assert
        var localId = localPath["Users/".Length..localPath.IndexOf('?', StringComparison.Ordinal)];
        Assert.Equal(
            [(tenant, source, author, 1L), (tenant, source, author, 2L), (tenant, source, author, 3L)],
            await ReadLocalJournalAsync(host, localId));
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PatchUser_ReaderWithConflictingHints_Returns403AndKeepsTheOriginalAndItsJournal(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var users = await host.CreatePasswordUsersAsync();
        var forbidden = s_conflictingHints with
        {
            Json = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","path":"displayName","value":"forbidden"}]}
            """,
        };

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            users.Resource,
            "reader",
            forbidden,
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var original = await host.SendAsync(HttpMethod.Get, users.Resource, "writer", TestCancellationToken);
        using var retained = await ReferenceHost.ParseAsync(original, TestCancellationToken);
        Assert.Equal(
            "Private",
            retained
                .RootElement
                .GetProperty("displayName")
                .GetString());

        var revisions = await host.ReadStoreAsync(db => db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .Where(row => row.ResourceId == users.FirstId)
            .Select(row => row.Revision)
            .ToListAsync(TestCancellationToken));

        Assert.Equal([1L], revisions);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PostUsers_RegistrationService_JournalsTheUserInItsOwnSource(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            "Users",
            "registration-service",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"registration-fixture"}""",
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        var id = body
            .RootElement
            .GetProperty("id")
            .GetString();

        var entry = await host.ReadStoreAsync(db => db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .SingleAsync(row => row.ResourceId == id, TestCancellationToken));

        Assert.Equal(
            ("tenant-a", "registration", "registration-service"),
            (entry.TenantId, entry.SourceId, entry.ActorId));
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUser_RegistrationServiceReadingItsSubmission_Returns403(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var id = await host.CreateAsync(
            "Users",
            "registration-service",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"registration-fixture"}""");

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "Users/" + id,
            "registration-service",
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static Task<HttpResponseMessage> PostLocalAliceAsync(
        ReferenceHost host,
        string author
    ) => host.SendAsync(
        HttpMethod.Post,
        "Users" + ConflictingSelectors,
        author,
        s_conflictingHints with
        {
            Json = """{"schemas":["urn:ietf:params:scim:schemas:"""
            + """core:2.0:User"],"userName":"alice","displayName":"Local profile"}""",
        },
        TestCancellationToken);

    /// <summary>
    /// Creates a user named alice in the inventory of the author, which carries hints for the directory.
    /// </summary>
    private static async Task<string> CreateLocalAliceAsync(
        ReferenceHost host,
        string author
    )
    {
        using var response = await PostLocalAliceAsync(host, author);
        response.EnsureSuccessStatusCode();
        using var document = await ReferenceHost.ParseAsync(response, TestCancellationToken);

        return document
                .RootElement
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The local user has no id.");
    }

    /// <summary>
    /// Creates the local alice of the author and updates its profile; returns its path with the hints.
    /// </summary>
    private static async Task<string> ArrangeUpdatedLocalAliceAsync(
        ReferenceHost host,
        string author
    )
    {
        var localPath = "Users/" + await CreateLocalAliceAsync(host, author) + ConflictingSelectors;
        using var patched = await host.SendAsync(
            HttpMethod.Patch,
            localPath,
            author,
            s_conflictingHints with { Json = ProfileUpdate },
            TestCancellationToken);

        patched.EnsureSuccessStatusCode();

        return localPath;
    }

    private static Task<(string Tenant, string Source, string Actor, long Revision)[]> ReadLocalJournalAsync(
        ReferenceHost host,
        string localId
    ) => host.ReadStoreAsync(async db => (await db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .Where(row => row.ResourceId == localId)
            .OrderBy(row => row.Revision)
            .Select(row => new
            {
                row.TenantId,
                row.SourceId,
                row.ActorId,
                row.Revision,
            })
            .ToListAsync(TestCancellationToken))
        .Select(row => (row.TenantId, row.SourceId, row.ActorId, row.Revision))
        .ToArray());
}
