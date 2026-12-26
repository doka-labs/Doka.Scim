using Doka.Scim.Accounts.Integrations;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Accounts;

public sealed class DemoAdapterTests
{
    [Fact]
    public void Read_NoSetting_SelectsMariaDb()
    {
        // Act
        var engine = DemoAdapter.Read(null);

        // Assert
        Assert.Equal(DemoEngine.MariaDb, engine);
    }

    [Theory]
    [InlineData("mysql", DemoEngine.MySql)]
    [InlineData("postgresql", DemoEngine.PostgreSql)]
    [InlineData("sqlserver", DemoEngine.SqlServer)]
    [InlineData("sqlite", DemoEngine.Sqlite)]
    public void Read_EngineName_SelectsThatEngine(
        string setting,
        DemoEngine expected
    )
    {
        // Act
        var engine = DemoAdapter.Read(setting);

        // Assert
        Assert.Equal(expected, engine);
    }

    [Fact]
    public void Read_UnknownName_NamesTheSetting()
    {
        // Act
        var error = Record.Exception(() => DemoAdapter.Read("oracle"));

        // Assert
        var refused = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains(DemoAdapter.Setting, refused.Message, StringComparison.Ordinal);
    }
}
