using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchCursorTests
{
    [Fact]
    public async Task ReadAsync_InlineTokenUnderAReplacedKeyRingWhoseKeyWasNotRevoked_ReportsServiceUnavailable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new Store();
        var clock = new Clock();
        var token = await IssueInlineAsync(new ScimSearchCursors(new EphemeralDataProtectionProvider(), store, clock));
        var replacedRing = new ScimSearchCursors(new EphemeralDataProtectionProvider(), store, clock, _ => false);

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
    public async Task ReadAsync_InlineTokenUnderAReplacedKeyRingWhoseKeyWasRevoked_RejectsTheCursorAsInvalid()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new Store();
        var clock = new Clock();
        var token = await IssueInlineAsync(new ScimSearchCursors(new EphemeralDataProtectionProvider(), store, clock));
        var replacedRing = new ScimSearchCursors(new EphemeralDataProtectionProvider(), store, clock, _ => true);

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
            "invalidCursor",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    private static Task<string> IssueInlineAsync(
        ScimSearchCursors cursors
    ) => cursors.IssueAsync(
        s_scope,
        "binding",
        "revision",
        new ScimSearchPosition(null, "4"),
        false,
        TimeSpan.FromMinutes(2),
        4096,
        false,
        TestContext.Current.CancellationToken);
}
