using Doka.AspNetCore.Scim.Search;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchCursorTests
{
    private const int BoundTokenLimit = 1000;

    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "actor");

    public static TheoryData<bool, int> BoundPositions => new()
    {
        { false, 40 },
        { false, 5000 },
        { true, 40 },
    };

    /// <summary>Gets each bound position with the number of positions the store keeps for it.</summary>
    public static TheoryData<bool, int, int> StoredPositions => new()
    {
        { false, 40, 0 },
        { false, 5000, 1 },
        { true, 40, 1 },
    };

    /// <summary>
    /// Gets each bound position with the error an expired read reports after the store dropped its rows.
    /// </summary>
    public static TheoryData<bool, int, string> CleanedUpPositions => new()
    {
        { false, 40, "expiredCursor" },
        { false, 5000, "invalidCursor" },
        { true, 40, "invalidCursor" },
    };

    [Theory]
    [MemberData(nameof(StoredPositions))]
    public async Task IssueAsync_BoundedTokenLimit_StaysWithinLimitAndStoresOnlyReferencedPositions(
        bool referenceOnly,
        int length,
        int stored
    )
    {
        // Arrange
        var store = new Store();
        var cursors = new ScimSearchCursors(new EphemeralDataProtectionProvider(), store, new Clock());
        var position = new ScimSearchPosition(new string('P', length), "1");

        // Act
        var token = await cursors.IssueAsync(
            s_scope,
            "binding",
            "revision",
            position,
            true,
            TimeSpan.FromMinutes(15),
            BoundTokenLimit,
            referenceOnly,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(token.Length <= BoundTokenLimit);
        Assert.Equal(stored, store.Rows.Count(entry => !entry.Key.StartsWith("key-proof:", StringComparison.Ordinal)));

        Assert.DoesNotContain(new string('P', 20), token, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(BoundPositions))]
    public async Task ReadAsync_RepeatedReadsWithTheOriginalBinding_ReturnTheSameBackwardPosition(
        bool referenceOnly,
        int length
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursor = await IssueBoundCursorAsync(referenceOnly, length, cancellationToken);
        var first = await cursor.Cursors.ReadAsync(
            s_scope,
            "binding",
            "revision",
            cursor.Token,
            null,
            cancellationToken);

        // Act
        var second = await cursor.Cursors.ReadAsync(
            s_scope,
            "binding",
            "revision",
            cursor.Token,
            null,
            cancellationToken);

        // Assert
        Assert.Equal(cursor.Position, first.Position);
        Assert.True(first.Backward);
        Assert.Equal(cursor.Position, second.Position);
        Assert.True(second.Backward);
    }

    [Theory]
    [MemberData(nameof(BoundPositions))]
    public async Task ReadAsync_DifferentBinding_RejectsTheCursorAsInvalid(
        bool referenceOnly,
        int length
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursor = await IssueBoundCursorAsync(referenceOnly, length, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () => await cursor.Cursors.ReadAsync(
            s_scope,
            "other",
            "revision",
            cursor.Token,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            "invalidCursor",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [MemberData(nameof(BoundPositions))]
    public async Task ReadAsync_ChangedRevision_RejectsTheCursorAsInvalid(
        bool referenceOnly,
        int length
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursor = await IssueBoundCursorAsync(referenceOnly, length, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () => await cursor.Cursors.ReadAsync(
            s_scope,
            "binding",
            "changed",
            cursor.Token,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            "invalidCursor",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [MemberData(nameof(BoundPositions))]
    public async Task ReadAsync_AcceptedRevisionExtension_ReturnsTheOriginalPosition(
        bool referenceOnly,
        int length
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursor = await IssueBoundCursorAsync(referenceOnly, length, cancellationToken);

        // Act
        var result = await cursor.Cursors.ReadAsync(
            s_scope,
            "binding",
            "extension",
            cursor.Token,
            old => old == "revision",
            cancellationToken);

        // Assert
        Assert.Equal(cursor.Position, result.Position);
    }

    [Theory]
    [MemberData(nameof(BoundPositions))]
    public async Task ReadAsync_TamperedToken_RejectsTheCursorAsInvalid(
        bool referenceOnly,
        int length
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursor = await IssueBoundCursorAsync(referenceOnly, length, cancellationToken);
        var altered = AlterCharacter(cursor.Token, cursor.Token.Length / 2);

        // Act
        var error = await Record.ExceptionAsync(async () => await cursor.Cursors.ReadAsync(
            s_scope,
            "binding",
            "revision",
            altered,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            "invalidCursor",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [MemberData(nameof(BoundPositions))]
    public async Task ReadAsync_ExpiredCursorWithAcceptedRevisionExtension_ReportsTheOriginalExpiry(
        bool referenceOnly,
        int length
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursor = await IssueBoundCursorAsync(referenceOnly, length, cancellationToken);
        cursor.Clock.Now += TimeSpan.FromMinutes(15);

        // Act
        var error = await Record.ExceptionAsync(async () => await cursor.Cursors.ReadAsync(
            s_scope,
            "binding",
            "extension",
            cursor.Token,
            old => old == "revision",
            cancellationToken));

        // Assert
        Assert.Equal(
            "expiredCursor",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [MemberData(nameof(BoundPositions))]
    public async Task ReadAsync_ExpiredCursorWithRejectedRevisionExtension_HidesTheExpiryAsInvalid(
        bool referenceOnly,
        int length
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursor = await IssueBoundCursorAsync(referenceOnly, length, cancellationToken);
        cursor.Clock.Now += TimeSpan.FromMinutes(15);

        // Act
        var error = await Record.ExceptionAsync(async () => await cursor.Cursors.ReadAsync(
            s_scope,
            "binding",
            "extension",
            cursor.Token,
            _ => false,
            cancellationToken));

        // Assert
        Assert.Equal(
            "invalidCursor",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [MemberData(nameof(BoundPositions))]
    public async Task ReadAsync_ExpiredCursorWithForeignBinding_HidesTheExpiryAsInvalid(
        bool referenceOnly,
        int length
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursor = await IssueBoundCursorAsync(referenceOnly, length, cancellationToken);
        cursor.Clock.Now += TimeSpan.FromMinutes(15);

        // Act
        var error = await Record.ExceptionAsync(async () => await cursor.Cursors.ReadAsync(
            s_scope,
            "another",
            "revision",
            cursor.Token,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            "invalidCursor",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [MemberData(nameof(BoundPositions))]
    public async Task ReadAsync_ExpiredCursorWithTheOriginalBinding_ReportsTheExpiry(
        bool referenceOnly,
        int length
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursor = await IssueBoundCursorAsync(referenceOnly, length, cancellationToken);
        cursor.Clock.Now += TimeSpan.FromMinutes(15);

        // Act
        var error = await Record.ExceptionAsync(async () => await cursor.Cursors.ReadAsync(
            s_scope,
            "binding",
            "revision",
            cursor.Token,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            "expiredCursor",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [MemberData(nameof(CleanedUpPositions))]
    public async Task ReadAsync_ExpiredCursorAfterStoreCleanup_ReportsExpiryOnlyForInlinePositions(
        bool referenceOnly,
        int length,
        string scimType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursor = await IssueBoundCursorAsync(referenceOnly, length, cancellationToken);
        cursor.Clock.Now += TimeSpan.FromMinutes(15);
        cursor.Store.Rows.Clear();

        // Act
        var error = await Record.ExceptionAsync(async () => await cursor.Cursors.ReadAsync(
            s_scope,
            "binding",
            "extension",
            cursor.Token,
            old => old == "revision",
            cancellationToken));

        // Assert
        Assert.Equal(
            scimType,
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    private static async Task<BoundCursor> IssueBoundCursorAsync(
        bool referenceOnly,
        int length,
        CancellationToken cancellationToken
    )
    {
        var clock = new Clock();
        var store = new Store();
        var cursors = new ScimSearchCursors(new EphemeralDataProtectionProvider(), store, clock);
        var position = new ScimSearchPosition(new string('P', length), "1");
        var token = await cursors.IssueAsync(
            s_scope,
            "binding",
            "revision",
            position,
            true,
            TimeSpan.FromMinutes(15),
            BoundTokenLimit,
            referenceOnly,
            cancellationToken);

        return new BoundCursor(clock, store, cursors, position, token);
    }

    private static string AlterCharacter(
        string token,
        int index
    ) => token[..index]
        + (token[index] == 'A'
            ? "B"
            : "A")
        + token[(index + 1)..];

    private sealed record BoundCursor(
        Clock Clock,
        Store Store,
        ScimSearchCursors Cursors,
        ScimSearchPosition Position,
        string Token
    );

    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Store : IScimCursorStateStore
    {
        internal Dictionary<string, byte[]> Rows { get; } = [];

        public Task SaveAsync(
            ScimProvisioningScope scope,
            string key,
            byte[] protectedState,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken
        )
        {
            Rows.Add(key, protectedState);
            return Task.CompletedTask;
        }

        public Task RetainIssuerProofAsync(
            ScimProvisioningScope scope,
            string key,
            byte[] proof,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken
        )
        {
            Rows[key] = proof;
            return Task.CompletedTask;
        }

        public Task<byte[]?> ReadAsync(
            ScimProvisioningScope scope,
            string key,
            CancellationToken cancellationToken
        ) => Task.FromResult(Rows.GetValueOrDefault(key));
    }
}
