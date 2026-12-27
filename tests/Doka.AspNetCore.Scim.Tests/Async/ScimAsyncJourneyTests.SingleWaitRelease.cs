using Doka.Scim.Protocol.Async;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string WaitProtectedUser =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"wait-protected"}""";

    private static readonly string[] s_releaseChanges =
        ["actor", "tenant", "source", "denied", "revision", "feed-revision", "issuer", "audience", "type", "expired"];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> ReleaseChanges { get; } = new(s_releaseChanges);

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> ReleaseChangesAndUnchanged { get; } = new(s_releaseChanges.Append("unchanged"));

    [Theory]
    [MemberData(nameof(ReleaseChangesAndUnchanged))]
    public async Task PostUser_WaitedResult_OpensTheStoredCompletionBeforeReleasingIt(
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var authority = await RestartWithReleaseChangeAsync(change, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(WaitProtectedUser)
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        // Assert
        Assert.True(authority.Opened);
    }

    [Theory]
    [MemberData(nameof(ReleaseChanges))]
    public async Task PostUser_WaitedResultWhoseAuthorizationChangedAfterOpening_Returns404WithoutTheUser(
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithReleaseChangeAsync(change, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(WaitProtectedUser)
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain(
            "wait-protected",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        Assert.Null(response.Headers.ETag);
        Assert.Null(response.Headers.Location);
        Assert.Null(response.Content.Headers.ContentLocation);
        Assert.False(response.Headers.Contains("Set-Txn"));
    }

    [Fact]
    public async Task PostUser_WaitedResultWithUnchangedAuthorization_Returns201WithTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithReleaseChangeAsync("unchanged", cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(WaitProtectedUser)
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Contains(
            "wait-protected",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        Assert.NotNull(response.Headers.ETag);
    }

    [Theory]
    [MemberData(nameof(ReleaseChangesAndUnchanged))]
    public async Task PostUser_WaitedResultWithAnyRelease_CommitsAndJournalsTheUserOnce(
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithReleaseChangeAsync(change, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(WaitProtectedUser)
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            1,
            await db
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            1,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    /// <summary>
    /// Restarts with an authority and a data protector that apply the given change once the stored completion has been
    /// opened for release; "expired" moves the clock past the retention period instead.
    /// </summary>
    private async Task<SingleWaitAuthority> RestartWithReleaseChangeAsync(
        string change,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        var authority = new SingleWaitAuthority(_authority, change);
        var clock = new ResultReleaseClock();
        await StartAsync(
            new AsyncHostOptions
            {
                Clock = clock,
                Configure = builder =>
                {
                    builder.Services.AddSingleton<IScimAsyncAuthority>(authority);
                    builder.Services.AddSingleton<IDataProtectionProvider>(
                        new SingleWaitProtector(
                            _keys.CreateProtector("wait-release-test"),
                            false,
                            () =>
                            {
                                authority.Opened = true;
                                if (change == "expired")
                                {
                                    clock.Expire();
                                }
                            }));
                },
            },
            cancellationToken);

        _authority.CanRun = true;

        return authority;
    }

    private sealed class ResultReleaseClock : TimeProvider
    {
        private long _offsetTicks;
        private long _readings;

        internal void Expire() => Interlocked.Exchange(
            ref _offsetTicks,
            TimeSpan.FromDays(7)
                .Ticks);

        // WHY: The worker looks again one tick after an attempt without a result. On a clock that stands still, that
        // attempt would never be due.
        public override DateTimeOffset GetUtcNow() => s_resultClockStart.AddTicks(
            Interlocked.Read(ref _offsetTicks) + Interlocked.Increment(ref _readings));
    }

    private sealed class SingleWaitAuthority : IScimAsyncAuthority
    {
        private readonly string _change;
        private readonly Authority _inner;

        internal volatile bool Opened;

        public SingleWaitAuthority(
            Authority inner,
            string change
        )
        {
            _inner = inner;
            _change = change;
        }

        public async Task<ScimProvisioningScope?> IdentifyAsync(
            ClaimsPrincipal caller,
            CancellationToken cancellationToken
        )
        {
            var actual = await _inner.IdentifyAsync(caller, cancellationToken);
            if (actual is null
                || !Opened)
            {
                return actual;
            }

            return _change switch
            {
                "tenant" => new ScimProvisioningScope("another", actual.SourceId, actual.ActorId),
                "source" => new ScimProvisioningScope(actual.TenantId, "another", actual.ActorId),
                "actor" => new ScimProvisioningScope(actual.TenantId, actual.SourceId, "another"),
                _ => actual,
            };
        }

        public Task<ClaimsPrincipal?> RestoreAsync(
            ScimProvisioningScope original,
            CancellationToken cancellationToken
        ) => _inner.RestoreAsync(original, cancellationToken);

        public async Task<ScimAsyncGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string resourceType,
            string method,
            string? resourceId,
            bool historicalResult,
            CancellationToken cancellationToken
        )
        {
            var grant = await _inner.ResolveAsync(
                caller,
                resourceType,
                method,
                resourceId,
                historicalResult,
                cancellationToken);

            if (!Opened
                || !historicalResult
                || grant is null)
            {
                return grant;
            }

            return _change switch
            {
                "denied" => null,
                "issuer" => grant with { Issuer = "https://changed.example" },
                "audience" => grant with { Audience = "https://changed.example" },
                "revision" => grant with { DisclosureRevision = "changed" },
                "feed-revision" => grant with
                {
                    CompletionFeed = Assert.IsType<ScimSetFeed>(grant.CompletionFeed, exactMatch: false) with
                    {
                        DisclosureRevision = "changed",
                    },
                },
                "type" => grant with { ResourceType = ScimIdentityResourceTypes.Group },
                _ => grant,
            };
        }
    }

    private sealed class SingleWaitProtector : IDataProtector
    {
        private readonly IDataProtector _inner;
        private readonly Action _opened;
        private readonly bool _result;

        public SingleWaitProtector(
            IDataProtector inner,
            bool result,
            Action opened
        )
        {
            _inner = inner;
            _result = result;
            _opened = opened;
        }

        public IDataProtector CreateProtector(
            string purpose
        ) => new SingleWaitProtector(_inner.CreateProtector(purpose), purpose == "result", _opened);

        public byte[] Protect(
            byte[] plaintext
        ) => _inner.Protect(plaintext);

        public byte[] Unprotect(
            byte[] protectedData
        )
        {
            var plain = _inner.Unprotect(protectedData);
            if (_result)
            {
                _opened();
            }

            return plain;
        }
    }
}
