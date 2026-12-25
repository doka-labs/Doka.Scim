using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext, "Title", "\"\"")]
    [DatabaseLines(ScimAccountVariant.SameContext, "Title", "null")]
    [DatabaseLines(ScimAccountVariant.SameContext, "Score", "0")]
    [DatabaseLines(ScimAccountVariant.SameContext, "Enabled", "false")]
    [DatabaseLines(ScimAccountVariant.SameContext, "Tags", "[]")]
    [DatabaseLines(ScimAccountVariant.SameContext, "Tags", "[\"local\",\"second\"]")]
    [DatabaseLines(ScimAccountVariant.SharedTransaction, "Tags", "[\"local\",\"second\"]")]
    [DatabaseLines(ScimAccountVariant.Durable, "Tags", "[\"local\",\"second\"]")]
    public async Task SetProfileOverrideAsync_AnyExplicitValue_WinsOverTheSource(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant,
        string destination,
        string value
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var run = await lab.OpenAsync(Policy(1), Profile(1));
        await CreateWithProfileAsync(run);

        // Act
        await OverrideFieldAsync(run, destination, value);

        // Assert
        var state = await run.Admin.InspectProfileAsync(Hr, "app", Main, destination, TestCancellationToken);
        Assert.NotNull(state);
        Assert.True(state.HasOverride);
        Assert.Equal(value, state.Effective?.GetRawText());
        Assert.NotEqual(value, state.Desired?.GetRawText());
    }

    [Theory]
    [DatabaseLines]
    public async Task SetProfileOverrideAsync_SetAndCleared_WritesNoJournalEntryAndNoResourceMessage(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var run = await lab.OpenAsync(Policy(1), Profile(1));
        var user = await CreateWithProfileAsync(run);

        // Act
        await OverrideFieldAsync(run, "Title", "\"manual\"");
        await OverrideFieldAsync(run, "Title", null);

        // Assert
        var stored = await run.Store.GetAsync(Hr, ScimIdentityResourceTypes.User, user, TestCancellationToken);
        Assert.NotNull(stored);
        Assert.Equal(1, stored.Revision);
        Assert.Equal(
            1,
            await lab.ReadAsync(db => db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken)));

        var messages = await lab.ReadAsync(db => db
            .Set<ScimDeliveryMessage>()
            .ToListAsync(TestCancellationToken));

        Assert.Equal(3, messages.Count);
        Assert.All(messages, message => Assert.True(message.AccountProjection));
    }

    [Theory]
    [DatabaseLines("override")]
    [DatabaseLines("profile-override")]
    [DatabaseLines("profile-override:Title")]
    public async Task SetOverrideAsync_ActorWithoutTheRight_ChangesNothing(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var run = await lab.OpenAsync(Policy(1), Profile(1));
        var user = await CreateWithProfileAsync(run);
        lab.Host.Denied.Add(operation);

        // Act
        var error = await Record.ExceptionAsync(() => operation == "override"
            ? run.OverrideAsync(false)
            : OverrideFieldAsync(run, "Title", "\"manual\""));

        // Assert
        Assert.IsType<UnauthorizedAccessException>(error);
        var fresh = await lab.OpenAsync(Policy(1), Profile(1));
        var state = await fresh.InspectAsync(Hr, user);
        Assert.Null(state.LocalStatusOverride);
        Assert.Equal(1, state.TargetRevision);
        Assert.True((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExpireDueAsync_OverrideRenewedAfterItWasFoundDue_StaysInEffect(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var due = new AfterFirstRead("OverrideSource");
        var first = await lab.OpenAsync(Policy(1));
        var user = await first.UserAsync(Hr, false);
        await first.OverrideAsync(true, lab.Clock.Now.AddMinutes(1));
        lab.Clock.Now += TimeSpan.FromMinutes(2);
        lab.Interceptor = due;
        var worker = await lab.OpenAsync(Policy(1));
        var clock = lab.Clock;
        due.Then = () => first.OverrideAsync(true, clock.Now.AddHours(1));

        // Act
        var expired = await worker
            .Services
            .GetRequiredService<IScimAccountOverrideMaintenance>()
            .ExpireDueAsync(8, TestCancellationToken);

        // Assert
        Assert.True(due.Ran);
        Assert.Equal(0, expired);
        Assert.True((await first.InspectAsync(Hr, user)).LocalStatusOverride);
        Assert.True((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task LinkAsync_ToAnotherAccount_LeavesTheOverrideWithTheFirstAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await lab.AddAccountAsync("second");
        var run = await lab.OpenAsync(Policy(1));
        var user = await run.UserAsync(Hr, true);
        await run.OverrideAsync(false);
        await run.DetachAsync(Hr, user);

        // Act
        await run.LinkAsync(Hr, user, "second");

        // Assert
        Assert.Null((await run.InspectAsync(Hr, user)).LocalStatusOverride);
        Assert.True((await lab.StateAsync("second")).Effective);
        Assert.False((await lab.StateAsync()).Effective);
    }

    private static async Task<string> CreateWithProfileAsync(
        ScimAccountLabRun run,
        string title = "source"
    )
    {
        var created = await run.Store.CreateAsync(
            Hr,
            ScimIdentityResourceTypes.User,
            ScimResourceInputValidator.Parse(
                Encoding.UTF8.GetBytes(
                    $$"""
                    {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"one","active":true,
                     "title":"{{title}}","nickName":"nick","emails":[{"value":"a@example.com","type":"work"}]}
                    """),
                ScimIdentityResourceTypes.User),
            TestCancellationToken);

        return created
            .Resource
            .GetProperty("id")
            .GetRequiredString();
    }

    private static async Task<long> OverrideFieldAsync(
        ScimAccountLabRun run,
        string destination,
        string? value
    )
    {
        var preview = await run.Admin.PreviewAsync(Hr, "app", Main, TestCancellationToken);
        using var document = JsonDocument.Parse(value ?? "null");

        return await run.Admin.SetProfileOverrideAsync(
            Hr,
            "app",
            Main,
            destination,
            new ScimLocalOverride<JsonElement>(value is not null, document.RootElement.Clone()),
            preview.TargetRevision,
            TestCancellationToken);
    }

    /// <summary>Maps the title, a score, a flag and a list to fields that the HR source owns.</summary>
    private static ScimManagedProfile<ScimLabAccount> Profile(
        long generation,
        Func<string, string>? title = null,
        string titleField = nameof(ScimLabAccount.Title),
        bool clearOnRelease = false,
        params string[] released
    )
    {
        var map = new ScimProfileMap<ScimLabAccount>(
            ScimIdentityResourceTypes.User,
            "profile",
            generation.ToString(CultureInfo.InvariantCulture));

        var convert = title ?? (text => text);
        map = titleField == nameof(ScimLabAccount.Title)
            ? map.Convert("title", row => row.Title, value => TextOf(value, convert))
            : map.Convert("title", row => row.Note, value => TextOf(value, convert));

        var projection = map
            .Convert("nickName", row => row.Score, _ => 7)
            .Convert("userName", row => row.Enabled, _ => true)
            .Convert<IReadOnlyList<string>?>("emails", row => row.Tags, _ => ["source"])
            .Compile();

        return new ScimManagedProfile<ScimLabAccount>(
            "tenant",
            "app",
            generation,
            projection,
            projection.Destinations.Select(name => new ScimProfileOwner(
                name,
                released.Contains(name, StringComparer.Ordinal)
                    ? []
                    : ["hr"],
                null,
                clearOnRelease)));

        static string? TextOf(
            JsonElement value,
            Func<string, string> convert
        ) => value.ValueKind == JsonValueKind.String
            ? convert(value.GetRequiredString())
            : null;
    }

    /// <summary>Runs one step of another writer right after a query returned its rows.</summary>
    private sealed class AfterFirstRead : DbCommandInterceptor
    {
        private readonly string _query;

        internal AfterFirstRead(
            string query
        )
        {
            _query = query;
        }

        internal Func<Task>? Then { get; set; }
        internal bool Ran { get; private set; }

        public override async ValueTask<InterceptionResult> DataReaderClosingAsync(
            DbCommand command,
            DataReaderClosingEventData eventData,
            InterceptionResult result
        )
        {
            if (Then is { } then
                && command.CommandText.Contains(_query, StringComparison.Ordinal))
            {
                Then = null;
                await eventData.DataReader.CloseAsync();
                await then();
                Ran = true;

                return InterceptionResult.Suppress();
            }

            return result;
        }
    }
}
