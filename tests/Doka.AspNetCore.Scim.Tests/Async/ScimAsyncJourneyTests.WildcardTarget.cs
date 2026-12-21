using System.Globalization;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string WildcardSubject = """{"schemas":"""
        + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"subject"}""";

    private static readonly (string Target, bool NoneMatch, int Status, int Stored)[] s_initialWildcards =
    [
        ("Me", false, 412, 0),
        ("Users", true, 412, 0),
        ("Users", false, 201, 1),
        ("Me", true, 201, 1),
    ];

    public static TheoryData<bool, string, bool, int> InitialWildcardStatuses { get; } =
        InitialWildcardRows(row => row.Status);

    public static TheoryData<bool, string, bool, int> InitialWildcardStorage { get; } =
        InitialWildcardRows(row => row.Stored);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostMe_MalformedBodyWithIfMatchWildcard_Returns400(
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var malformed = await SendAsync(
            HttpMethod.Post,
            "Me",
            new AsyncSend("""{"schemas":[]} trailing""")
            {
                Async = deferred,
                Condition = "*",
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
    }

    [Theory]
    [MemberData(nameof(InitialWildcardStatuses))]
    public async Task PostWithWildcardPrecondition_InitialTarget_EvaluatesTheWildcardOnTheActualTarget(
        bool deferred,
        string target,
        bool noneMatch,
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var outcome = await PostWithWildcardAsync(
            new WildcardPost(target, noneMatch, "subject", deferred),
            cancellationToken);

        // Assert
        Assert.Equal(status, outcome.Status);
    }

    [Theory]
    [MemberData(nameof(InitialWildcardStorage))]
    public async Task PostWithWildcardPrecondition_InitialTarget_StoresAndJournalsOnlyCreatedUsers(
        bool deferred,
        string target,
        bool noneMatch,
        int stored
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        await PostWithWildcardAsync(new WildcardPost(target, noneMatch, "subject", deferred), cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            stored,
            await db
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            stored,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    [Fact]
    public async Task GetAsyncResult_MeBindingChangedWhileTheCreateWasQueued_CompletesWith404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var outcome = await PostWithWildcardAsync(
            new WildcardPost("Me", true, "changed", true) { ChangeBinding = true },
            cancellationToken);

        // Assert
        Assert.Equal(404, outcome.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostMe_IfNoneMatchWildcardWithABoundSubject_Returns404(
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await BindCreatedMeAsync(deferred, cancellationToken);

        // Act
        var outcome = await PostWithWildcardAsync(
            new WildcardPost("Me", true, "already-bound", deferred),
            cancellationToken);

        // Assert
        Assert.Equal(404, outcome.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetMe_IfNoneMatchWildcardWithABoundSubject_Returns304(
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await BindCreatedMeAsync(deferred, cancellationToken);

        // Act
        using var bound = await SendAsync(HttpMethod.Get, "Me", new AsyncSend { NoneMatch = "*" }, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, bound.StatusCode);
    }

    private static TheoryData<bool, string, bool, int> InitialWildcardRows(
        Func<(string Target, bool NoneMatch, int Status, int Stored), int> expected
    )
    {
        var data = new TheoryData<bool, string, bool, int>();
        foreach (var deferred in new[] { false, true })
        {
            foreach (var row in s_initialWildcards)
            {
                data.Add(deferred, row.Target, row.NoneMatch, expected(row));
            }
        }

        return data;
    }

    private async Task BindCreatedMeAsync(
        bool deferred,
        CancellationToken cancellationToken
    )
    {
        var created = await PostWithWildcardAsync(new WildcardPost("Me", true, "self", deferred), cancellationToken);
        RequireOutcome(201, created.Status);
        _authority.AliasSubject = created.Subject;
    }

    /// <summary>
    /// Posts the user with If-Match or If-None-Match set to the wildcard and returns the status and created subject,
    /// read from the response or, for a deferred request, from its signed completion.
    /// </summary>
    private async Task<WildcardOutcome> PostWithWildcardAsync(
        WildcardPost post,
        CancellationToken cancellationToken
    )
    {
        _authority.CanRun = false;
        using var response = await SendAsync(
            HttpMethod.Post,
            post.Target,
            new AsyncSend(WildcardSubject.Replace("subject", post.Name, StringComparison.Ordinal))
            {
                Async = post.Deferred,
                Condition = post.NoneMatch
                    ? null
                    : "*",
                NoneMatch = post.NoneMatch
                    ? "*"
                    : null,
            },
            cancellationToken);

        if (response.StatusCode != HttpStatusCode.Accepted)
        {
            return new WildcardOutcome(
                (int)response.StatusCode,
                response.StatusCode == HttpStatusCode.Created
                    ? (await ReadAsync(response, cancellationToken))
                    .GetProperty("id")
                    .GetString()
                    : null);
        }

        if (post.ChangeBinding)
        {
            _authority.AliasSubject = "newly-bound";
        }

        _authority.CanRun = true;
        var token = await ResultAsync(
            "AsyncResults/"
            + response
                .Headers
                .GetValues("Set-Txn")
                .Single(),
            cancellationToken);

        var completion = (await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key))
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        var status = int.Parse(
            Assert.IsType<string>(
                completion
                    .GetProperty("status")
                    .GetString(),
                exactMatch: false),
            CultureInfo.InvariantCulture);

        return new WildcardOutcome(
            status,
            status == 201
                ? completion
                    .GetProperty("response")
                    .GetProperty("id")
                    .GetString()
                : null);
    }

    private sealed record WildcardPost(
        string Target,
        bool NoneMatch,
        string Name,
        bool Deferred
    )
    {
        public bool ChangeBinding { get; init; }
    }

    private sealed record WildcardOutcome(
        int Status,
        string? Subject
    );
}
