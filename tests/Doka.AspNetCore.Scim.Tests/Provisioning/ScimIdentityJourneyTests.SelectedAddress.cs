namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string SelectedWorkAddress = """addresses[type eq "work"]""";

    // WHY: Rollback contract: replacing the whole selected address would drop the protected street, so the whole patch
    // is refused and the user, its version and its journal stay unchanged.
    [Fact]
    public async Task PatchUser_WholeSelectedAddressWithAProtectedChild_Returns403WithoutChanges()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var user = await CreateSelectedAddressUserAsync(true, cancellationToken);

        // Act
        using var patch = await SendAsync(
            HttpMethod.Patch,
            user.Endpoint,
            "cache",
            SelectedAddressPatch("replace", false),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, patch.StatusCode);
        using var error = await ReadAsync(patch, cancellationToken);
        Assert.Equal(
            "403",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        using var read = await SendAsync(HttpMethod.Get, user.Endpoint, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(user.Tag, read.Headers.ETag);
        using var state = await ReadAsync(read, cancellationToken);
        Assert.True(JsonElement.DeepEquals(user.Initial, state.RootElement));
        Assert.Equal(1, await CountResourceJournalAsync(user.Id, cancellationToken));
    }

    [Fact]
    public async Task PatchUser_WholeSelectedAddressReplacement_KeepsOnlyTheGivenChild()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var user = await CreateSelectedAddressUserAsync(false, cancellationToken);

        // Act
        using var patch = await SendAsync(
            HttpMethod.Patch,
            user.Endpoint,
            "cache",
            SelectedAddressPatch("replace", false),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var changed = await ReadChangedSelectedAddressAsync(user, cancellationToken);
        Assert.Equal(
            "locality",
            Assert.Single(changed.EnumerateObject())
                .Name);

        Assert.Equal(2, await CountResourceJournalAsync(user.Id, cancellationToken));
    }

    [Theory]
    [InlineData("replace", true)]
    [InlineData("add", false)]
    public async Task PatchUser_SelectedAddressChildOrMerge_KeepsTheOtherChildrenDespiteTheProtectedStreet(
        string operation,
        bool targetChild
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var user = await CreateSelectedAddressUserAsync(true, cancellationToken);

        // Act
        using var patch = await SendAsync(
            HttpMethod.Patch,
            user.Endpoint,
            "cache",
            SelectedAddressPatch(operation, targetChild),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var changed = await ReadChangedSelectedAddressAsync(user, cancellationToken);
        Assert.Equal(
            "work",
            changed
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "Office",
            changed
                .GetProperty("streetAddress")
                .GetString());

        Assert.Equal(
            "123",
            changed
                .GetProperty("postalCode")
                .GetString());

        Assert.Equal(2, await CountResourceJournalAsync(user.Id, cancellationToken));
    }

    private async Task<SelectedAddressUser> CreateSelectedAddressUserAsync(
        bool protectStreet,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "cache",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"selected-addr","title":"original",
             "addresses":[{"type":"work","streetAddress":"Office","locality":"old","postalCode":"123"},
                          {"type":"home","streetAddress":"House","locality":"home","postalCode":"456"}]}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        if (created.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value created.Headers.ETag is missing.");
        }

        using var initial = await ReadAsync(created, cancellationToken);
        var id = Assert.IsType<string>(
            initial
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var home = initial
            .RootElement
            .GetProperty("addresses")
            .EnumerateArray()
            .Single(entry => entry
                .GetProperty("type")
                .ValueEquals("home"));

        App.Services.GetRequiredService<Access>()
            .DeniedWritePath = protectStreet
            ? "addresses.streetAddress"
            : null;

        return new SelectedAddressUser(
            id,
            "Users/" + id,
            created.Headers.ETag,
            initial.RootElement.Clone(),
            home.Clone());
    }

    private static string SelectedAddressPatch(
        string operation,
        bool targetChild
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = s_patchSchemas,
            Operations = new object[]
            {
                new
                {
                    op = "replace",
                    path = "title",
                    value = "changed",
                },
                new
                {
                    op = operation,
                    path = targetChild
                        ? SelectedWorkAddress + ".locality"
                        : SelectedWorkAddress,
                    value = targetChild
                        ? (object)"new"
                        : new { locality = "new" },
                },
            },
        });

    private async Task<JsonElement> ReadChangedSelectedAddressAsync(
        SelectedAddressUser user,
        CancellationToken cancellationToken
    )
    {
        using var read = await SendAsync(HttpMethod.Get, user.Endpoint, "cache", cancellationToken);
        RequireOutcome(HttpStatusCode.OK, read.StatusCode);
        RequireDifferent(user.Tag, read.Headers.ETag);
        using var state = await ReadAsync(read, cancellationToken);
        RequireOutcome(
            "changed",
            state
                .RootElement
                .GetProperty("title")
                .GetString());

        var entries = state
            .RootElement
            .GetProperty("addresses")
            .EnumerateArray()
            .ToArray();

        RequireOutcome(2, entries.Length);
        if (entries.All(entry => !JsonElement.DeepEquals(user.Home, entry)))
        {
            throw new InvalidOperationException("The changed user no longer carries the home address.");
        }

        return entries
            .Single(entry => entry
                .GetProperty("locality")
                .ValueEquals("new"))
            .Clone();
    }

    private sealed record SelectedAddressUser(
        string Id,
        string Endpoint,
        EntityTagHeaderValue? Tag,
        JsonElement Initial,
        JsonElement Home
    );
}
