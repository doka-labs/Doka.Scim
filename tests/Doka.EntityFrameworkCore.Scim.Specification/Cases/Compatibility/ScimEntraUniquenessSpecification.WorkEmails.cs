namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEntraUniquenessSpecification<TServer>
{
    private const string OneWork = """[{"type":"work","value":"a@example.org"}]""";

    private const string WorkAndHome = """[{"type":"work","value":"a@example.org"},"""
        + """{"type":"home","value":"b@example.org"}]""";

    private const string WorkAndUntyped =
        """[{"type":"work","value":"a@example.org"},""" + """{"value":"b@example.org"}]""";

    private const string WorkAndNullTyped =
        """[{"type":"work","value":"a@example.org"},""" + """{"type":null,"value":"b@example.org"}]""";

    private const string WorkAndKelvinWork = """[{"type":"work","value":"a@example.org"},"""
        + """{"type":"wor\u212a","value":"b@example.org"}]""";

    private const string TwoWork =
        """[{"type":"work","value":"a@example.org"},{"type":"work","value":"b@example.org"}]""";

    [Theory]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"work","value":"A@EXAMPLE.ORG"}]""")]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"WORK","value":"a@example.org"}]""")]
    public async Task Post_RepeatedTypeAndAddressPairWithoutActiveProfile_IsRejectedBySchemaValidation(
        int databaseLevel,
        int efLevel,
        string emails
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);

        // Act
        var inactive = await host.SubmitAsync(
            HttpMethod.Post,
            "Users",
            ScimEntraRuleHost.User("demo", emails),
            Source,
            cancellationToken);

        // Assert
        AssertSchemaError(inactive);
        Assert.Equal(0, await CountAsync(host, "Users", Source, cancellationToken));
    }

    [Theory]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"work","value":"A@EXAMPLE.ORG"}]""")]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"WORK","value":"a@example.org"}]""")]
    public async Task Post_RepeatedTypeAndAddressPairWithActiveProfile_IsRejectedBySchemaValidation(
        int databaseLevel,
        int efLevel,
        string emails
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var change = await host.ChangeAsync(ScimEntraRuleHost.Admin(Source), "entra", 0, true, cancellationToken);

        // Act
        var active = await host.SubmitAsync(
            HttpMethod.Post,
            "Users",
            ScimEntraRuleHost.User("demo", emails),
            Source,
            cancellationToken);

        // Assert
        Assert.True(change.Accepted);
        AssertSchemaError(active);
        Assert.Equal(0, await CountAsync(host, "Users", Source, cancellationToken));
    }

    [Theory]
    [DatabaseLines(TwoWork)]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"WORK","value":"b@example.org"}]""")]
    [DatabaseLines(WorkAndKelvinWork)]
    [DatabaseLines(
        """[{"type":"work","value":"a@x.org"},{"type":"home","value":"h@x.org"},{"type":"work","value":"b@x.org"}]""")]
    public async Task ChangeAsync_SeveralWorkEmailsOfOneUser_RefusesActivationAndNamesTheUser(
        int databaseLevel,
        int efLevel,
        string emails
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var id = await CreateUsersAsync(host, emails, OneWork, cancellationToken);

        // Act
        var refused = await host.ChangeAsync(ScimEntraRuleHost.Admin(Source), "entra", 0, true, cancellationToken);

        // Assert
        Assert.False(refused.Accepted);
        Assert.Equal(0, refused.Revision);
        Assert.Equal([new ScimEntraConflictResource(ScimEntraConflict.UserWorkEmails, id)], refused.Conflicts);
        Assert.Equal((false, 0), await host.StateAsync(Source, "entra", cancellationToken));
    }

    [Theory]
    [DatabaseLines(TwoWork)]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"WORK","value":"b@example.org"}]""")]
    [DatabaseLines(WorkAndKelvinWork)]
    [DatabaseLines(
        """[{"type":"work","value":"a@x.org"},{"type":"home","value":"h@x.org"},{"type":"work","value":"b@x.org"}]""")]
    public async Task ChangeAsync_UserCorrectedToOneWorkEmail_AcceptsActivation(
        int databaseLevel,
        int efLevel,
        string emails
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var id = await CreateUsersAsync(host, emails, OneWork, cancellationToken);
        await ReplaceUserAsync(host, id, OneWork, cancellationToken);

        // Act
        var accepted = await host.ChangeAsync(ScimEntraRuleHost.Admin(Source), "entra", 0, true, cancellationToken);

        // Assert
        Assert.True(accepted.Accepted);
        Assert.Equal(1, accepted.Revision);
    }

    [Theory]
    [DatabaseLines(TwoWork, "POST")]
    [DatabaseLines(TwoWork, "PUT")]
    [DatabaseLines(TwoWork, "PATCH")]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"WORK","value":"b@example.org"}]""", "POST")]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"WORK","value":"b@example.org"}]""", "PUT")]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"WORK","value":"b@example.org"}]""", "PATCH")]
    [DatabaseLines(WorkAndKelvinWork, "POST")]
    [DatabaseLines(WorkAndKelvinWork, "PUT")]
    [DatabaseLines(WorkAndKelvinWork, "PATCH")]
    [DatabaseLines(
        """[{"type":"work","value":"a@x.org"},{"type":"home","value":"h@x.org"},{"type":"work","value":"b@x.org"}]""",
        "POST")]
    [DatabaseLines(
        """[{"type":"work","value":"a@x.org"},{"type":"home","value":"h@x.org"},{"type":"work","value":"b@x.org"}]""",
        "PUT")]
    [DatabaseLines(
        """[{"type":"work","value":"a@x.org"},{"type":"home","value":"h@x.org"},{"type":"work","value":"b@x.org"}]""",
        "PATCH")]
    public async Task Write_SeveralWorkEmailsOnceActive_IsRejectedWithoutChangingTheUsers(
        int databaseLevel,
        int efLevel,
        string emails,
        string write
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var id = await CreateUsersAsync(host, emails, OneWork, cancellationToken);
        await ReplaceUserAsync(host, id, OneWork, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);

        // Act
        var result = await SubmitWriteAsync(host, write, EmailWrites(id, emails), cancellationToken);

        // Assert
        Assert.Equal(ScimEntraRuleHost.Conflict(ScimEntraRuleHost.EmailDetail), ScimEntraRuleHost.ErrorOf(result));
        var kept = await host.SendAsync(
            HttpMethod.Get,
            "Users/" + id,
            null,
            HttpStatusCode.OK,
            Source,
            cancellationToken);

        Assert.Equal(
            1,
            kept
                .GetProperty("emails")
                .GetArrayLength());

        Assert.Equal(2, await CountAsync(host, "Users", Source, cancellationToken));
    }

    [Theory]
    [DatabaseLines(OneWork)]
    [DatabaseLines(WorkAndHome)]
    [DatabaseLines(WorkAndUntyped)]
    [DatabaseLines(WorkAndNullTyped)]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"work"}]""")]
    public async Task ChangeAsync_OneWorkEmailPerUser_AcceptsActivation(
        int databaseLevel,
        int efLevel,
        string emails
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await CreateUsersAsync(host, emails, emails, cancellationToken);

        // Act
        var accepted = await host.ChangeAsync(ScimEntraRuleHost.Admin(Source), "entra", 0, true, cancellationToken);

        // Assert
        Assert.True(accepted.Accepted);
        Assert.Equal(1, accepted.Revision);
        Assert.Empty(accepted.Conflicts);
    }

    [Theory]
    [DatabaseLines(OneWork, "POST", HttpStatusCode.Created)]
    [DatabaseLines(OneWork, "PUT", HttpStatusCode.OK)]
    [DatabaseLines(OneWork, "PATCH", HttpStatusCode.OK)]
    [DatabaseLines(WorkAndHome, "POST", HttpStatusCode.Created)]
    [DatabaseLines(WorkAndHome, "PUT", HttpStatusCode.OK)]
    [DatabaseLines(WorkAndHome, "PATCH", HttpStatusCode.OK)]
    [DatabaseLines(WorkAndUntyped, "POST", HttpStatusCode.Created)]
    [DatabaseLines(WorkAndUntyped, "PUT", HttpStatusCode.OK)]
    [DatabaseLines(WorkAndUntyped, "PATCH", HttpStatusCode.OK)]
    [DatabaseLines(WorkAndNullTyped, "POST", HttpStatusCode.Created)]
    [DatabaseLines(WorkAndNullTyped, "PUT", HttpStatusCode.OK)]
    [DatabaseLines(WorkAndNullTyped, "PATCH", HttpStatusCode.OK)]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"work"}]""", "POST", HttpStatusCode.Created)]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"work"}]""", "PUT", HttpStatusCode.OK)]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"work"}]""", "PATCH", HttpStatusCode.OK)]
    public async Task Write_OneWorkEmailPerUserOnceActive_IsAccepted(
        int databaseLevel,
        int efLevel,
        string emails,
        string write,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var id = await CreateUsersAsync(host, emails, emails, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);

        // Act
        var (status, _) = await SubmitWriteAsync(host, write, EmailWrites(id, emails), cancellationToken);

        // Assert
        Assert.Equal(expected, status);
    }

    // WHY: Deactivating and then reactivating the profile is one sequence; the contract is that one work email per
    // user lets both changes pass at the next profile revision.
    [Theory]
    [DatabaseLines(OneWork)]
    [DatabaseLines(WorkAndHome)]
    [DatabaseLines(WorkAndUntyped)]
    [DatabaseLines(WorkAndNullTyped)]
    [DatabaseLines("""[{"type":"work","value":"a@example.org"},{"type":"work"}]""")]
    public async Task ChangeAsync_DeactivationAndReactivationWithOneWorkEmailPerUser_AreAccepted(
        int databaseLevel,
        int efLevel,
        string emails
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var admin = ScimEntraRuleHost.Admin(Source);
        await CreateUsersAsync(host, emails, emails, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);

        // Act
        var deactivated = await host.ChangeAsync(admin, "entra", 1, false, cancellationToken);
        var reactivated = await host.ChangeAsync(admin, "entra", 2, true, cancellationToken);

        // Assert
        Assert.True(deactivated.Accepted);
        Assert.True(reactivated.Accepted);
    }

    private static void AssertSchemaError(
        (HttpStatusCode Status, JsonElement Body) result
    )
    {
        // WHY: The general pair rule of the list refuses the entry before the profile rule is asked, so the error is
        // the schema error and not the agreed profile conflict.
        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Equal(
            ("400", "invalidValue", "The resource does not satisfy its schema."),
            (result
                .Body
                .GetProperty("status")
                .GetString(), result
                .Body
                .GetProperty("scimType")
                .GetString(), result
                .Body
                .GetProperty("detail")
                .GetString()));
    }

    /// <summary>Creates the user demo with the given emails and the user other, and returns the id of demo.</summary>
    private static async Task<string> CreateUsersAsync(
        ScimEntraRuleHost host,
        string demoEmails,
        string otherEmails,
        CancellationToken cancellationToken
    )
    {
        var id = await host.CreateAsync("Users", ScimEntraRuleHost.User("demo", demoEmails), Source, cancellationToken);
        await host.CreateAsync("Users", ScimEntraRuleHost.User("other", otherEmails), Source, cancellationToken);

        return id;
    }

    private static async Task ReplaceUserAsync(
        ScimEntraRuleHost host,
        string id,
        string emails,
        CancellationToken cancellationToken
    ) => await host.SendAsync(
        HttpMethod.Put,
        "Users/" + id,
        ScimEntraRuleHost.User("demo", emails),
        HttpStatusCode.OK,
        Source,
        cancellationToken);

    private static EntraWrites EmailWrites(
        string id,
        string emails
    ) => new(
        "Users",
        id,
        ScimEntraRuleHost.User("third", emails),
        ScimEntraRuleHost.User("demo", emails),
        ScimEntraRuleHost.Patch("replace", "emails", emails));
}
