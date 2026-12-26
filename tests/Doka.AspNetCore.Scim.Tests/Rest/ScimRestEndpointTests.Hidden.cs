using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Theory]
    [InlineData(false, "department", """{"display":"Changed","department":"Ops"}""")]
    [InlineData(true, "name.middleName", """{"login":"changed","person":{"middleName":"Q"}}""")]
    [InlineData(true, "emails.display", """{"login":"changed","mails":[{"value":"b@example.test","display":"B"}]}""")]
    public async Task Patch_FieldTheChannelCanNeitherReadNorWrite_AnswersLikeAnUnmappedFieldAndChangesNothing(
        bool formatChannel,
        string hidden,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithPersonAsync(policy, formatChannel, cancellationToken);
        var before = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        var unmapped = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, """{"unmapped":"x"}""");

        Hide(policy, hidden);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, body);

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal(unmapped.Text, answer.Text);
        Show(policy);
        var after = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal(before.Text, after.Text);
    }

    [Theory]
    [InlineData(false, "department", """{"display":"Changed","department":null}""", "display")]
    [InlineData(true, "name.middleName", """{"login":"changed","person":{"middleName":null}}""", "login")]
    [InlineData(true, null, """{"login":"changed","person":{"unmapped":null}}""", "login")]
    public async Task Patch_NullForAFieldTheRecordLacks_KeepsTheStoredValueAndChangesTheOtherFields(
        bool formatChannel,
        string? hidden,
        string body,
        string changed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithPersonAsync(policy, formatChannel, cancellationToken);
        if (hidden is not null)
        {
            Hide(policy, hidden);
        }

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, body);

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Show(policy);
        var after = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal("changed", Text(after.Body, changed), true);
        Assert.Equal(
            formatChannel
                ? "M"
                : "Sales",
            formatChannel
                ? Text(after.Body.GetProperty("person"), "middleName")
                : Text(after.Body, "department"));
    }

    [Fact]
    public async Task Patch_FieldTheChannelMayWriteButNotRead_ChangesItWithoutShowingIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithPersonAsync(policy, false, cancellationToken);
        policy.CanReadField = (_, field) => !string.Equals(field, "department", StringComparison.OrdinalIgnoreCase);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            """{"department":"Ops"}""");

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Assert.Null(Text(answer.Body, "department"));
        Show(policy);
        var after = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal("Ops", Text(after.Body, "department"));
    }

    [Fact]
    public async Task Patch_AddressedKeyInAnAttributeTheChannelCannotSee_ChangesTheOtherFields()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithPersonAsync(policy, false, cancellationToken);
        Hide(policy, "externalId");

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            """{"personnelNumber":"P-1","display":"Changed"}""");

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Assert.Equal("Changed", Text(answer.Body, "display"));
    }

    [Fact]
    public async Task Patch_NoMembersWhileTheChannelCannotSeeThem_KeepsTheStoredMembers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithPersonAsync(policy, false, cancellationToken);
        await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2" """);
        await host.SendAsync(
            HttpMethod.Put,
            "/groups/G-1",
            cancellationToken,
            """{"title":"Team","members":["P-2"]}""");

        policy.CanReadField = (_, field) => !IsMembers(field);
        policy.CanWriteField = policy.CanReadField;

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/groups/G-1",
            cancellationToken,
            """{"title":"Changed","members":null}""");

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Show(policy);
        var group = await host.SendAsync(HttpMethod.Get, "/groups/G-1", cancellationToken);
        Assert.Equal("Changed", Text(group.Body, "title"));
        Assert.Equal(
            "P-2",
            Assert
                .Single(
                    group
                        .Body
                        .GetProperty("members")
                        .EnumerateArray())
                .GetString());
    }

    [Theory]
    [InlineData("""{"title":"Changed","members":["P-1"]}""")]
    [InlineData("""{"title":"Changed","members":["P-9"]}""")]
    public async Task Patch_MembersTheChannelCannotSee_AreNeverChanged(
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithPersonAsync(policy, false, cancellationToken);
        await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2" """);
        await host.SendAsync(
            HttpMethod.Put,
            "/groups/G-1",
            cancellationToken,
            """{"title":"Team","members":["P-2"]}""");

        policy.CanReadField = (_, field) => !IsMembers(field);
        policy.CanWriteField = policy.CanReadField;

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/groups/G-1", cancellationToken, body);

        // Assert
        Assert.True(answer.Status == HttpStatusCode.UnprocessableContent, answer.Text);
        Assert.Equal("The body carries a value the record has no field for.", Text(answer.Body, "detail"));
        Show(policy);
        var group = await host.SendAsync(HttpMethod.Get, "/groups/G-1", cancellationToken);
        Assert.Equal("Team", Text(group.Body, "title"));
        Assert.Equal(
            "P-2",
            Assert
                .Single(
                    group
                        .Body
                        .GetProperty("members")
                        .EnumerateArray())
                .GetString());
    }

    [Fact]
    public async Task Patch_RecordOfAGroupWhoseMembersTheChannelCannotSee_IsAcceptedAsRead()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartWithPersonAsync(policy, false, cancellationToken);
        await host.SendAsync(
            HttpMethod.Put,
            "/groups/G-1",
            cancellationToken,
            """{"title":"Team","members":["P-1"]}""");

        policy.CanReadField = (_, field) => !IsMembers(field);
        policy.CanWriteField = policy.CanReadField;
        var read = await host.SendAsync(HttpMethod.Get, "/groups/G-1", cancellationToken);
        var list = await host.SendAsync(HttpMethod.Get, "/groups", cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/groups/G-1", cancellationToken, read.Text);

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Assert.All(
            [read, list, answer],
            record => Assert.DoesNotContain("members", record.Text, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Patch_ListElementOfATypeTheChannelSees_ChangesTheElement()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            ExtraChannels = catalog =>
            [
                new ScimChannel(
                    ScimRestTestHost.RestChannel,
                    ScimChannelKind.Rest,
                    ScimTestChannels.All,
                    [],
                    catalog
                        .ResourceTypes
                        .Select(WorkMailsOnly)
                        .ToList())
                {
                    TenantId = ScimProviderTestPolicy.TenantId,
                },
            ],
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy, channel: FormatChannel);
        await host.CreateScimUserAsync(
            "alice",
            cancellationToken,
            ""","externalId":"P-1","emails":[{"value":"a@example.test","type":"work"}]""");

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            """{"mails":[{"value":"b@example.test","type":"work"}]}""");

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        var user = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        var mail = Assert.Single(
            user
                .Body
                .GetProperty("mails")
                .EnumerateArray());

        Assert.Equal("b@example.test", Text(mail, "value"));
    }

    [Fact]
    public async Task Patch_ListElementOfAType_IsRefusedWhenTheChannelCannotSeeTheType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            ExtraChannels = catalog =>
            [
                new ScimChannel(
                    ScimRestTestHost.RestChannel,
                    ScimChannelKind.Rest,
                    ScimTestChannels.All,
                    [],
                    catalog
                        .ResourceTypes
                        .Select(WorkMailsOnly)
                        .ToList())
                {
                    TenantId = ScimProviderTestPolicy.TenantId,
                },
            ],
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy, channel: FormatChannel);
        await host.CreateScimUserAsync(
            "alice",
            cancellationToken,
            ""","externalId":"P-1","emails":[{"value":"a@example.test","type":"work"}]""");

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            """{"mails":[{"value":"b@example.test","type":"other"}]}""");

        // Assert
        Assert.True(answer.Status == HttpStatusCode.UnprocessableContent, answer.Text);
        var user = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        var mail = Assert.Single(
            user
                .Body
                .GetProperty("mails")
                .EnumerateArray());

        Assert.Equal("a@example.test", Text(mail, "value"));
    }

    private static bool IsMembers(
        string field
    ) => string.Equals(field, "members", StringComparison.OrdinalIgnoreCase)
        || field.StartsWith("members.", StringComparison.OrdinalIgnoreCase);

    private static ScimChannelResourceGrant WorkMailsOnly(
        ScimResourceTypeDefinition type
    )
    {
        var grant = ScimTestChannels.Except(type, path => path == "emails", path => path == "emails");
        if (type.Name != "User")
        {
            return grant;
        }

        const string work = "emails[type eq \"work\"]";
        var writes = grant
            .Write
            .Append(work)
            .ToList();

        return new ScimChannelResourceGrant(
            type.Name,
            grant
                .Read
                .Append(work)
                .ToList(),
            writes,
            writes.ToDictionary(path => path, _ => 0, StringComparer.Ordinal));
    }

    private static async Task<ScimRestTestHost> StartWithPersonAsync(
        ScimProviderTestPolicy policy,
        bool formatChannel,
        CancellationToken cancellationToken
    )
    {
        var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            policy,
            channel: formatChannel
                ? FormatChannel
                : null);

        await host.CreateScimUserAsync(
            "alice",
            cancellationToken,
            formatChannel
                ? Person
                : AliceUser);

        return host;
    }

    private static void Hide(
        ScimProviderTestPolicy policy,
        string hidden
    )
    {
        policy.CanReadField = (_, field) => !string.Equals(field, hidden, StringComparison.OrdinalIgnoreCase);
        policy.CanWriteField = policy.CanReadField;
    }

    private static void Show(
        ScimProviderTestPolicy policy
    )
    {
        policy.CanReadField = (_, _) => true;
        policy.CanWriteField = (_, _) => true;
    }

    private static string? Text(
        JsonElement element,
        string name
    ) => element.TryGetProperty(name, out var value)
        ? value.GetString()
        : null;
}
