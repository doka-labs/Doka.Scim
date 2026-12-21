namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteEngineRegistrationTests
{
    private const string MissingUseScim = "Call UseScim() inside the callback of the database provider, for example "
        + "UseMySql(connectionString, serverVersion, mysql => mysql.UseScim()).";

    [Fact]
    public void Context_StoreWithoutUseScim_FailsWithTheRegistrationHint()
    {
        // Arrange
        var options = new DbContextOptionsBuilder()
            .UseSqlite("Data Source=:memory:")
            .UseScimStore("App_")
            .EnableServiceProviderCaching(false)
            .Options;

        // Act
        var error = Record.Exception(() =>
        {
            using var context = new DbContext(options);
            _ = context.Model;
        });

        // Assert
        Assert.Equal(
            MissingUseScim,
            Assert.IsType<InvalidOperationException>(error)
                .Message);
    }

    [Fact]
    public void Model_StoreWithUseScim_BuildsTheModelWithoutLockingReads()
    {
        // Arrange
        using var context = new DbContext(
            new DbContextOptionsBuilder()
                .UseSqlite("Data Source=:memory:", sqlite => sqlite.UseScim())
                .UseScimStore("App_")
                .EnableServiceProviderCaching(false)
                .Options);

        // Act
        var model = context.Model;

        // Assert
        Assert.NotNull(model.FindEntityType(typeof(ScimResourceRecord)));
        Assert.Null(((IInfrastructure<IServiceProvider>)context).Instance.GetService<IScimRowLocks>());
    }
}
