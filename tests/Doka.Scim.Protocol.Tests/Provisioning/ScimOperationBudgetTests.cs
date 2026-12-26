using System.Data.Common;
using System.Security.Claims;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Provisioning;

public sealed class ScimOperationBudgetTests
{
    [Fact]
    public void Dispose_BudgetStillRegisteredOnTheContext_RemovesTheRegistration()
    {
        // Arrange
        var context = new ScimOperationContext(new ClaimsPrincipal(), new NoServices(), ScimHttpMethods.Get);
        var budget = ScimOperationBudget.Enter(context, false, TestContext.Current.CancellationToken);

        // Act
        budget.Dispose();

        // Assert
        Assert.Null(context.Get<ScimOperationBudget>());
    }

    [Fact]
    public void Dispose_ContextRegisteredAnotherBudget_KeepsTheOtherBudget()
    {
        // Arrange
        var context = new ScimOperationContext(new ClaimsPrincipal(), new NoServices(), ScimHttpMethods.Get);
        var first = ScimOperationBudget.Enter(context, false, TestContext.Current.CancellationToken);
        using var second = ScimOperationBudget.Enter(context, false, TestContext.Current.CancellationToken);

        // Act
        first.Dispose();

        // Assert
        Assert.Same(second, context.Get<ScimOperationBudget>());
    }

    [Fact]
    public async Task WriteAsync_CancelledCommandReportedBehindAnotherException_ThrowsServiceUnavailable()
    {
        // Arrange
        var clock = new ManualClock();

        // Act
        var error = await Record.ExceptionAsync(() => ScimOperationBudget.WriteAsync<int>(
            clock,
            _ =>
            {
                clock.Exhaust();
                throw new InvalidOperationException("The changes were not saved.", new DatabaseError());
            },
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public async Task ReadAsync_DatabaseErrorWithinTheBudget_KeepsTheError()
    {
        // Arrange
        var failure = new DatabaseError();

        // Act
        var error = await Record.ExceptionAsync(() => ScimOperationBudget.ReadAsync<int>(
            new ManualClock(),
            _ => throw failure,
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(failure, error);
    }

    [Fact]
    public async Task ReadAsync_OtherErrorAfterTheBudget_KeepsTheError()
    {
        // Arrange
        var clock = new ManualClock();
        var failure = new InvalidOperationException("The mapping failed.");

        // Act
        var error = await Record.ExceptionAsync(() => ScimOperationBudget.ReadAsync<int>(
            clock,
            _ =>
            {
                clock.Exhaust();
                throw failure;
            },
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(failure, error);
    }

    [Fact]
    public async Task ReadAsync_CallerCancelsAfterTheBudget_KeepsTheDatabaseError()
    {
        // Arrange
        var clock = new ManualClock();
        var failure = new DatabaseError();
        using var caller = new CancellationTokenSource();

        // Act
        var error = await Record.ExceptionAsync(() => ScimOperationBudget.ReadAsync<int>(
            clock,
            _ =>
            {
                clock.Exhaust();
                caller.Cancel();
                throw failure;
            },
            caller.Token));

        // Assert
        Assert.Same(failure, error);
    }

    private sealed class DatabaseError : DbException;

    /// <summary>A clock without running timers that a test moves past the default budget.</summary>
    private sealed class ManualClock : TimeProvider, IServiceProvider
    {
        private long _timestamp;

        public object? GetService(
            Type serviceType
        ) => serviceType == typeof(TimeProvider)
            ? this
            : null;

        public override long GetTimestamp() => _timestamp;

        internal void Exhaust() => _timestamp += 31 * TimestampFrequency;
    }

    private sealed class NoServices : IServiceProvider
    {
        public object? GetService(
            Type serviceType
        ) => null;
    }
}
