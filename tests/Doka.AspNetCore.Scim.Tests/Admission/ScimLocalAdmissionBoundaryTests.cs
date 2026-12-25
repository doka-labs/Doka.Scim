using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed partial class ScimLocalAdmissionBoundaryTests
{
    private const string Occupied = "The configured SCIM operation capacity is occupied.";

    // The queue is entered at a time other than zero, so that a deadline counted from anything else would differ.
    private static readonly TimeSpan s_queueEntry = TimeSpan.FromSeconds(7);

    public static TheoryData<int, int?, int> QueueLimits => new()
    {
        { 3, null, 3 },
        { 1, null, 1 },
        { 3, 1, 1 },
        { 1, 3, 3 },
        { 2, 2, 2 },
    };

    public static MatrixTheoryData<int, bool> InvalidQueueCapacities => new([0, -1, int.MinValue], [true, false]);

    [Fact]
    public void Options_NothingConfigured_AllowThirtyTwoPermitsWithoutWaitingOrAQueueValue()
    {
        // Arrange
        var options = new ScimAdmissionOptions();

        // Act
        var (capacity, waiting, queue) = (options.Capacity, options.AllowWaiting, options.QueueCapacity);

        // Assert
        Assert.Equal(32, capacity);
        Assert.False(waiting);
        Assert.Null(queue);
    }

    [Fact]
    public void Options_NothingConfigured_WaitAtMostOneSecond()
    {
        // Arrange
        var options = new ScimAdmissionOptions();

        // Act
        var wait = options.MaximumWait;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(1), wait);
        Assert.Equal(1000, wait.TotalMilliseconds);
    }

    [Fact]
    public void Options_NothingConfigured_ServeTheOldestWaiterFirst()
    {
        // Arrange
        var options = new ScimAdmissionOptions();

        // Act
        var newestFirst = options.NewestFirst;

        // Assert
        Assert.False(newestFirst);
    }

    [Fact]
    public async Task TryEnterAsync_ThirtyOneOfTheDefaultThirtyTwoPermitsHeld_GrantsTheLastPermit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System);
        var held = await HoldAsync(admission, 31, cancellationToken);

        // Act
        var last = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var beyond = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.Equal(31, held.Count);
        Assert.NotNull(last);
        Assert.Null(beyond);
    }

    [Fact]
    public async Task EnterAsync_AllDefaultThirtyTwoPermitsHeld_Rejects503WithoutScimType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System);
        var held = await HoldAsync(admission, 32, cancellationToken);

        // Act
        var rejection = await RecordRejectionAsync(admission, cancellationToken);

        var immediate = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(rejection);
        Assert.Equal(32, held.Count);
        Assert.Equal(503, failure.Status);
        Assert.Null(failure.ScimType);
        Assert.Equal(Occupied, failure.Message);
        Assert.Null(immediate);
    }

    [Fact]
    public async Task EnterAsync_OneOfThirtyTwoHeldPermitsReturned_AdmitsExactlyOneMore()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System);
        var held = await HoldAsync(admission, 32, cancellationToken);
        held[17]
            .Dispose();

        // Act
        await using var reused = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var rejection = await RecordRejectionAsync(admission, cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(rejection);
        Assert.NotNull(reused);
        Assert.Equal(503, failure.Status);
        Assert.Equal(Occupied, failure.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Enter_ManyCallersRaceForTheDefaultCapacity_AdmitsExactlyThirtyTwo(
        bool immediate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System);

        // Act
        var first = await RaceAsync(admission, 256, immediate, cancellationToken);
        var whileHeld = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        foreach (var lease in first.Admitted)
        {
            lease.Dispose();
        }

        var second = await RaceAsync(admission, 256, immediate, cancellationToken);

        // Assert
        Assert.Equal(32, first.Admitted.Count);
        Assert.Equal(224, first.Rejected);
        Assert.Null(whileHeld);
        Assert.Equal(32, second.Admitted.Count);
        Assert.Equal(224, second.Rejected);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(33)]
    public async Task Enter_ManyCallersRaceForAConfiguredCapacity_AdmitsExactlyThatMany(
        int capacity
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions { Capacity = capacity }, TimeProvider.System);

        // Act
        var race = await RaceAsync(admission, 128, false, cancellationToken);

        // Assert
        Assert.Equal(capacity, race.Admitted.Count);
        Assert.Equal(128 - capacity, race.Rejected);
    }

    [Theory]
    [MemberData(nameof(QueueLimits))]
    public async Task EnterAsync_CapacityOccupied_QueuesCallersUpToTheEffectiveQueueCapacity(
        int capacity,
        int? queueCapacity,
        int expectedWaiting
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = CreateWaiting(capacity, queueCapacity, null, new ManualClock());
        var held = await HoldAsync(admission, capacity, cancellationToken);

        // Act
        var waiting = Enumerable
            .Range(0, expectedWaiting)
            .Select(_ => admission
                .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
                .AsTask())
            .ToArray();

        // Assert
        Assert.Equal(capacity, held.Count);
        Assert.All(waiting, waiter => Assert.False(waiter.IsCompleted));
    }

    [Theory]
    [MemberData(nameof(QueueLimits))]
    public async Task EnterAsync_EffectiveQueueCapacityWaiting_Rejects503AndKeepsTheWaiters(
        int capacity,
        int? queueCapacity,
        int expectedWaiting
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = CreateWaiting(capacity, queueCapacity, null, new ManualClock());
        var held = await HoldAsync(admission, capacity, cancellationToken);
        var waiting = Enumerable
            .Range(0, expectedWaiting)
            .Select(_ => admission
                .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
                .AsTask())
            .ToArray();

        // Act
        var rejection = await RecordRejectionAsync(admission, cancellationToken);

        var stillWaiting = waiting.Count(waiter => !waiter.IsCompleted);
        foreach (var lease in held)
        {
            lease.Dispose();
        }

        var served = await Task.WhenAll(waiting.Take(Math.Min(capacity, expectedWaiting)));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(rejection);
        Assert.Equal(503, failure.Status);
        Assert.Null(failure.ScimType);
        Assert.Equal(Occupied, failure.Message);
        Assert.Equal(expectedWaiting, stillWaiting);
        Assert.All(served, Assert.NotNull);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_CapacityNotPositive_ThrowsForTheCapacity(
        int capacity
    )
    {
        // Arrange
        var options = new ScimAdmissionOptions { Capacity = capacity };

        // Act
        var error = Record.Exception(() => new ScimLocalAdmission(options, TimeProvider.System));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("options.Capacity", failure.ParamName);
    }

    [Theory]
    [MemberData(nameof(InvalidQueueCapacities))]
    public void Constructor_QueueCapacityNotPositive_ThrowsForTheOptions(
        int queueCapacity,
        bool allowWaiting
    )
    {
        // Arrange
        var options = new ScimAdmissionOptions
        {
            Capacity = 4,
            AllowWaiting = allowWaiting,
            QueueCapacity = queueCapacity,
        };

        // Act
        var error = Record.Exception(() => new ScimLocalAdmission(options, TimeProvider.System));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("options", failure.ParamName);
    }

    [Fact]
    public async Task Constructor_QueueCapacityOfOne_QueuesOneCaller()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new ScimAdmissionOptions
        {
            Capacity = 4,
            AllowWaiting = true,
            QueueCapacity = 1,
        };

        // Act
        var admission = new ScimLocalAdmission(options, new ManualClock());
        var held = await HoldAsync(admission, 4, cancellationToken);
        var waiting = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        // Assert
        Assert.Equal(4, held.Count);
        Assert.False(waiting.IsCompleted);
    }
}
