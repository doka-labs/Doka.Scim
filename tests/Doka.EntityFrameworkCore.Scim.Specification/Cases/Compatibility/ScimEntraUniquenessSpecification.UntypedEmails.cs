namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEntraUniquenessSpecification<TServer>
{
    private const string UntypedPair = """[{"value":"a@example.org"},{"value":"b@example.org"}]""";

    private const string NullTypedPair =
        """[{"type":null,"value":"a@example.org"},{"type":null,"value":"b@example.org"}]""";

    private const string MixedUntypedPair = """[{"value":"a@example.org"},{"type":null,"value":"b@example.org"}]""";

    private const string WorkWithUntyped =
        """[{"type":"work","value":"a@example.org"},{"value":"b@example.org"},{"type":null,"value":"c@example.org"}]""";

    private const string HomePair = """[{"type":"home","value":"a@example.org"},"""
        + """{"type":"home","value":"b@example.org"}]""";

    [Theory]
    [DatabaseLines(UntypedPair)]
    [DatabaseLines(NullTypedPair)]
    [DatabaseLines(MixedUntypedPair)]
    [DatabaseLines(WorkWithUntyped)]
    [DatabaseLines(HomePair)]
    public async Task ChangeAsync_SeveralEmailsWithoutAWorkType_AcceptsActivation(
        int databaseLevel,
        int efLevel,
        string emails
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await host.CreateAsync("Users", ScimEntraRuleHost.User("demo", emails), Source, cancellationToken);

        // Act
        var accepted = await host.ChangeAsync(ScimEntraRuleHost.Admin(Source), "entra", 0, true, cancellationToken);

        // Assert
        Assert.Equal((true, 1), (accepted.Accepted, accepted.Revision));
        Assert.Empty(accepted.Conflicts);
    }

    [Theory]
    [DatabaseLines(UntypedPair, 2, 0, "POST", HttpStatusCode.Created)]
    [DatabaseLines(UntypedPair, 2, 0, "PUT", HttpStatusCode.OK)]
    [DatabaseLines(UntypedPair, 2, 0, "PATCH", HttpStatusCode.OK)]
    [DatabaseLines(NullTypedPair, 2, 0, "POST", HttpStatusCode.Created)]
    [DatabaseLines(NullTypedPair, 2, 0, "PUT", HttpStatusCode.OK)]
    [DatabaseLines(NullTypedPair, 2, 0, "PATCH", HttpStatusCode.OK)]
    [DatabaseLines(MixedUntypedPair, 2, 0, "POST", HttpStatusCode.Created)]
    [DatabaseLines(MixedUntypedPair, 2, 0, "PUT", HttpStatusCode.OK)]
    [DatabaseLines(MixedUntypedPair, 2, 0, "PATCH", HttpStatusCode.OK)]
    [DatabaseLines(WorkWithUntyped, 3, 1, "POST", HttpStatusCode.Created)]
    [DatabaseLines(WorkWithUntyped, 3, 1, "PUT", HttpStatusCode.OK)]
    [DatabaseLines(WorkWithUntyped, 3, 1, "PATCH", HttpStatusCode.OK)]
    [DatabaseLines(HomePair, 2, 2, "POST", HttpStatusCode.Created)]
    [DatabaseLines(HomePair, 2, 2, "PUT", HttpStatusCode.OK)]
    [DatabaseLines(HomePair, 2, 2, "PATCH", HttpStatusCode.OK)]
    public async Task Write_SeveralEmailsWithoutAWorkTypeOnceActive_StoresEveryEmailWithItsType(
        int databaseLevel,
        int efLevel,
        string emails,
        int stored,
        int typed,
        string write,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var id = await host.CreateAsync("Users", ScimEntraRuleHost.User("demo", emails), Source, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);
        var writes = new EntraWrites(
            "Users",
            id,
            ScimEntraRuleHost.User("other", emails),
            ScimEntraRuleHost.User("demo", emails),
            ScimEntraRuleHost.Patch("replace", "emails", emails));

        // Act
        var (status, user) = await SubmitWriteAsync(host, write, writes, cancellationToken);

        // Assert
        Assert.Equal(expected, status);
        var values = user
            .GetProperty("emails")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(stored, values.Length);
        Assert.Equal(typed, values.Count(value => value.TryGetProperty("type", out _)));
    }

    // WHY: Deactivating and then reactivating the profile is one sequence; the contract is that emails without a work
    // type let both changes pass at the next profile revision.
    [Theory]
    [DatabaseLines(UntypedPair)]
    [DatabaseLines(NullTypedPair)]
    [DatabaseLines(MixedUntypedPair)]
    [DatabaseLines(WorkWithUntyped)]
    [DatabaseLines(HomePair)]
    public async Task ChangeAsync_DeactivationAndReactivationWithEmailsWithoutAWorkType_AreAccepted(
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
        await host.CreateAsync("Users", ScimEntraRuleHost.User("demo", emails), Source, cancellationToken);
        await host.CreateAsync("Users", ScimEntraRuleHost.User("other", emails), Source, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);

        // Act
        var deactivated = await host.ChangeAsync(admin, "entra", 1, false, cancellationToken);
        var reactivated = await host.ChangeAsync(admin, "entra", 2, true, cancellationToken);

        // Assert
        Assert.True(deactivated.Accepted);
        Assert.True(reactivated.Accepted);
    }
}
