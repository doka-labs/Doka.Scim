using Doka.Scim.Protocol;
using Doka.Scim.Protocol.Provisioning;
using Microsoft.Extensions.DependencyInjection;

namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerOperationBudgetTests : ScimDatabaseSpecification<SqlServerServer>
{
    public SqlServerOperationBudgetTests(
        SqlServerServer server
    ) : base(server) { }

    // WHY: SqlClient reports the cancelled command as a SqlException. The wait only has to outlast the budget; the
    // cancellation ends it.
    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_RunningCommandOutlastsTheBudget_ThrowsServiceUnavailable(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = database.CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        await using var services = new ServiceCollection()
            .AddSingleton(new ScimOperationBudgetOptions { Read = TimeSpan.FromMilliseconds(200) })
            .BuildServiceProvider();

        // Act
        var error = await Record.ExceptionAsync(() => ScimOperationBudget.ReadAsync(
            services,
            async budgetCancellationToken =>
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "WAITFOR DELAY '01:00:00'";
                command.CommandTimeout = 0;

                return await command.ExecuteNonQueryAsync(budgetCancellationToken);
            },
            cancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }
}
