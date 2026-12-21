using Doka.AspNetCore.Scim.Search;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchCursorTests
{
    private const int LargePositionLength = 128 * 1024;

    private static readonly ScimSearchPosition s_customPosition = new("a", "1");

    private static readonly ScimSearchPosition s_largePosition = new(new string('p', LargePositionLength), "1");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IssueAsync_CustomProtectionBudgetEqualToTheWireToken_IssuesATokenOfThatLength(
        bool reference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var budget = await IssueCustomProtectedCursorAsync(reference, cancellationToken);

        // Act
        var exact = await IssueCustomProtectedTokenAsync(
            budget.Cursors,
            reference,
            budget.Token.Length,
            cancellationToken);

        // Assert
        Assert.Equal(budget.Token.Length, exact.Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadAsync_TokenIssuedAtTheExactCustomProtectionBudget_ReturnsThePosition(
        bool reference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var budget = await IssueCustomProtectedCursorAsync(reference, cancellationToken);
        var exact = await IssueCustomProtectedTokenAsync(
            budget.Cursors,
            reference,
            budget.Token.Length,
            cancellationToken);

        // Act
        var result = await budget.Cursors.ReadAsync(s_scope, "query", "revision", exact, null, cancellationToken);

        // Assert
        Assert.Equal(budget.Position, result.Position);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IssueAsync_CustomProtectionBudgetBelowTheWirePrefixedToken_ReportsServiceUnavailable(
        bool reference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var budget = await IssueCustomProtectedCursorAsync(reference, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () => await IssueCustomProtectedTokenAsync(
            budget.Cursors,
            reference,
            budget.Token.Length - 1,
            cancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadAsync_CustomProtectedTokenWithoutWirePrefix_RejectsTheCursorAsInvalid(
        bool reference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var budget = await IssueCustomProtectedCursorAsync(reference, cancellationToken);
        var bare = budget.Token[(budget.Token.IndexOf('.', StringComparison.Ordinal) + 1)..];

        // Act
        var error = await Record.ExceptionAsync(async () => await budget.Cursors.ReadAsync(
            s_scope,
            "query",
            "revision",
            bare,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            "invalidCursor",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadAsync_CustomProtectedTokenUnderAReplacedKeyRing_ReportsServiceUnavailable(
        bool reference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var budget = await IssueCustomProtectedCursorAsync(reference, cancellationToken);
        var replaced = CreateCustomProtectedCursors(budget.Store, budget.Clock);

        // Act
        var error = await Record.ExceptionAsync(async () => await replaced.ReadAsync(
            s_scope,
            "query",
            "revision",
            budget.Token,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadAsync_ForgedTokenUnderAReplacedKeyRing_CannotConfirmIssuerLossAndIsInvalid(
        bool reference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var budget = await IssueCustomProtectedCursorAsync(reference, cancellationToken);
        var replaced = CreateCustomProtectedCursors(budget.Store, budget.Clock);
        var altered = AlterCharacter(budget.Token, 32);

        // Act
        var error = await Record.ExceptionAsync(async () => await replaced.ReadAsync(
            s_scope,
            "query",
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
    [InlineData(1024, false)]
    [InlineData(int.MaxValue, true)]
    public async Task IssueAsync_LargePositionAsAReference_AllocatesLessThanTheInlineWireToken(
        int limit,
        bool referenceOnly
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursors = await WarmLargePositionCursorsAsync(cancellationToken);
        var inline = await MeasureIssueAsync(cursors, s_largePosition, int.MaxValue, false, cancellationToken);

        // Act
        var reference = await MeasureIssueAsync(cursors, s_largePosition, limit, referenceOnly, cancellationToken);

        // Assert
        Assert.True(inline.Token.Length > LargePositionLength);
        Assert.InRange(reference.Token.Length, 1, 1024);
        Assert.True(inline.Bytes - reference.Bytes > LargePositionLength);
    }

    [Theory]
    [InlineData(1024, false)]
    [InlineData(int.MaxValue, true)]
    public async Task ReadAsync_LargePositionReference_ReturnsThePosition(
        int limit,
        bool referenceOnly
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cursors = new ScimSearchCursors(new EphemeralDataProtectionProvider(), new Store(), new Clock());
        var token = await cursors.IssueAsync(
            s_scope,
            "binding",
            "revision",
            s_largePosition,
            false,
            TimeSpan.FromMinutes(1),
            limit,
            referenceOnly,
            cancellationToken);

        // Act
        var result = await cursors.ReadAsync(s_scope, "binding", "revision", token, null, cancellationToken);

        // Assert
        Assert.Equal(s_largePosition, result.Position);
    }

    [Fact]
    public async Task IssueAsync_SuccessfulReferenceIssue_ClearsEverySerializedCursorState()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var protector = new ObservingProtector(new EphemeralDataProtectionProvider().CreateProtector("observation"));
        var cursors = new ScimSearchCursors(protector, new Store(), new Clock());
        var position = new ScimSearchPosition("private-sort-value", "1");

        // Act
        await IssueObservedReferenceAsync(cursors, position, cancellationToken);

        // Assert
        Assert.Equal(2, protector.Inputs.Count);
        Assert.All(
            protector.Inputs,
            input => Assert.False(
                input
                    .AsSpan()
                    .ContainsAnyExcept((byte)0)));
    }

    [Fact]
    public async Task ReadAsync_ObservedReferenceToken_ReturnsThePosition()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var protector = new ObservingProtector(new EphemeralDataProtectionProvider().CreateProtector("observation"));
        var cursors = new ScimSearchCursors(protector, new Store(), new Clock());
        var position = new ScimSearchPosition("private-sort-value", "1");
        var token = await IssueObservedReferenceAsync(cursors, position, cancellationToken);

        // Act
        var result = await cursors.ReadAsync(s_scope, "binding", "revision", token, null, cancellationToken);

        // Assert
        Assert.Equal(position, result.Position);
    }

    [Fact]
    public async Task IssueAsync_ProtectionFailure_ReportsServiceUnavailableAndClearsTheSerializedCursorState()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var protector = new ObservingProtector(new EphemeralDataProtectionProvider().CreateProtector("observation"));
        var cursors = new ScimSearchCursors(protector, new Store(), new Clock());
        var position = new ScimSearchPosition("private-sort-value", "1");
        await IssueObservedReferenceAsync(cursors, position, cancellationToken);
        protector.Fail = true;

        // Act
        var error = await Record.ExceptionAsync(async () => await IssueObservedReferenceAsync(
            cursors,
            position,
            cancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(3, protector.Inputs.Count);
        Assert.False(
            protector
                .Inputs[^1]
                .AsSpan()
                .ContainsAnyExcept((byte)0));
    }

    [Fact]
    public async Task ReadAsync_ProtectedReferenceUnderAReplacedKeyRing_ReportsServiceUnavailable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new Store();
        var clock = new Clock();
        var cursors = new ScimSearchCursors(new EphemeralDataProtectionProvider(), store, clock);
        var token = await IssueProtectedReferenceAsync(cursors, cancellationToken);
        var replacedRing = new ScimSearchCursors(new EphemeralDataProtectionProvider(), store, clock);

        // Act
        var error = await Record.ExceptionAsync(async () => await replacedRing.ReadAsync(
            s_scope,
            "binding",
            "revision",
            token,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public async Task ReadAsync_MissingProtectedReference_ReportsAnOperationalErrorWithoutScimType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new Store();
        var cursors = new ScimSearchCursors(new EphemeralDataProtectionProvider(), store, new Clock());
        var token = await IssueProtectedReferenceAsync(cursors, cancellationToken);
        store.Rows.Clear();

        // Act
        var error = await Record.ExceptionAsync(async () => await cursors.ReadAsync(
            s_scope,
            "binding",
            "revision",
            token,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Null(
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    private static ScimSearchCursors CreateCustomProtectedCursors(
        Store store,
        Clock clock
    ) => new(new CursorTestProtector(new EphemeralDataProtectionProvider().CreateProtector("test")), store, clock);

    private static async Task<CustomProtectedCursor> IssueCustomProtectedCursorAsync(
        bool reference,
        CancellationToken cancellationToken
    )
    {
        var clock = new Clock();
        var store = new Store();
        var cursors = CreateCustomProtectedCursors(store, clock);
        var token = await IssueCustomProtectedTokenAsync(cursors, reference, 2000, cancellationToken);

        return new CustomProtectedCursor(clock, store, cursors, s_customPosition, token);
    }

    private static Task<string> IssueCustomProtectedTokenAsync(
        ScimSearchCursors cursors,
        bool reference,
        int limit,
        CancellationToken cancellationToken
    ) => cursors.IssueAsync(
        s_scope,
        "query",
        "revision",
        s_customPosition,
        false,
        TimeSpan.FromMinutes(1),
        limit,
        reference,
        cancellationToken);

    /// <summary>
    /// Builds cursors that already issued the large position inline and as a reference, so the measured issues
    /// exclude the one-time costs of each configuration.
    /// </summary>
    private static async Task<ScimSearchCursors> WarmLargePositionCursorsAsync(
        CancellationToken cancellationToken
    )
    {
        var cursors = new ScimSearchCursors(new EphemeralDataProtectionProvider(), new Store(), new Clock());
        await cursors.IssueAsync(
            s_scope,
            "binding",
            "revision",
            s_largePosition,
            false,
            TimeSpan.FromMinutes(1),
            int.MaxValue,
            false,
            cancellationToken);

        await cursors.IssueAsync(
            s_scope,
            "binding",
            "revision",
            s_largePosition,
            false,
            TimeSpan.FromMinutes(1),
            1024,
            true,
            cancellationToken);

        return cursors;
    }

    private static async ValueTask<(string Token, long Bytes)> MeasureIssueAsync(
        ScimSearchCursors cursors,
        ScimSearchPosition position,
        int limit,
        bool referenceOnly,
        CancellationToken cancellationToken
    )
    {
        var minimum = long.MaxValue;
        var token = string.Empty;
        for (var trial = 0; trial < 5; trial++)
        {
            var start = GC.GetAllocatedBytesForCurrentThread();
            token = await cursors.IssueAsync(
                s_scope,
                "binding",
                "revision",
                position,
                false,
                TimeSpan.FromMinutes(1),
                limit,
                referenceOnly,
                cancellationToken);

            minimum = Math.Min(minimum, GC.GetAllocatedBytesForCurrentThread() - start);
        }

        return (token, minimum);
    }

    private static Task<string> IssueObservedReferenceAsync(
        ScimSearchCursors cursors,
        ScimSearchPosition position,
        CancellationToken cancellationToken
    ) => cursors.IssueAsync(
        s_scope,
        "binding",
        "revision",
        position,
        false,
        TimeSpan.FromMinutes(1),
        2000,
        true,
        cancellationToken);

    private static Task<string> IssueProtectedReferenceAsync(
        ScimSearchCursors cursors,
        CancellationToken cancellationToken
    ) => cursors.IssueAsync(
        s_scope,
        "binding",
        "revision",
        new ScimSearchPosition(null, "4"),
        false,
        TimeSpan.FromMinutes(2),
        1024,
        true,
        cancellationToken);

    private sealed record CustomProtectedCursor(
        Clock Clock,
        Store Store,
        ScimSearchCursors Cursors,
        ScimSearchPosition Position,
        string Token
    );

    private sealed class ObservingProtector : IDataProtector
    {
        private readonly IDataProtector _inner;

        public ObservingProtector(
            IDataProtector inner
        )
        {
            _inner = inner;
        }

        internal List<byte[]> Inputs { get; } = [];
        internal bool Fail { get; set; }

        public IDataProtector CreateProtector(
            string purpose
        ) => this;

        public byte[] Protect(
            byte[] plaintext
        )
        {
            if (plaintext.Length > 0)
            {
                Inputs.Add(plaintext);
            }

            if (Fail)
            {
                throw new CryptographicException();
            }

            return _inner.Protect(plaintext);
        }

        public byte[] Unprotect(
            byte[] protectedData
        ) => _inner.Unprotect(protectedData);
    }
}
