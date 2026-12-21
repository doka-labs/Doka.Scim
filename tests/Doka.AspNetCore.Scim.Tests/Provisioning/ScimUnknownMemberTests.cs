using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>
///     Members that no schema defines are ignored and logged once by name, or refused where the connection asks for
///     it.
/// </summary>
public sealed class ScimUnknownMemberTests
{
    private const int IgnoredEvent = 4030;
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";

    [Fact]
    public async Task Post_UnknownMember_IsIgnoredAndLoggedOnceByName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { Log = log },
            cancellationToken);

        // Act
        var created = await host.CreateUserAsync("ada", cancellationToken, Unknown("ada"));
        await host.CreateUserAsync("bob", cancellationToken, Unknown("bob"));

        // Assert
        Assert.Equal(
            1,
            created
                .GetProperty("emails")
                .GetArrayLength());

        var entry = Assert.Single(log.Entries, item => item.EventId == IgnoredEvent);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("emails.ExternalMail", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("@partner.example", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Post_UnknownMemberWithAnInvalidName_IsIgnoredWithoutALogEntry()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { Log = log },
            cancellationToken);

        // Act
        var (status, _) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"ada","not a name":"ada@partner.example"}""");

        // Assert
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.DoesNotContain(log.Entries, item => item.EventId == IgnoredEvent);
    }

    [Fact]
    public async Task Post_UnknownMemberOnARejectingConnection_IsRefused()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { RejectUnknownMembers = true },
            cancellationToken);

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"ada"{{Unknown("ada")}}}""");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(
            "invalidSyntax",
            body
                .GetProperty("scimType")
                .GetString());

        Assert.Contains(
            "emails.ExternalMail",
            body
                .GetProperty("detail")
                .GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Patch_UnknownMemberOnARejectingConnection_IsRefused()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { RejectUnknownMembers = true },
            cancellationToken);

        var id = (await host.CreateUserAsync("ada", cancellationToken))
            .GetProperty("id")
            .GetString();

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"add","path":"emails",
            "value":[{"value":"ada@work.example","ExternalMail":"ada@partner.example"}]} ]}
            """);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(
            "invalidSyntax",
            body
                .GetProperty("scimType")
                .GetString());
    }

    [Fact]
    public async Task Bulk_UnknownMemberOnARejectingConnection_FailsTheOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { RejectUnknownMembers = true },
            cancellationToken);

        // Act
        var reply = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","path":"/Users","bulkId":"ada",
            "data":{"schemas":["{{UserSchema}}"],"userName":"ada"{{Unknown("ada")}} } } ]}
            """);

        // Assert
        var response = reply
            .GetProperty("Operations")[0]
            .GetProperty("response");

        Assert.Equal(
            "invalidSyntax",
            response
                .GetProperty("scimType")
                .GetString());
    }

    [Fact]
    public async Task Post_KnownMembersOnARejectingConnection_AreAccepted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { RejectUnknownMembers = true },
            cancellationToken);

        // Act
        var (status, _) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""
            {"schemas":["{{UserSchema}}"],"userName":"ada","emails":[{"value":"ada@work.example","type":"work"}]}
            """);

        // Assert
        Assert.Equal(HttpStatusCode.Created, status);
    }

    [Theory]
    [InlineData(
        """{"op":"replace","value":{"urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department":"x"}}""")]
    [InlineData("""{"op":"replace","value":{"name.givenName":"Ada"}}""")]
    [InlineData("""{"op":"replace","value":{"urn:ietf:params:scim:schemas:core:2.0:User:displayName":"Ada"}}""")]
    public async Task Patch_QualifiedKeysOnARejectingConnection_AreAccepted(
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                RejectUnknownMembers = true,
                Log = log,
            },
            cancellationToken);

        var id = (await host.CreateUserAsync("ada", cancellationToken))
            .GetProperty("id")
            .GetString();

        // Act
        var (status, _) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{{operation}}]}""");

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain(log.Entries, item => item.EventId == IgnoredEvent);
    }

    [Fact]
    public async Task Put_TheReadRepresentationOnARejectingConnection_IsAccepted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { RejectUnknownMembers = true },
            cancellationToken);

        var created = await host.CreateUserAsync(
            "ada",
            cancellationToken,
            ""","emails":[{"value":"ada@work.example","type":"work","primary":true}]""");

        var id = created
            .GetProperty("id")
            .GetString();

        var read = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Users/" + id,
            cancellationToken,
            read.GetRawText());

        // Assert
        Assert.True(status == HttpStatusCode.OK, body.ToString());
    }

    [Fact]
    public async Task Post_SchemasInOtherLetterCaseOnARejectingConnection_IsAccepted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { RejectUnknownMembers = true },
            cancellationToken);

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""{"Schemas":["{{UserSchema}}"],"userName":"ada"}""");

        // Assert
        Assert.True(status == HttpStatusCode.Created, body.ToString());
    }

    [Fact]
    public async Task Put_UnknownMemberOnARejectingConnection_IsRefused()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { RejectUnknownMembers = true },
            cancellationToken);

        var id = (await host.CreateUserAsync("ada", cancellationToken))
            .GetProperty("id")
            .GetString();

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Users/" + id,
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"ada"{{Unknown("ada")}}}""");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(
            "invalidSyntax",
            body
                .GetProperty("scimType")
                .GetString());
    }

    private static string Unknown(
        string user
    ) => $$""","emails":[{"value":"{{user}}@work.example","ExternalMail":"{{user}}@partner.example"}]""";
}
