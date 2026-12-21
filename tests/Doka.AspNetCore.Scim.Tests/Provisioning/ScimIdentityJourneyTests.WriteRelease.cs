using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string ReleaseActor = "cache";

    private static readonly string[] s_releasePatchSchemas = ["urn:ietf:params:scim:api:messages:2.0:PatchOp"];

    // WHY: The write budget outlasts any test run; only the jump of the release clock lets it expire, so no case
    // depends on how fast the host runs.
    private static readonly TimeSpan s_releaseBudget = TimeSpan.FromHours(1);
    private readonly ScimJumpClock _releaseClock = new();
    private ChangeOnCommit? _releaseChange;

    public static TheoryData<string, bool, string> ReleaseChanges => new(
        ("POST", false, "withdraw"),
        ("PUT", false, "withdraw"),
        ("PATCH", false, "withdraw"),
        ("POST", true, "withdraw"),
        ("PUT", true, "withdraw"),
        ("PATCH", true, "withdraw"),
        ("PATCH", true, "rebind"),
        ("PATCH", false, "related"),
        ("PATCH", false, "expand"));

    // WHY: A rebound subject is no longer found; every other change withdraws the response.
    public static TheoryData<string, bool, string, HttpStatusCode> ReleaseStatuses => new(
        ("POST", false, "withdraw", HttpStatusCode.ServiceUnavailable),
        ("PUT", false, "withdraw", HttpStatusCode.ServiceUnavailable),
        ("PATCH", false, "withdraw", HttpStatusCode.ServiceUnavailable),
        ("POST", true, "withdraw", HttpStatusCode.ServiceUnavailable),
        ("PUT", true, "withdraw", HttpStatusCode.ServiceUnavailable),
        ("PATCH", true, "withdraw", HttpStatusCode.ServiceUnavailable),
        ("PATCH", true, "rebind", HttpStatusCode.NotFound),
        ("PATCH", false, "related", HttpStatusCode.ServiceUnavailable),
        ("PATCH", false, "expand", HttpStatusCode.ServiceUnavailable));

    // WHY: A create journals one revision; an update journals the arranged create and its own revision.
    public static TheoryData<string, bool, string, int> ReleaseJournals => new(
        ("POST", false, "withdraw", 1),
        ("PUT", false, "withdraw", 2),
        ("PATCH", false, "withdraw", 2),
        ("POST", true, "withdraw", 1),
        ("PUT", true, "withdraw", 2),
        ("PATCH", true, "withdraw", 2),
        ("PATCH", true, "rebind", 2),
        ("PATCH", false, "related", 2),
        ("PATCH", false, "expand", 2));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PatchBadge_BudgetExpiresDuringTheRelease_Returns503WithoutRepresentationHeaders(
        bool changesValue
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateReleaseBadgeAsync(cancellationToken);
        var requests = DelayThirdResolutionBeyondTheBudget();

        // Act
        using var response = await PatchIssuerAsync(path, changesValue, cancellationToken);

        // Assert
        Assert.Equal(3, requests());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.Null(response.Content.Headers.ContentLocation);
        Assert.Null(response.Headers.Location);
    }

    [Theory]
    [InlineData(true, "Committed", 2)]
    [InlineData(false, "NoChange", 1)]
    public async Task PatchBadge_BudgetExpiresDuringTheRelease_AuditsAndJournalsTheConfirmedEffect(
        bool changesValue,
        string effect,
        int journal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateReleaseBadgeAsync(cancellationToken);
        DelayThirdResolutionBeyondTheBudget();

        // Act
        using var response = await PatchIssuerAsync(path, changesValue, cancellationToken);

        // Assert
        var audit = await ReadAuditAsync(cancellationToken);
        Assert.Equal(effect, audit.ResourceEffect);
        Assert.Equal(503, audit.HttpStatus);
        Assert.Equal(journal, await CountJournalEntriesAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(ReleaseStatuses))]
    public async Task WriteResource_AuthorizationChangedAtCommit_RefusesTheResponseWithoutDisclosure(
        string verb,
        bool me,
        string change,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var release = await PrepareReleaseAsync(verb, me, change, cancellationToken);

        // Act
        using var response = await SendAsync(
            new HttpMethod(verb),
            release.Path,
            ReleaseActor,
            release.Body,
            cancellationToken);

        // Assert
        var subject = App.Services.GetRequiredService<SubjectBinding>()
            .Id;

        Assert.Equal(status, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.Equal(
            me && verb != "POST" && status != HttpStatusCode.NotFound
                ? new Uri("https://test.example/scim/v2/Users/" + subject)
                : null,
            response.Headers.Location);

        Assert.Null(response.Content.Headers.ContentLocation);
        Assert.DoesNotContain(
            "fixture-after",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(ReleaseJournals))]
    public async Task WriteResource_AuthorizationChangedAtCommit_AuditsAndJournalsTheCommittedWrite(
        string verb,
        bool me,
        string change,
        int journaled
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var release = await PrepareReleaseAsync(verb, me, change, cancellationToken);

        // Act
        using var response = await SendAsync(
            new HttpMethod(verb),
            release.Path,
            ReleaseActor,
            release.Body,
            cancellationToken);

        // Assert
        var audit = await ReadAuditAsync(cancellationToken);
        Assert.Equal("Committed", audit.ResourceEffect);
        Assert.Equal((int)response.StatusCode, audit.HttpStatus);
        Assert.Equal(journaled, await CountJournalEntriesAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(ReleaseChanges))]
    public async Task WriteResource_AuthorizationChangedAtCommit_StoresTheWrite(
        string verb,
        bool me,
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var release = await PrepareReleaseAsync(verb, me, change, cancellationToken);

        // Act
        using var response = await SendAsync(
            new HttpMethod(verb),
            release.Path,
            ReleaseActor,
            release.Body,
            cancellationToken);

        // Assert
        var access = App.Services.GetRequiredService<Access>();
        access.HiddenResponseField = null;
        access.Related = null;
        await using var di = App.Services.CreateAsyncScope();
        var item = (await di
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .OrderBy(row => row.Revision)
            .FirstAsync(cancellationToken)).ResourceId;

        using var fetched = await SendAsync(
            HttpMethod.Get,
            (me
                ? "Users/"
                : "/cache-proof/Badges/")
            + item
            + "?attributes="
            + release.Field,
            ReleaseActor,
            cancellationToken);

        using var stored = await ReadAsync(fetched, cancellationToken);
        Assert.Equal(
            "fixture-after",
            stored
                .RootElement
                .GetProperty(release.Field)
                .GetString());
    }

    private async Task<string> CreateReleaseBadgeAsync(
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync(
            "/cache-proof/Badges",
            """{"schemas":["urn:example:badge"],"issuer":"initial"}""",
            ReleaseActor,
            cancellationToken);

        RequireOutcome("Committed", (await ReadAuditAsync(cancellationToken)).ResourceEffect);

        return "/cache-proof/Badges/" + id;
    }

    private Func<int> DelayThirdResolutionBeyondTheBudget()
    {
        var requests = 0;
        App.Services.GetRequiredService<Access>()
            .BeforeResolve = callbackCancellationToken => ++requests == 3
            ? WaitBeyondTheBudgetAsync(callbackCancellationToken)
            : Task.CompletedTask;

        return () => requests;
    }

    private Task WaitBeyondTheBudgetAsync(
        CancellationToken budgetCancellationToken
    )
    {
        _releaseClock.Jump(s_releaseBudget + TimeSpan.FromSeconds(1));

        return Task.Delay(Timeout.InfiniteTimeSpan, budgetCancellationToken);
    }

    private Task<HttpResponseMessage> PatchIssuerAsync(
        string path,
        bool changesValue,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        path,
        ReleaseActor,
        JsonSerializer.Serialize(
            new
            {
                schemas = s_releasePatchSchemas,
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = "issuer",
                        value = changesValue
                            ? "changed"
                            : "initial",
                    },
                },
            }),
        cancellationToken);

    private async Task<ReleaseRequest> PrepareReleaseAsync(
        string verb,
        bool me,
        string change,
        CancellationToken cancellationToken
    )
    {
        var access = App.Services.GetRequiredService<Access>();
        var subjects = App.Services.GetRequiredService<SubjectBinding>();
        subjects.SubjectKey = "write-release";
        var path = me
            ? "Me"
            : "/cache-proof/Badges";

        var field = me
            ? "displayName"
            : "issuer";

        if (verb != "POST")
        {
            var (id, _) = await CreateResourceAsync(path, ReleaseBody(me, "old"), ReleaseActor, cancellationToken);
            if (me)
            {
                subjects.Id = id;
            }
            else
            {
                path += "/" + id;
            }

            RequireOutcome("Committed", (await ReadAuditAsync(cancellationToken)).ResourceEffect);
        }

        if (change == "expand")
        {
            access.HiddenResponseField = field;
        }

        if (verb == "PATCH")
        {
            access.NoContent = !me;
        }

        _releaseChange = new ChangeOnCommit(() =>
        {
            switch (change)
            {
                case "rebind": subjects.Id = "another-user"; break;
                case "related": access.Related = []; break;
                case "expand": access.HiddenResponseField = null; break;
                default: access.HiddenResponseField = field; break;
            }
        });

        var body = verb == "PATCH"
            ? JsonSerializer.Serialize(
                new
                {
                    schemas = s_releasePatchSchemas,
                    Operations = new[]
                    {
                        new
                        {
                            op = "replace",
                            path = field,
                            value = "fixture-after",
                        },
                    },
                })
            : ReleaseBody(me, "fixture-after");

        return new ReleaseRequest(path, field, body);
    }

    private static string ReleaseBody(
        bool me,
        string value
    ) => me
        ? JsonSerializer.Serialize(
            new
            {
                schemas = new[] { ScimIdentitySchemas.User.Id },
                userName = "release",
                displayName = value,
            })
        : JsonSerializer.Serialize(
            new
            {
                schemas = new[] { s_privateType.BaseSchema.Id },
                issuer = value,
            });

    private sealed record ReleaseRequest(
        string Path,
        string Field,
        string Body
    );

    private sealed class ChangeOnCommit : DbTransactionInterceptor
    {
        private readonly Action _change;

        public ChangeOnCommit(
            Action change
        )
        {
            _change = change;
        }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (eventData
                    .Context
                    ?.ChangeTracker
                    .Entries<ScimJournalEntry>()
                    .Any(row => row.State == EntityState.Added)
                == true)
            {
                _change();
            }

            return Task.CompletedTask;
        }
    }
}
