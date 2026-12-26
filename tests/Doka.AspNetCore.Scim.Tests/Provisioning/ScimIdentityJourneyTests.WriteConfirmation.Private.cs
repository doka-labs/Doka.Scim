namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    // WHY: A retry is only meaningful after the original write, so the commit and its retry form one Act.
    [Fact]
    public async Task PatchPrivateRetry_SameValueWithAnIndependentHostKey_IsConfirmed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await PrivateMaterialBadge.CreateAsync(this, true, cancellationToken);

        // Act
        using var first = await badge.PatchAsync("fixture-replacement", cancellationToken);
        using var confirmation = await badge.PatchAsync("fixture-replacement", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
    }

    [Fact]
    public async Task PatchPrivateRetry_SameValueWithoutAnIndependentHostKey_Returns412()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await PrivateMaterialBadge.CreateAsync(this, false, cancellationToken);

        // Act
        using var first = await badge.PatchAsync("fixture-replacement", cancellationToken);
        using var confirmation = await badge.PatchAsync("fixture-replacement", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, confirmation.StatusCode);
    }

    // WHY: A retry is only meaningful after the original write, so the commit and its retry form one Act.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PatchPrivateRetry_DifferentValue_ReturnsPreconditionFailed(
        bool qualified
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await PrivateMaterialBadge.CreateAsync(this, qualified, cancellationToken);

        // Act
        using var first = await badge.PatchAsync("fixture-replacement", cancellationToken);
        using var changed = await badge.PatchAsync("fixture-alternative", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, changed.StatusCode);
    }

    [Fact]
    public async Task PatchPrivateValue_HostKeyConfigured_StoresASealWithoutThePlaintext()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await PrivateMaterialBadge.CreateAsync(this, true, cancellationToken);

        // Act
        using var first = await badge.PatchAsync("fixture-replacement", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.DoesNotContain(
            "fixture",
            Assert.IsType<string>(await ReadWriteConfirmationAsync(cancellationToken)),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task PatchPrivateValue_WithoutHostKey_StoresNoConfirmation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await PrivateMaterialBadge.CreateAsync(this, false, cancellationToken);

        // Act
        using var first = await badge.PatchAsync("fixture-replacement", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(DBNull.Value, await ReadWriteConfirmationAsync(cancellationToken));
    }

    // WHY: A retry is only meaningful after the original write, so the commit, the key change and the retry form one
    // Act.
    [Fact]
    public async Task PatchPrivateRetry_OtherHostKey_ReturnsPreconditionFailed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await PrivateMaterialBadge.CreateAsync(this, true, cancellationToken);
        var otherKey = RandomNumberGenerator.GetBytes(32);

        // Act
        using var first = await badge.PatchAsync("fixture-replacement", cancellationToken);
        badge.Host.ProtectWrite = digest => HMACSHA256.HashData(otherKey, digest.Span);
        using var wrongKey = await badge.PatchAsync("fixture-replacement", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, wrongKey.StatusCode);
    }

    // WHY: A retry is only meaningful after the original write, so the commit, the key changes and the retry form
    // one Act.
    [Fact]
    public async Task PatchPrivateRetry_OriginalHostKeyRestored_ConfirmsTheWriteAgain()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await PrivateMaterialBadge.CreateAsync(this, true, cancellationToken);
        var prior = badge.Host.ProtectWrite;
        var otherKey = RandomNumberGenerator.GetBytes(32);

        // Act
        using var first = await badge.PatchAsync("fixture-replacement", cancellationToken);
        badge.Host.ProtectWrite = digest => HMACSHA256.HashData(otherKey, digest.Span);
        using var wrongKey = await badge.PatchAsync("fixture-replacement", cancellationToken);
        badge.Host.ProtectWrite = prior;
        using var restored = await badge.PatchAsync("fixture-replacement", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, wrongKey.StatusCode);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.True(badge.ProtectedDigests >= 2);
    }

    private async Task<object?> ReadWriteConfirmationAsync(
        CancellationToken cancellationToken
    )
    {
        await using var connection = await Database.OpenAsync(cancellationToken);
        await using var inspect = connection.CreateCommand();
        inspect.CommandText = "SELECT WriteConfirmation FROM MyApp_ScimJournalEntries WHERE Revision = 2";

        return await inspect.ExecuteScalarAsync(cancellationToken);
    }

    // WHY: The badge carries a protected value, so a confirmed retry of a change to it depends on the host sealing the
    // write with a key of its own.
    private sealed class PrivateMaterialBadge
    {
        private readonly ScimIdentityJourneyTests _journey;
        private readonly EntityTagHeaderValue _readVersion;
        private readonly string _target;
        private int _protectedDigests;

        private PrivateMaterialBadge(
            ScimIdentityJourneyTests journey,
            string target,
            EntityTagHeaderValue readVersion
        )
        {
            _journey = journey;
            _target = target;
            _readVersion = readVersion;
            Host = journey.App.Services.GetRequiredService<Access>();
        }

        internal Access Host { get; }
        internal int ProtectedDigests => Volatile.Read(ref _protectedDigests);

        internal static async Task<PrivateMaterialBadge> CreateAsync(
            ScimIdentityJourneyTests journey,
            bool qualified,
            CancellationToken cancellationToken
        )
        {
            using var created = await journey.SendAsync(
                HttpMethod.Post,
                BadgeCollection,
                ConfirmationActor,
                """{"schemas":["urn:example:badge"],"material":[{"pin":"fixture-initial"}]}""",
                cancellationToken);

            using var document = await ReadAsync(created, cancellationToken);
            var target = BadgeCollection
                + "/"
                + document
                    .RootElement
                    .GetProperty("id")
                    .GetString();

            using var read = await journey.SendAsync(HttpMethod.Get, target, ConfirmationActor, cancellationToken);
            var tag = read.Headers.ETag ?? throw new InvalidOperationException("The read returned no entity tag.");
            var badge = new PrivateMaterialBadge(journey, target, tag)
            {
                Host =
                {
                    LogicalWrite = new ScimLogicalWriteIdentity("protected-change", "caller", "grant"),
                },
            };

            if (qualified)
            {
                var key = RandomNumberGenerator.GetBytes(32);
                badge.Host.ProtectWrite = digest =>
                {
                    RequireOutcome(32, digest.Length);
                    Interlocked.Increment(ref badge._protectedDigests);

                    return HMACSHA256.HashData(key, digest.Span);
                };
            }

            return badge;
        }

        internal async Task<HttpResponseMessage> PatchAsync(
            string next,
            CancellationToken cancellationToken
        )
        {
            using var request = new HttpRequestMessage(HttpMethod.Patch, new Uri(_target, UriKind.Relative));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ConfirmationActor);
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.IfMatch.Add(_readVersion);
            request.Content = new StringContent(
                $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                + $$"""{"op":"replace","path":"material","value":[{"pin":"{{next}}"}]}]}""",
                Encoding.UTF8,
                "application/scim+json");

            return await _journey.Client.SendAsync(request, cancellationToken);
        }
    }
}
