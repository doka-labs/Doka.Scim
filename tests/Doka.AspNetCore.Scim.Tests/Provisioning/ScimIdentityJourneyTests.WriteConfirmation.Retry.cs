namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private async Task SetWriteConfirmationAsync(
        object proof,
        CancellationToken cancellationToken
    )
    {
        await using var inspect = _connection.CreateCommand();
        inspect.CommandText = "UPDATE MyApp_ScimJournalEntries SET WriteConfirmation = $proof WHERE Revision = 2";
        inspect.Parameters.AddWithValue("$proof", proof);
        RequireOutcome(1, await inspect.ExecuteNonQueryAsync(cancellationToken));
    }

    // WHY: Date preconditions are judged against the host clock, so these retries run on a host whose clock is fixed
    // and the stored modification times are set relative to it.
    public sealed class WriteConfirmationRetryTests
    {
        private static readonly DateTimeOffset s_now = new(
            2026,
            1,
            2,
            3,
            4,
            5,
            TimeSpan.Zero);

        private static readonly (bool ByDate, bool Replace)[] s_confirmedRetryConditions =
        [
            (false, false),
            (true, false),
            (false, true),
        ];

        private static readonly string[] s_logicalIdentityChanges =
        [
            "operation",
            "incarnation",
            "authorization",
            "none",
        ];

        internal static DateTimeOffset Now => s_now;

        // WHY: The theory rows keep their explicit projection instead of a spread.
        // ReSharper disable once UseCollectionExpression
        public static TheoryData<bool, bool, string> ConfirmedRetryIdentityChanges => new(
            s_confirmedRetryConditions.SelectMany(condition
                => s_logicalIdentityChanges.Select(change => (condition.ByDate, condition.Replace, change))));

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task Retry_IdenticalConditionalRequest_ReturnsTheCommittedResult(
            bool byDate,
            bool replace
        )
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await StartRetryHostAsync();
            var write = await ConfirmedUserWrite.CommitAsync(host, byDate, replace, cancellationToken);

            // Act
            using var retry = await write.SubmitAsync(write.Body, cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
            Assert.Equal(write.CommittedBody, await retry.Content.ReadAsStringAsync(cancellationToken));
            Assert.True(!replace || retry.Headers.ETag is null);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task Retry_RawBodyDiffersFromTheCommit_ReturnsPreconditionFailed(
            bool byDate,
            bool replace
        )
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await StartRetryHostAsync();
            var write = await ConfirmedUserWrite.CommitAsync(host, byDate, replace, cancellationToken);

            // Act
            using var rawState = await write.SubmitAsync(write.Body + " ", cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.PreconditionFailed, rawState.StatusCode);
        }

        // WHY: The other actor can neither read nor write displayName, so the field does not exist for it: its
        // PATCH path is invalid, and its PUT drops the field and then fails the precondition of the committed write.
        [Theory]
        [InlineData(false, false, HttpStatusCode.BadRequest)]
        [InlineData(true, false, HttpStatusCode.BadRequest)]
        [InlineData(false, true, HttpStatusCode.PreconditionFailed)]
        public async Task Retry_OtherActor_IsRefused(
            bool byDate,
            bool replace,
            HttpStatusCode expected
        )
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await StartRetryHostAsync();
            var write = await ConfirmedUserWrite.CommitAsync(host, byDate, replace, cancellationToken);

            // Act
            using var otherActor = await write.SubmitAsync(write.Body, "restricted", null, cancellationToken);

            // Assert
            Assert.Equal(expected, otherActor.StatusCode);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task Retry_IfNoneMatchTheCommittedVersion_ReturnsPreconditionFailed(
            bool byDate,
            bool replace
        )
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await StartRetryHostAsync();
            var write = await ConfirmedUserWrite.CommitAsync(host, byDate, replace, cancellationToken);

            // Act
            using var none = await write.SubmitAsync(write.Body, "source-a", write.CommittedTag, cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.PreconditionFailed, none.StatusCode);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task Retry_StrictHost_ReturnsPreconditionFailed(
            bool byDate,
            bool replace
        )
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await StartRetryHostAsync();
            var write = await ConfirmedUserWrite.CommitAsync(host, byDate, replace, cancellationToken);
            write.Host.Strict = true;

            // Act
            using var strict = await write.SubmitAsync(write.Body, cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.PreconditionFailed, strict.StatusCode);
        }

        [Theory]
        [MemberData(nameof(ConfirmedRetryIdentityChanges))]
        public async Task Retry_ChangedLogicalWriteIdentity_ReturnsPreconditionFailed(
            bool byDate,
            bool replace,
            string change
        )
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await StartRetryHostAsync();
            var write = await ConfirmedUserWrite.CommitAsync(host, byDate, replace, cancellationToken);
            write.Host.LogicalWrite = change switch
            {
                "operation" => write.Logical with { OperationId = "other" },
                "incarnation" => write.Logical with { ClientIncarnation = "renewed" },
                "authorization" => write.Logical with { AuthorizationRevision = "new-grant" },
                _ => null,
            };

            // Act
            using var rejected = await write.SubmitAsync(write.Body, cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.PreconditionFailed, rejected.StatusCode);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task ConditionalWrite_LogicalWriteIdentity_StoresOneSealedProofWithoutTheOperation(
            bool byDate,
            bool replace
        )
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await StartRetryHostAsync();
            var write = await ConfirmedUserWrite.PrepareAsync(host, byDate, replace, cancellationToken);

            // Act
            using var first = await write.SubmitAsync(write.Body, cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            await using var scope = host.App.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<HostContext>();
            Assert.Equal(
                2,
                await context
                    .Set<ScimJournalEntry>()
                    .CountAsync(cancellationToken));

            Assert.DoesNotContain(
                "host-operation",
                Assert.IsType<string>(await host.ReadWriteConfirmationAsync(cancellationToken)),
                StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task Retry_StoredProofCleared_ReturnsPreconditionFailed(
            bool byDate,
            bool replace
        )
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await StartRetryHostAsync();
            var write = await ConfirmedUserWrite.CommitAsync(host, byDate, replace, cancellationToken);
            await host.SetWriteConfirmationAsync(DBNull.Value, cancellationToken);

            // Act
            using var expired = await write.SubmitAsync(write.Body, cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.PreconditionFailed, expired.StatusCode);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task Retry_StoredProofDamaged_ReturnsServiceUnavailable(
            bool byDate,
            bool replace
        )
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await StartRetryHostAsync();
            var write = await ConfirmedUserWrite.CommitAsync(host, byDate, replace, cancellationToken);
            await host.SetWriteConfirmationAsync("damaged", cancellationToken);

            // Act
            using var damaged = await write.SubmitAsync(write.Body, cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.ServiceUnavailable, damaged.StatusCode);
        }

        [Fact]
        public async Task RetryPut_JournalEntryPurged_ReturnsPreconditionFailed()
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await StartRetryHostAsync();
            var write = await ConfirmedUserWrite.CommitAsync(host, false, true, cancellationToken);
            await using var inspect = host._connection.CreateCommand();
            inspect.CommandText = "DELETE FROM MyApp_ScimJournalEntries WHERE Revision = 2";
            RequireOutcome(1, await inspect.ExecuteNonQueryAsync(cancellationToken));

            // Act
            using var purged = await write.SubmitAsync(write.Body, cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.PreconditionFailed, purged.StatusCode);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task Retry_AfterALaterChange_ReturnsPreconditionFailed(
            bool byDate,
            bool replace
        )
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await StartRetryHostAsync();
            var write = await ConfirmedUserWrite.CommitAsync(host, byDate, replace, cancellationToken);
            using var later = await host.SendAsync(
                HttpMethod.Patch,
                write.Uri,
                "source-a",
                ConfirmedUserWrite.FirstPatch.Replace("First", "Later", StringComparison.Ordinal),
                cancellationToken);

            RequireOutcome(HttpStatusCode.OK, later.StatusCode);

            // Act
            using var stale = await write.SubmitAsync(write.Body, cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        }

        private static async Task<ScimIdentityJourneyTests> StartRetryHostAsync()
        {
            var host = new ScimIdentityJourneyTests { _clock = new RetryClock() };
            try
            {
                await host.InitializeAsync();
            }
            catch
            {
                await host.DisposeAsync();
                throw;
            }

            return host;
        }

        private sealed class RetryClock : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => s_now;
        }
    }

    // WHY: The write is committed under a logical write identity and a precondition, so a later request with the same
    // body and precondition is a retry whose confirmation depends on the stored proof and the current authority.
    private sealed class ConfirmedUserWrite
    {
        internal const string FirstPatch =
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"displayName","value":"First"}]}""";

        private const string FirstPut = """{"schemas":"""
            + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"conditional","displayName":"First"}""";

        private readonly bool _byDate;
        private readonly DateTimeOffset _earlier;

        private readonly ScimIdentityJourneyTests _journey;
        private readonly string _oldTag;
        private readonly bool _replace;

        private ConfirmedUserWrite(
            ScimIdentityJourneyTests journey,
            bool byDate,
            bool replace,
            DateTimeOffset earlier,
            string uri,
            string oldTag
        )
        {
            _journey = journey;
            _byDate = byDate;
            _replace = replace;
            _earlier = earlier;
            _oldTag = oldTag;
            Uri = uri;
            Host = journey.App.Services.GetRequiredService<Access>();
            Body = replace
                ? FirstPut
                : FirstPatch;
        }

        internal Access Host { get; }
        internal ScimLogicalWriteIdentity Logical { get; } = new("host-operation", "incarnation", "access-1");
        internal string Uri { get; }
        internal string Body { get; }
        internal string CommittedBody { get; private set; } = "";
        internal string CommittedTag { get; private set; } = "";

        internal static async Task<ConfirmedUserWrite> CommitAsync(
            ScimIdentityJourneyTests journey,
            bool byDate,
            bool replace,
            CancellationToken cancellationToken
        )
        {
            var write = await PrepareAsync(journey, byDate, replace, cancellationToken);
            using var first = await write.SubmitAsync(write.Body, cancellationToken);
            RequireOutcome(HttpStatusCode.OK, first.StatusCode);
            await write.RecordCommitAsync(first, cancellationToken);

            return write;
        }

        /// <summary>Creates the user, reads its validator and binds the logical write identity of the host.</summary>
        internal static async Task<ConfirmedUserWrite> PrepareAsync(
            ScimIdentityJourneyTests journey,
            bool byDate,
            bool replace,
            CancellationToken cancellationToken
        )
        {
            var host = journey.App.Services.GetRequiredService<Access>();
            var earlier = WriteConfirmationRetryTests.Now.AddMinutes(-3);
            host.Modified = (resource, _) => earlier.AddMinutes(resource.Revision - 1);
            using var created = await journey.SendAsync(
                HttpMethod.Post,
                "Users",
                "source-a",
                """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"conditional"}""",
                cancellationToken);

            using var original = await ReadAsync(created, cancellationToken);
            var uri = "Users/"
                + original
                    .RootElement
                    .GetProperty("id")
                    .GetString();

            using var read = await journey.SendAsync(HttpMethod.Get, uri, "source-a", cancellationToken);
            var write = new ConfirmedUserWrite(
                journey,
                byDate,
                replace,
                earlier,
                uri,
                Assert
                    .IsType<EntityTagHeaderValue>(read.Headers.ETag, exactMatch: false)
                    .ToString());

            host.LogicalWrite = write.Logical;

            return write;
        }

        private async Task RecordCommitAsync(
            HttpResponseMessage first,
            CancellationToken cancellationToken
        )
        {
            CommittedBody = await first.Content.ReadAsStringAsync(cancellationToken);
            using var committed = JsonDocument.Parse(CommittedBody);
            CommittedTag = Assert.IsType<string>(
                committed
                    .RootElement
                    .GetProperty("meta")
                    .GetProperty("version")
                    .GetString(),
                exactMatch: false);
        }

        internal Task<HttpResponseMessage> SubmitAsync(
            string input,
            CancellationToken cancellationToken
        ) => SubmitAsync(input, "source-a", null, cancellationToken);

        internal async Task<HttpResponseMessage> SubmitAsync(
            string input,
            string actor,
            string? onlyNone,
            CancellationToken cancellationToken
        )
        {
            using var request = new HttpRequestMessage(
                _replace
                    ? HttpMethod.Put
                    : HttpMethod.Patch,
                new Uri(Uri, UriKind.Relative));

            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", actor);
            request.Headers.Accept.ParseAdd("application/json");
            if (onlyNone is not null)
            {
                request.Headers.IfNoneMatch.ParseAdd(onlyNone);
            }
            else if (_byDate)
            {
                request.Headers.IfUnmodifiedSince = _earlier;
            }
            else
            {
                request.Headers.IfMatch.ParseAdd(_oldTag);
            }

            request.Content = new StringContent(input, Encoding.UTF8, "application/scim+json");

            return await _journey.Client.SendAsync(request, cancellationToken);
        }
    }
}
