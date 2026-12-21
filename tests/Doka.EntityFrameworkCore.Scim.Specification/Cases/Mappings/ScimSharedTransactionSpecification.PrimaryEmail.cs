using Doka.Scim.Protocol.Mapping;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSharedTransactionSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task CreateAsync_UserWithAPrimaryEmail_ProjectsThatEmail(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var rig = await StartEmailAsync(databaseLevel, efLevel, shared);

        // Act
        await CreatePersonAsync(rig);

        // Assert
        Assert.Equal(
            "work@example.test",
            Assert.Single(await rig.ReadAccountsAsync())
                .Login);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_PrimaryMovedToAnotherEmail_ProjectsTheNewPrimaryWithTheJournal(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var rig = await StartEmailAsync(databaseLevel, efLevel, shared);
        var id = await CreatePersonAsync(rig);

        // Act
        await MovePrimaryAsync(rig, id);

        // Assert
        var view = await ViewAsync(rig, id);
        Assert.Equal(("home@example.test", "home@example.test", 2L), (view.Email, view.Login, view.Revision));
        Assert.Equal(["create", "patch"], view.Operations);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_HostRejectsTheProjectedEmail_ThrowsAndKeepsTheOldPrimaryAndJournal(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var rig = await StartEmailAsync(databaseLevel, efLevel, shared);
        var id = await CreatePersonAsync(rig);
        await rig.Database.RejectUpdatesAsync(
            "Accounts",
            "Login",
            "Host rejected contact change",
            TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => MovePrimaryAsync(rig, id));

        // Assert
        Assert.IsType<DbUpdateException>(error);
        var view = await ViewAsync(rig, id);
        Assert.Equal(("work@example.test", "work@example.test", 1L), (view.Email, view.Login, view.Revision));
        Assert.Equal(["create"], view.Operations);
    }

    private Task<ProfileRig> StartEmailAsync(
        int databaseLevel,
        int efLevel,
        bool shared
    ) => ProfileRig.StartAsync(
        Server,
        databaseLevel,
        efLevel,
        shared,
        new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "preferred-contact", "1")
            .Convert(
                "emails",
                account => account.Login,
                values => values
                    .EnumerateArray()
                    .Single(entry => entry.TryGetProperty("primary", out var flag) && flag.GetBoolean())
                    .GetProperty("value")
                    .GetString())
            .Compile(),
        async (db, _, id, callbackCancellationToken) =>
        {
            var account = await db.Accounts.SingleOrDefaultAsync(row => row.Subject == id, callbackCancellationToken);
            if (account is null)
            {
                account = new Account { Subject = id };
                db.Accounts.Add(account);
            }

            return new ScimProfileTarget<Account>(account, _ => true);
        });

    /// <summary>Creates a person with a primary work email and a home email in a scope of its own.</summary>
    private static async Task<string> CreatePersonAsync(
        ProfileRig rig
    )
    {
        using var creation = rig.Provider.CreateScope();
        var input = ScimResourceInputValidator.Parse(
            """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"person",
                 "emails":[{"type":"work","value":"work@example.test","primary":true},
                           {"type":"home","value":"home@example.test"}]}
                """u8.ToArray(),
            ScimIdentityResourceTypes.User);

        return IdOf(
            await creation
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(
                    ScimSharedTransactionValues.EmailSource,
                    ScimIdentityResourceTypes.User,
                    input,
                    TestCancellationToken));
    }

    /// <summary>Marks the home email as primary in a scope of its own.</summary>
    private static async Task MovePrimaryAsync(
        ProfileRig rig,
        string id
    )
    {
        using var update = rig.Provider.CreateScope();
        var patch = ScimPatchParser.Parse(
            """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                 "Operations":[{"op":"replace","path":"emails[type eq \"home\"].primary","value":true}]}
                """u8.ToArray(),
            ScimIdentityResourceTypes.User);

        await update
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .PatchAsync(
                ScimSharedTransactionValues.EmailSource,
                ScimIdentityResourceTypes.User,
                id,
                patch,
                null,
                TestCancellationToken);
    }

    /// <summary>Reads the stored primary email, the projected login, the revision and the journal operations.</summary>
    private static async Task<EmailView> ViewAsync(
        ProfileRig rig,
        string id
    )
    {
        using var inspection = rig.Provider.CreateScope();
        var current = inspection.ServiceProvider.GetRequiredService<Target>();
        var saved = await inspection
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .GetAsync(
                    ScimSharedTransactionValues.EmailSource,
                    ScimIdentityResourceTypes.User,
                    id,
                    TestCancellationToken)
            ?? throw new InvalidOperationException("The person does not exist.");

        var email = saved
            .Resource
            .GetProperty("emails")
            .EnumerateArray()
            .Single(entry => entry.TryGetProperty("primary", out var flag) && flag.GetBoolean())
            .GetProperty("value")
            .GetString();

        var login = await current
            .Accounts
            .Where(account => account.Subject == id)
            .Select(account => account.Login)
            .SingleAsync(TestCancellationToken);

        var operations = await current
            .Set<ScimJournalEntry>()
            .OrderBy(row => row.Revision)
            .Select(row => row.Operation)
            .ToArrayAsync(TestCancellationToken);

        return new EmailView(email, login, saved.Revision, operations);
    }

    /// <summary>The primary email, the projected login, the resource revision and the journal operations.</summary>
    private sealed record EmailView(
        string? Email,
        string? Login,
        long Revision,
        string[] Operations
    );
}
