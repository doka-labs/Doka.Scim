using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Doka.Scim.Tests.Credentials;

public sealed class ScimPasswordBlocklistTests
{
    private const string ContextPrefix = "example-unassigned-Straße9";

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("123456789012345")]
    [InlineData("PASSWORDPASSWORD")]
    [InlineData("PASSWORD")]
    public async Task Allows_WholeCaselessCorpusValue_ReturnsFalse(
        string value
    )
    {
        // Arrange
        var policy = await ActivateDefaultAsync();
        using var candidate = new ScimPasswordPreparation().PrepareForComparison(value);

        // Act
        var allowed = policy.Allows(candidate.GetUtf8Bytes(), []);

        // Assert
        Assert.False(allowed);
    }

    [Fact]
    public async Task Allows_CorpusValueInsideLongerPassphrase_ReturnsTrue()
    {
        // Arrange
        var policy = await ActivateDefaultAsync();
        using var passphrase = new ScimPasswordPreparation().PrepareForAssignment("prefix:passwordpassword!unrelated");

        // Act
        var allowed = policy.Allows(passphrase.GetUtf8Bytes(), []);

        // Assert
        Assert.True(allowed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("0000")]
    [InlineData("!")]
    [InlineData("007!")]
    [InlineData("1~")]
    [InlineData("9999\\")]
    public async Task Allows_FoldedContextValueWithWholeValueSuffix_ReturnsFalse(
        string suffix
    )
    {
        // Arrange
        var policy = await ActivateDefaultAsync();
        using var candidate =
            new ScimPasswordPreparation().PrepareForAssignment("EXAMPLE-unassigned-STRASSE9" + suffix);

        // Act
        var allowed = policy.Allows(candidate.GetUtf8Bytes(), [ContextPrefix]);

        // Assert
        Assert.False(allowed);
    }

    [Theory]
    [InlineData("00000")]
    [InlineData("1!!")]
    [InlineData("  ")]
    [InlineData("٠")]
    [InlineData("0000x")]
    [InlineData("inside")]
    public async Task Allows_ContextValueWithOtherSuffix_ReturnsTrue(
        string suffix
    )
    {
        // Arrange
        var policy = await ActivateDefaultAsync();
        using var candidate = new ScimPasswordPreparation().PrepareForAssignment(ContextPrefix + suffix);

        // Act
        var allowed = policy.Allows(candidate.GetUtf8Bytes(), [ContextPrefix]);

        // Assert
        Assert.True(allowed);
    }

    [Theory]
    [InlineData("synthetic-CAFÉ-SS-test")]
    [InlineData("synthetic-CAFÉ-SS-test001!")]
    public async Task Allows_CanonicallyEquivalentContextValueWithWholeValueSuffix_ReturnsFalse(
        string context
    )
    {
        // Arrange
        var policy = await ActivateDefaultAsync();
        using var canonical =
            new ScimPasswordPreparation().PrepareForAssignment($"synthetic-Cafe{(char)0x0301}-ß-test001!");

        // Act
        var allowed = policy.Allows(canonical.GetUtf8Bytes(), [context]);

        // Assert
        Assert.False(allowed);
    }

    [Fact]
    public async Task Allows_ContextValueFollowedByOtherText_ReturnsTrue()
    {
        // Arrange
        var policy = await ActivateDefaultAsync();
        using var canonical =
            new ScimPasswordPreparation().PrepareForAssignment($"synthetic-Cafe{(char)0x0301}-ß-test001!");

        // Act
        var allowed = policy.Allows(canonical.GetUtf8Bytes(), ["synthetic-CAFÉ-SS"]);

        // Assert
        Assert.True(allowed);
    }

    [Fact]
    public void Allows_BeforeActivation_ThrowsInvalidOperationException()
    {
        // Arrange
        var policy = new ScimPasswordBlocklist(ScimPasswordBlocklistIndex.LoadEmbedded);

        // Act
        var error = Record.Exception(() => policy.Allows("early"u8, []));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void WaitUntilReadyAsync_BeforeActivation_ThrowsInvalidOperationException()
    {
        // Arrange
        var policy = new ScimPasswordBlocklist(ScimPasswordBlocklistIndex.LoadEmbedded);

        // Act
        var error = Record.Exception(() => { _ = policy.WaitUntilReadyAsync(TestCancellationToken); });

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public async Task ActivateAsync_ConcurrentCallersWithOneCanceledWaiter_LoadsOnceAndCompletesOtherCallers()
    {
        // Arrange
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var canceled = new CancellationTokenSource();
        var calls = 0;
        var policy = new ScimPasswordBlocklist(() =>
        {
            Interlocked.Increment(ref calls);

            // WHY: The loader runs once and the test awaits both activations before it disposes the event.
            // ReSharper disable once AccessToDisposedClosure
            entered.Set();

            // WHY: The loader runs once and the test awaits both activations before it disposes the event.
            // ReSharper disable once AccessToDisposedClosure
            release.Wait(TestCancellationToken);

            return ScimPasswordBlocklistIndex.LoadEmbedded();
        });

        // Act
        var loading = policy.ActivateAsync(TestCancellationToken);
        entered.Wait(TestCancellationToken);
        var stopped = policy.WaitUntilReadyAsync(canceled.Token);
        var second = policy.ActivateAsync(TestCancellationToken);
        await canceled.CancelAsync();
        Exception? canceledWait;
        bool secondCompletedWhileLoading;
        try
        {
            canceledWait = await Record.ExceptionAsync(() => stopped);
            secondCompletedWhileLoading = second.IsCompleted;
        }
        finally
        {
            release.Set();
        }

        await Task.WhenAll(loading, second);

        // Assert
        Assert.IsType<OperationCanceledException>(canceledWait, exactMatch: false);
        Assert.False(secondCompletedWhileLoading);
        Assert.Equal(1, calls);
        Assert.False(policy.Allows("password"u8, []));
    }

    [Fact]
    public async Task ActivateAsync_LoaderFails_ThrowsLoaderError()
    {
        // Arrange
        var policy = new ScimPasswordBlocklist(() => throw new InvalidDataException("Invalid corpus."));

        // Act
        var error = await Record.ExceptionAsync(() => policy.ActivateAsync(TestCancellationToken));

        // Assert
        Assert.IsType<InvalidDataException>(error);
    }

    [Fact]
    public async Task WaitUntilReadyAsync_AfterFailedActivation_ThrowsLoaderError()
    {
        // Arrange
        var policy = await ActivateFailingAsync();

        // Act
        var error = await Record.ExceptionAsync(() => policy.WaitUntilReadyAsync(TestCancellationToken));

        // Assert
        Assert.IsType<InvalidDataException>(error);
    }

    [Fact]
    public async Task Allows_AfterFailedActivation_ThrowsInvalidOperationException()
    {
        // Arrange
        var policy = await ActivateFailingAsync();

        // Act
        var error = Record.Exception(() => policy.Allows("unavailable"u8, []));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void Read_TruncatedIndex_ThrowsEndOfStreamException()
    {
        // Arrange
        using var shortStream = new MemoryStream(new byte[64]);

        // Act
        // WHY: Record.Exception runs the read before it returns, while the stream is still open.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => ScimPasswordBlocklistIndex.Read(shortStream));

        // Assert
        Assert.IsType<EndOfStreamException>(error);
    }

    [Fact]
    public void Read_IndexWithoutValidContent_ThrowsInvalidDataException()
    {
        // Arrange
        using var corrupted = new MemoryStream(new byte[ScimPasswordBlocklistIndex.Length]);

        // Act
        // WHY: Record.Exception runs the read before it returns, while the stream is still open.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => ScimPasswordBlocklistIndex.Read(corrupted));

        // Assert
        Assert.IsType<InvalidDataException>(error);
    }

    private static async Task<ScimPasswordBlocklist> ActivateDefaultAsync()
    {
        var policy = ScimPasswordBlocklist.Default;
        await policy.ActivateAsync(TestCancellationToken);

        return policy;
    }

    private static async Task<ScimPasswordBlocklist> ActivateFailingAsync()
    {
        var policy = new ScimPasswordBlocklist(() => throw new InvalidDataException("Invalid corpus."));
        var failure = await Record.ExceptionAsync(() => policy.ActivateAsync(TestCancellationToken));

        return failure is InvalidDataException
            ? policy
            : throw new InvalidOperationException("The activation did not fail as arranged.", failure);
    }
}
