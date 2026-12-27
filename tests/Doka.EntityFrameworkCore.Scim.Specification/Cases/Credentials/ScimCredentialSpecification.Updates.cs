namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCredentialSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchOrReplaceAsync_Password_IsDerivedOnceWithoutAnOpenTransaction(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);
        var id = await CreateWithoutPasswordAsync(rig);
        var transactions = new List<IDbContextTransaction?>();

        // WHY: The callback runs during the update this method awaits, before the rig is disposed.
        // ReSharper disable once AccessToDisposedClosure
        rig.Deriving = () => transactions.Add(rig.Db.Database.CurrentTransaction);

        // Act
        await rig.UpdatePasswordAsync(id, patch);

        // Assert
        Assert.Null(Assert.Single(transactions));
        Assert.NotNull(await VerifierAsync(rig));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchOrReplaceAsync_StaleCondition_Returns412WithoutDerivation(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);
        var id = await CreateWithoutPasswordAsync(rig);

        // Act
        var error = await Record.ExceptionAsync(() => rig.UpdatePasswordAsync(
            id,
            patch,
            _ => throw new ScimProtocolException(412, null, "The version is stale.")));

        // Assert
        Assert.Equal(
            412,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(0, rig.Crypto.Calls);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchOrReplaceAsync_PasswordOfAnUnknownUser_Returns404WithoutDerivation(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);
        await CreateWithoutPasswordAsync(rig);

        // Act
        var error = await Record.ExceptionAsync(() => rig.UpdatePasswordAsync("unknown", patch));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(0, rig.Crypto.Calls);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchOrReplaceAsync_TransactionRepeatedAfterATransientFailure_DerivesOnce(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        var failure = new ScimFirstCommandFailure(IsJournalInsert, () => new ScimTransientFailure()) { Armed = false };
        await using var rig = await CredentialRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            configure: options => ScimRetryingExecutionStrategy
                .Use(options)
                .AddInterceptors(failure));

        var id = await CreateWithoutPasswordAsync(rig);
        failure.Armed = true;

        // Act
        await rig.UpdatePasswordAsync(id, patch);

        // Assert
        failure.Armed = false;
        Assert.Equal(2, failure.Matches);
        Assert.Equal(1, rig.Crypto.Calls);
        Assert.NotNull(await VerifierAsync(rig));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_UserRenamedDuringTheDerivation_ChecksThePolicyWithTheNewName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);
        var id = await CreateWithoutPasswordAsync(rig);

        // WHY: The callback runs during the update this method awaits, before the rig is disposed.
        // ReSharper disable once AccessToDisposedClosure
        rig.Deriving = () => rig
            .RenameElsewhereAsync(id, "synthetic example")
            .GetAwaiter()
            .GetResult();

        // Act
        var error = await Record.ExceptionAsync(() => rig.UpdatePasswordAsync(id, true));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(1, rig.Crypto.Calls);
        Assert.Null(await VerifierAsync(rig));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_UserRenamedToAnAcceptedNameDuringTheDerivation_StoresTheDerivedVerifier(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);
        var id = await CreateWithoutPasswordAsync(rig);

        // WHY: The callback runs during the update this method awaits, before the rig is disposed.
        // ReSharper disable once AccessToDisposedClosure
        rig.Deriving = () => rig
            .RenameElsewhereAsync(id, "renamed")
            .GetAwaiter()
            .GetResult();

        // Act
        await rig.UpdatePasswordAsync(id, true);

        // Assert
        Assert.Equal(1, rig.Crypto.Calls);
        Assert.Equal(["Example"], rig.Policy.Contexts[0]);
        Assert.Equal(["renamed"], rig.Policy.Contexts[^1]);
        Assert.NotNull(await VerifierAsync(rig));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_NewUserName_KeepsTheStoredVerifierWithoutDerivation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);
        await rig.ArrangeAsync(CredentialStage.Created);
        var before = await VerifierAsync(rig);

        // Act
        await rig.RenameElsewhereAsync(rig.Id, Password);

        // Assert
        var after = await VerifierAsync(rig);
        Assert.NotNull(before);
        Assert.Equal(before.Tag, after?.Tag);
        Assert.Equal(1, rig.Crypto.Calls);
    }

    [Theory]
    [DatabaseLines]
    public async Task QueueAsync_PasswordPatch_CompletesAndStoresTheVerifier(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var host = await ScimEntraRuleHost.StartAsync(
            options => database.UseHost(options),
            ScimEntraRuleHost.Setup.QueuedWrites,
            TestCancellationToken);

        var id = await host.CreateAsync("Users", ScimEntraRuleHost.User("ada", "[]"), "okta", TestCancellationToken);

        // Act
        var queued = await host.QueueAsync(
            HttpMethod.Patch,
            "Users/" + id,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
            "Operations":[{"op":"replace","path":"password","value":"violet anchors drift past noon"}]}
            """,
            "okta",
            TestCancellationToken);

        var completed = await host.CompletionAsync(queued, "okta", TestCancellationToken);

        // Assert
        Assert.Equal(
            "200",
            completed
                .GetProperty("status")
                .GetString());

        await using var read = new DbContext(
            database
                .UseHost(new DbContextOptionsBuilder())
                .UseScimStore()
                .Options);

        Assert.NotNull(
            (await read
                .Set<ScimUser>()
                .AsNoTracking()
                .SingleAsync(TestCancellationToken)).PasswordVerifier);
    }

    private static bool IsJournalInsert(
        string command
    ) => command.Contains("INSERT", StringComparison.OrdinalIgnoreCase)
        && command.Contains("ScimJournal", StringComparison.Ordinal);

    private static async Task<string> CreateWithoutPasswordAsync(
        CredentialRig rig
    ) => IdOf(
        await rig.Service.CreateAsync(ScimCredentialValues.OktaScope, UserType, Body(null), TestCancellationToken));

    private static async Task<ScimPasswordVerifier?> VerifierAsync(
        CredentialRig rig
    )
    {
        await using var read = new DbContext(rig.Options);

        return (await read
            .Set<ScimUser>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken)).PasswordVerifier;
    }
}
