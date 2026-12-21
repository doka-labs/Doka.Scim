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

    private sealed class NoServices : IServiceProvider
    {
        public object? GetService(
            Type serviceType
        ) => null;
    }
}
