using System.IO;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimOperationWindowTests
{
    private const string Exhausted = "The configured SCIM operation time was exhausted.";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";
    private static readonly TimeSpan s_beyond = TimeSpan.FromSeconds(31);
    private static readonly TimeSpan s_within = TimeSpan.FromSeconds(29);

    private static readonly string[] s_entries =
    [
        "GET /Users/{id}", "GET /Users?filter=userName%20pr", "POST /Users/.search", "POST /Users", "PUT /Users/{id}",
        "PATCH /Users/{id}", "DELETE /Users/{id}", "POST /Bulk", "GET /Me", "PUT /Me", "PATCH /Me", "DELETE /Me",
    ];

    public static TheoryData<string> Entries() => [.. s_entries];

    public static TheoryData<string> EntriesOfOneRequest() => [.. s_entries.Where(entry => entry != "POST /Bulk")];

    public static TheoryData<string> EntriesWithABody() =>
    [
        "POST /Users/.search", "POST /Users", "PUT /Users/{id}", "PATCH /Users/{id}", "PUT /Me", "PATCH /Me",
    ];

    public static MatrixTheoryData<string, int> Revocations() => new(
        ["POST /Users", "PUT /Users/{id}", "PATCH /Users/{id}", "DELETE /Users/{id}"],
        [1, 2]);

    [Theory]
    [MemberData(nameof(Entries))]
    public async Task Send_FirstAuthorizationOutlastsTheBudget_Returns503WithoutEffect(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        var before = await fixture.StateAsync(cancellationToken);
        fixture.JumpAtAuthorization(1, s_beyond);

        // Act
        var (status, body) = await fixture.SendAsync(entry, cancellationToken);

        // Assert
        AssertExhausted(status, body);
        Assert.Equal(before, await fixture.StateAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public async Task Send_FirstAuthorizationStaysWithinTheBudget_IsProcessed(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        fixture.JumpAtAuthorization(1, s_within);

        // Act
        var (status, body) = await fixture.SendAsync(entry, cancellationToken);

        // Assert
        Assert.True(status is 200 or 201 or 204, $"{entry} returned {status}: {body}");
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public async Task Send_OnlyTheBudgetOfItsClassIsExceeded_Returns503(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken, Budgets(!IsRead(entry)));
        fixture.JumpAtAuthorization(1, s_within);

        // Act
        var (status, body) = await fixture.SendAsync(entry, cancellationToken);

        // Assert
        AssertExhausted(status, body);
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public async Task Send_OnlyTheBudgetOfTheOtherClassIsExceeded_IsProcessed(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken, Budgets(IsRead(entry)));
        fixture.JumpAtAuthorization(1, s_within);

        // Act
        var (status, body) = await fixture.SendAsync(entry, cancellationToken);

        // Assert
        Assert.True(status is 200 or 201 or 204, $"{entry} returned {status}: {body}");
    }

    private static bool IsRead(
        string entry
    ) => entry.StartsWith("GET ", StringComparison.Ordinal) || entry.EndsWith("/.search", StringComparison.Ordinal);

    private static ScimOperationBudgetOptions Budgets(
        bool longRead
    ) => new()
    {
        Read = TimeSpan.FromSeconds(
            longRead
                ? 60
                : 10),
        Write = TimeSpan.FromSeconds(
            longRead
                ? 10
                : 60),
    };

    [Theory]
    [InlineData("GET /Users/{id}")]
    [InlineData("GET /Users?filter=userName%20pr")]
    [InlineData("PUT /Users/{id}")]
    [InlineData("DELETE /Users/{id}")]
    public async Task Send_AccessResolverNeverAnswers_Returns503OnceTheBudgetIsExhausted(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        var before = await fixture.StateAsync(cancellationToken);
        var asked = fixture.StallAuthorization();

        // Act
        var sending = fixture.SendAsync(entry, cancellationToken);
        await asked.WaitAsync(cancellationToken);
        fixture.Clock.Jump(s_beyond);
        var (status, body) = await sending;

        // Assert
        AssertExhausted(status, body);
        Assert.Equal(before, await fixture.StateAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(EntriesWithABody))]
    public async Task Send_TimePassesWhileTheBodyIsReceived_IsProcessed(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        fixture.JumpWhileTheBodyIsReceived(s_beyond);

        // Act
        var (status, body) = await fixture.SendAsync(entry, cancellationToken);

        // Assert
        Assert.True(status is 200 or 201, $"{entry} returned {status}: {body}");
        Assert.Equal(1, fixture.Jumps);
    }

    [Theory]
    [MemberData(nameof(EntriesOfOneRequest))]
    public async Task Send_TimePassesWhileAdmissionIsEntered_IsProcessed(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        fixture.JumpWhileAdmissionIsEntered(s_beyond);

        // Act
        var (status, body) = await fixture.SendAsync(entry, cancellationToken);

        // Assert
        Assert.True(status is 200 or 201 or 204, $"{entry} returned {status}: {body}");
        Assert.Equal(1, fixture.Jumps);
    }

    [Theory]
    [MemberData(nameof(EntriesOfOneRequest))]
    public async Task Send_TimeBeforeAndAfterThePausesExceedsTheBudgetTogether_Returns503WithoutEffect(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        var before = await fixture.StateAsync(cancellationToken);
        fixture.JumpAtAuthorization(1, TimeSpan.FromSeconds(20));
        fixture.JumpAtAuthorization(2, TimeSpan.FromSeconds(20));

        // Act
        var (status, body) = await fixture.SendAsync(entry, cancellationToken);

        // Assert
        AssertExhausted(status, body);
        Assert.Equal(before, await fixture.StateAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(EntriesOfOneRequest))]
    public async Task Send_TimeBeforeAndAfterThePausesFitsTheBudgetTogether_IsProcessed(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        fixture.JumpAtAuthorization(1, TimeSpan.FromSeconds(20));
        fixture.JumpAtAuthorization(2, TimeSpan.FromSeconds(5));

        // Act
        var (status, body) = await fixture.SendAsync(entry, cancellationToken);

        // Assert
        Assert.True(status is 200 or 201 or 204, $"{entry} returned {status}: {body}");
    }

    [Fact]
    public async Task GetUsers_EachPageStaysWithinTheBudgetButNotBothTogether_ReturnsBothPages()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        await fixture.Host.CreateUserAsync("second", cancellationToken);
        const string page = "/Users?count=1&sortBy=userName&cursor=";
        fixture.JumpAtAuthorization(1, TimeSpan.FromSeconds(20));
        var (firstStatus, first) = await fixture.Host.AnswerAsync(HttpMethod.Get, page, cancellationToken);
        fixture.JumpAtAuthorization(fixture.Asked + 1, TimeSpan.FromSeconds(20));

        // Act
        var (secondStatus, second) = await fixture.Host.AnswerAsync(
            HttpMethod.Get,
            page
            + first
                .GetProperty("nextCursor")
                .GetString(),
            cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (firstStatus, secondStatus));
        Assert.Equal(
            "second",
            Assert
                .Single(
                    second
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task PostBulk_PlanningOutlastsTheBudget_Returns503WithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        var before = await fixture.StateAsync(cancellationToken);
        fixture.JumpBeforeValidation(s_beyond);

        // Act
        var (status, body) = await fixture.SendAsync("POST /Bulk", cancellationToken);

        // Assert
        AssertExhausted(status, body);
        Assert.Equal(before, await fixture.StateAsync(cancellationToken));
    }

    [Fact]
    public async Task PostBulk_PlanningStaysWithinTheBudget_IsProcessed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        fixture.JumpBeforeValidation(s_within);

        // Act
        var (status, body) = await fixture.SendAsync("POST /Bulk", cancellationToken);

        // Assert
        Assert.True(status is 200 or 201, $"The Bulk request returned {status}: {body}");
    }

    [Fact]
    public async Task PostSearch_BudgetIsExhaustedBetweenReceptionAndValidation_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        fixture.JumpBeforeValidation(s_beyond);

        // Act
        var (status, body) = await fixture.SendAsync("POST /Users/.search", cancellationToken);

        // Assert
        AssertExhausted(status, body);
    }

    [Fact]
    public async Task PostSearch_BudgetSufficesBetweenReceptionAndValidation_ReturnsTheResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        fixture.JumpBeforeValidation(s_within);

        // Act
        var (status, body) = await fixture.SendAsync("POST /Users/.search", cancellationToken);

        // Assert
        Assert.True(status == 200, $"The search returned {status}: {body}");
    }

    [Theory]
    [MemberData(nameof(Revocations))]
    public async Task Send_AccessIsWithdrawnBeforeTheChange_Returns404WithoutEffect(
        string entry,
        int withdrawnAt
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        var before = await fixture.StateAsync(cancellationToken);
        fixture.WithdrawAccessAt(withdrawnAt);

        // Act
        var (status, body) = await fixture.SendAsync(entry, cancellationToken);
        fixture.RestoreAccess();

        // Assert
        using var error = JsonDocument.Parse(body);
        Assert.Equal(404, status);
        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            "Resource not found.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.Equal(withdrawnAt, fixture.Asked);
        Assert.Equal(before, await fixture.StateAsync(cancellationToken));
    }

    private static void AssertExhausted(
        int status,
        string body
    )
    {
        using var error = JsonDocument.Parse(body);
        Assert.Equal(503, status);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            Exhausted,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());
    }

    private sealed class Hooks
    {
        internal Action? OnAdmission { get; set; }

        internal Action? OnBody { get; set; }

        internal Action? OnDuplicateCheck { get; set; }

        internal Func<CancellationToken, Task>? OnSubject { get; set; }

        internal string? SubjectId { get; set; }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly Hooks _hooks;
        private readonly ScimProviderTestHost _host;
        private readonly string _id;
        private readonly Dictionary<int, TimeSpan> _jumps = [];
        private readonly ScimProviderTestPolicy _policy;
        private int _asked;
        private int _jumped;

        private Fixture(
            ScimProviderTestHost host,
            ScimProviderTestPolicy policy,
            ScimJumpClock clock,
            Hooks hooks,
            string id,
            ScimDatabaseFailure failure,
            CommitFailure commit
        )
        {
            _host = host;
            Failure = failure;
            Commit = commit;
            _policy = policy;
            Clock = clock;
            _hooks = hooks;
            _id = id;
        }

        internal int Asked => Volatile.Read(ref _asked);

        internal ScimJumpClock Clock { get; }

        internal CommitFailure Commit { get; }

        internal ScimDatabaseFailure Failure { get; }

        internal ScimProviderTestHost Host => _host;

        internal int Jumps => Volatile.Read(ref _jumped);

        public ValueTask DisposeAsync() => _host.DisposeAsync();

        internal void JumpWhileTheBodyIsReceived(
            TimeSpan by
        ) => _hooks.OnBody = () => Jump(by);

        internal void JumpWhileAdmissionIsEntered(
            TimeSpan by
        ) => _hooks.OnAdmission = () => Jump(by);

        internal void JumpBeforeValidation(
            TimeSpan by
        ) => _hooks.OnDuplicateCheck = () => Jump(by);

        internal Task StallSubjectResolution()
        {
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _hooks.OnSubject = async cancellationToken =>
            {
                asked.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            };

            return asked.Task;
        }

        internal void JumpAtSubjectResolution(
            TimeSpan by
        ) => _hooks.OnSubject = _ =>
        {
            _hooks.OnSubject = null;
            Clock.Jump(by);
            return Task.CompletedTask;
        };

        internal Task StallAuthorization()
        {
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _policy.BeforeResolve = async (_, cancellationToken) =>
            {
                asked.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            };

            return asked.Task;
        }

        internal void WithdrawAccessAt(
            int ordinal
        ) => _policy.BeforeResolve = (operation, _) =>
        {
            if (Interlocked.Increment(ref _asked) == ordinal)
            {
                _policy.DeniedOperations.Add(operation);
            }

            return Task.CompletedTask;
        };

        internal void RestoreAccess()
        {
            _policy.BeforeResolve = null;
            _policy.DeniedOperations.Clear();
        }

        private void Jump(
            TimeSpan by
        )
        {
            Interlocked.Increment(ref _jumped);
            Clock.Jump(by);
        }

        internal void JumpAtAuthorization(
            int ordinal,
            TimeSpan by
        )
        {
            _jumps[ordinal] = by;
            _policy.BeforeResolve = (_, _) =>
            {
                if (_jumps.TryGetValue(Interlocked.Increment(ref _asked), out var jump))
                {
                    Clock.Jump(jump);
                }

                return Task.CompletedTask;
            };
        }

        internal async Task<(string Users, int Journal)> StateAsync(
            CancellationToken cancellationToken
        )
        {
            var arranged = _policy.BeforeResolve;
            _policy.BeforeResolve = null;
            var users = await _host.ReadAsync(HttpMethod.Get, "/Users", HttpStatusCode.OK, cancellationToken);
            var journal = await _host.CountAsync<ScimJournalEntry>(cancellationToken);
            _policy.BeforeResolve = arranged;

            return (users
                .GetProperty("Resources")
                .GetRawText(), journal);
        }

        internal static async Task<Fixture> StartAsync(
            CancellationToken cancellationToken,
            ScimOperationBudgetOptions? budgets = null
        )
        {
            var clock = new ScimJumpClock();
            var hooks = new Hooks();
            var failure = new ScimDatabaseFailure();
            var commit = new CommitFailure();
            var policy = new ScimProviderTestPolicy
            {
                Interceptors = [failure, commit],
                Capabilities = new ScimServiceCapabilities(
                    [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer token.")]) { Me = true },
                ConfigureServices = services =>
                {
                    services.AddSingleton<TimeProvider>(clock);
                    services.AddSingleton(ScimDatabaseFailure.RequestMarker());
                    services.AddSingleton(budgets ?? new ScimOperationBudgetOptions());
                    services.AddSingleton<IScimMeResolver>(new SubjectProbe(hooks));
                    services.AddSingleton<IStartupFilter>(new BodyProbe(hooks));
                    services.AddSingleton<IScimClientAgreementAuthority>(new DuplicateProbe(hooks));
                    services.AddSingleton<IScimAdmissionCoordinator>(
                        new AdmissionProbe(
                            hooks,
                            new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System)));
                },
            };

            var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
            var id = Assert.IsType<string>(
                (await host.CreateUserAsync("existing", cancellationToken))
                .GetProperty("id")
                .GetString(),
                exactMatch: false);

            hooks.SubjectId = id;

            return new Fixture(
                host,
                policy,
                clock,
                hooks,
                id,
                failure,
                commit);
        }

        internal async Task<(int Status, string Body)> SendAsync(
            string entry,
            CancellationToken cancellationToken
        )
        {
            var parts = entry.Split(' ');
            var path = parts[1]
                .Replace("{id}", _id, StringComparison.Ordinal);

            var json = entry switch
            {
                "POST /Users" or "PUT /Users/{id}" or "PUT /Me" =>
                    $$"""{"schemas":["{{UserSchema}}"],"userName":"changed"}""",
                "PATCH /Users/{id}" or "PATCH /Me" => $$"""{"schemas":["{{PatchSchema}}"],"Operations":["""
                    + $$"""{"op":"replace","path":"userName","value":"changed"}]}""",
                "POST /Users/.search" => $$"""{"schemas":["{{SearchSchema}}"],"filter":"userName pr"}""",
                "POST /Bulk" => $$$"""{"schemas":["{{{BulkSchema}}}"],"Operations":["""
                    + $$$"""{"method":"POST","path":"/Users","bulkId":"a","data":{"schemas":"""
                    + $$$"""["{{{UserSchema}}}"],"userName":"changed"}}]}""",
                _ => null,
            };

            using var response = await _host.SendAsync(new HttpMethod(parts[0]), path, cancellationToken, json);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (entry != "POST /Bulk"
                || response.StatusCode != HttpStatusCode.OK)
            {
                return ((int)response.StatusCode, body);
            }

            using var bulk = JsonDocument.Parse(body);
            var operation = bulk
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray()
                .Single();

            return (int.Parse(
                Assert.IsType<string>(
                    operation
                        .GetProperty("status")
                        .GetString(),
                    exactMatch: false),
                CultureInfo.InvariantCulture), operation.TryGetProperty("response", out var result)
                ? result.GetRawText()
                : "");
        }
    }

    private sealed class BodyProbe : IStartupFilter
    {
        private readonly Hooks _hooks;

        internal BodyProbe(
            Hooks hooks
        )
        {
            _hooks = hooks;
        }

        public Action<IApplicationBuilder> Configure(
            Action<IApplicationBuilder> next
        ) => app =>
        {
            app.Use((http, following) =>
            {
                http.Request.Body = new ProbedBody(http.Request.Body, _hooks);
                return following(http);
            });

            next(app);
        };
    }

    private sealed class ProbedBody : Stream
    {
        private readonly Hooks _hooks;
        private readonly Stream _inner;
        private bool _reported;

        internal ProbedBody(
            Stream inner,
            Hooks hooks
        )
        {
            _inner = inner;
            _hooks = hooks;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(
            byte[] buffer,
            int offset,
            int count
        ) => throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            if (!_reported)
            {
                _reported = true;
                _hooks.OnBody?.Invoke();
            }

            return _inner.ReadAsync(buffer, cancellationToken);
        }

        public override long Seek(
            long offset,
            SeekOrigin origin
        ) => throw new NotSupportedException();

        public override void SetLength(
            long value
        ) => throw new NotSupportedException();

        public override void Write(
            byte[] buffer,
            int offset,
            int count
        ) => throw new NotSupportedException();
    }

    private sealed class DuplicateProbe : IScimClientAgreementAuthority
    {
        private readonly Hooks _hooks;

        internal DuplicateProbe(
            Hooks hooks
        )
        {
            _hooks = hooks;
        }

        public string? IdentifyClient(
            ClaimsPrincipal caller,
            string tenantId,
            string sourceId
        )
        {
            _hooks.OnDuplicateCheck?.Invoke();
            return null;
        }

        public void RecordUse(
            ScimDuplicateAgreement agreement,
            int removedMembers
        ) { }

        public void RecordUse(
            ScimMemberAgreement agreement,
            int mappedMembers
        ) { }
    }

    private sealed class AdmissionProbe : IScimAdmissionCoordinator
    {
        private readonly Hooks _hooks;
        private readonly IScimAdmissionCoordinator _inner;

        internal AdmissionProbe(
            Hooks hooks,
            IScimAdmissionCoordinator inner
        )
        {
            _hooks = hooks;
            _inner = inner;
        }

        public ValueTask<IScimAdmissionLease> EnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        )
        {
            _hooks.OnAdmission?.Invoke();
            return _inner.EnterAsync(use, cancellationToken);
        }

        public ValueTask<IScimAdmissionLease?> TryEnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        )
        {
            _hooks.OnAdmission?.Invoke();
            return _inner.TryEnterAsync(use, cancellationToken);
        }
    }
}
