namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Password writes through a real store with the shipped assignment policy, a refusing host policy and a peppered
/// verifier.
/// </summary>
public abstract partial class ScimPasswordStoreSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Accepted = "violet anchors drift past noon";
    private const string LoginName = "harbor.master@anchor.example";

    protected ScimPasswordStoreSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private static ScimResourceTypeDefinition UserType => ScimIdentityResourceTypes.User;

    // WHY: The last value has 15 characters before and 14 after its composition, which is the counted form.
    [Theory]
    [DatabaseLines("qwmzxkvjhpltrb")]
    [DatabaseLines("PassWordPassWord")]
    [DatabaseLines("123456789012345")]
    [DatabaseLines("HARBOR.master@anchor.example")]
    [DatabaseLines("harbor.master@anchor.example2024!")]
    [DatabaseLines("harbor.office@anchor.example")]
    [DatabaseLines("e\u0301qwmzxkvjhpltr")]
    public async Task CreateAsync_PasswordTheShippedPolicyRefuses_Returns400AndStoresNothing(
        int databaseLevel,
        int efLevel,
        string password
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var error = await Record.ExceptionAsync(() => rig.CreateAsync(password));

        // Assert
        AssertRefused(error);
        await using var read = new DbContext(rig.Options);
        Assert.False(
            await read
                .Set<ScimUser>()
                .AnyAsync(TestCancellationToken));

        Assert.False(
            await read
                .Set<ScimJournalEntry>()
                .AnyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ListedPasswordUnderATurkishCulture_IsStillRefused(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        Exception? error;

        // Act
        try
        {
            error = await Record.ExceptionAsync(() => rig.CreateAsync("INTERNATIONALIZATION"));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        // Assert
        AssertRefused(error);
    }

    [Theory]
    [DatabaseLines("qwmzxkvjhpltrbn")]
    [DatabaseLines("e\u0301qwmzxkvjhpltrb")]
    public async Task CreateAsync_FifteenComposedCharacters_StoresAVerifierThatAcceptsThem(
        int databaseLevel,
        int efLevel,
        string password
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);

        // Act
        await rig.CreateAsync(password);

        // Assert
        Assert.True(await rig.VerifiesAsync(password));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_PasswordOfTheMaximumLength_StoresAVerifierThatDependsOnItsLastCharacter(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);
        var common = new string('q', 1023);

        // Act
        await rig.CreateAsync(common + "a");

        // Assert
        Assert.True(await rig.VerifiesAsync(common + "a"));
        Assert.False(await rig.VerifiesAsync(common + "b"));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_OnlyThePasswordSetToTheStoredUserName_Returns400AndKeepsTheVerifier(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);
        await rig.CreateAsync(Accepted);

        // Act
        var error = await Record.ExceptionAsync(() => rig.UpdateAsync(LoginName, true));

        // Assert
        AssertRefused(error);
        Assert.True(await rig.VerifiesAsync(Accepted));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FailingContextGrant_Returns500AndStoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            grant: new Grant(_ => throw new InvalidOperationException("directory lost")));

        // Act
        var error = await Record.ExceptionAsync(() => rig.CreateAsync(Accepted));

        // Assert
        Assert.Equal(
            500,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        await using var read = new DbContext(rig.Options);
        Assert.False(
            await read
                .Set<ScimUser>()
                .AnyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_RefusingHostPolicy_Returns400ForTheRequestedSourceAndStoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var policy = new RefusingPolicy { Refuses = true };
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel, policy);

        // Act
        var error = await Record.ExceptionAsync(() => rig.CreateAsync(Accepted));

        // Assert
        AssertRefused(error);
        Assert.Equal([("tenant", "source", Accepted)], policy.Decisions);
        await using var read = new DbContext(rig.Options);
        Assert.False(
            await read
                .Set<ScimUser>()
                .AnyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchOrReplaceAsync_RefusingHostPolicy_Returns400AndKeepsVerifierRevisionAndJournal(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        var policy = new RefusingPolicy();
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel, policy);
        await rig.CreateAsync(Accepted);
        policy.Refuses = true;

        // Act
        var error = await Record.ExceptionAsync(() => rig.UpdateAsync("another accepted passphrase", patch));

        // Assert
        AssertRefused(error);
        Assert.True(await rig.VerifiesAsync(Accepted));
        await using var read = new DbContext(rig.Options);
        Assert.Equal(
            1,
            (await read
                .Set<ScimResourceRecord>()
                .SingleAsync(TestCancellationToken)).Revision);

        Assert.Equal(
            1,
            await read
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_TwoConcurrentPasswords_LeavesOneCompleteVerifier(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);
        await rig.CreateAsync(Accepted);
        string[] passwords = ["first concurrent passphrase", "second concurrent passphrase"];

        // Act
        var errors = await UpdateAtOnceAsync(rig, passwords);

        // Assert
        var accepted = new List<string>();
        foreach (var password in passwords)
        {
            if (await rig.VerifiesAsync(password))
            {
                accepted.Add(password);
            }
        }

        var stored = Assert.Single(accepted);
        Assert.Null(errors[Array.IndexOf(passwords, stored)]);
    }

    /// <summary>Starts one update per password and returns the error of each one.</summary>
    private static Task<Exception?[]> UpdateAtOnceAsync(
        Rig rig,
        string[] passwords
    ) => Task.WhenAll(
        passwords
            .Select(password => Record
                .ExceptionAsync(() => rig.UpdateElsewhereAsync(password))
                .AsTask())
            .ToArray());

    private static void AssertRefused(
        Exception? error
    )
    {
        var refused = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, ScimErrorKeywords.InvalidValue), (refused.Status, refused.ScimType));
    }
}
