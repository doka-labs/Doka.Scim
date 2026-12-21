using Doka.Scim.Accounts;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Accounts;

public sealed class DemoServerTests
{
    [Fact]
    public void Read_NoSetting_TargetsMariaDb123()
    {
        // Arrange
        const string? setting = null;

        // Act
        var server = DemoServer.Read(setting);

        // Assert
        Assert.True(server.IsMariaDb);
        Assert.Equal(new Version(12, 3), server.Version);
    }

    [Theory]
    [InlineData("10.11", 10, 11, -1)]
    [InlineData("11.8.10", 11, 8, 10)]
    public void Read_MajorMinorWithOptionalPatch_TargetsThatMariaDbVersion(
        string setting,
        int major,
        int minor,
        int patch
    )
    {
        // Arrange
        var expected = patch < 0
            ? new Version(major, minor)
            : new Version(major, minor, patch);

        // Act
        var server = DemoServer.Read(setting);

        // Assert
        Assert.True(server.IsMariaDb);
        Assert.Equal(expected, server.Version);
    }

    [Theory]
    [InlineData("11")]
    [InlineData("11.8.10.1")]
    [InlineData("mariadb")]
    public void Read_SettingThatIsNoMajorMinorVersion_ThrowsAndNamesTheSetting(
        string setting
    )
    {
        // Arrange
        MySqlServerVersion Read() => DemoServer.Read(setting);

        // Act
        var failure = Record.Exception(Read);

        // Assert
        var error = Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains(DemoServer.Setting, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(setting, error.Message, StringComparison.Ordinal);
    }
}
